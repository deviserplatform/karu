using System.Data.Common;
using System.Text.Json;
using Dapper;
using Karu.Data;
using Karu.Data.Approvals;
using Karu.Data.Commands;
using Karu.Data.Dialect;
using Karu.Data.Platform;
using Karu.Data.Records;
using Karu.Data.Schema;
using Karu.Extensions;
using Karu.Extensions.Sdk;
using Karu.Metamodel;
using MetaKind = Karu.Metamodel.ContractKind;

namespace Karu.Tests;

/// <summary>
/// add-idempotent-commands: the idempotent-commands spec scenarios on a code-built model with the runtime platform
/// context. One copy, linked into the SQLite and PostgreSQL test projects. <c>Checkout</c> (idempotent on
/// <c>requestKey</c>) moves an Open cart to CheckedOut and its handler creates an Order; <c>Pay</c> (idempotent on
/// <c>attemptKey</c>, with a <c>method</c>) only counts its runs, and fails while <see cref="Handler.Fail"/> is set.
/// </summary>
internal sealed class IdempotentScenarios : IApproverDirectory
{
    public sealed record Db(IDialectProvider Provider, Func<DbConnection> Open);

    static Label L(string owner, string name) => Label.ForField("shop", owner, name);
    static FieldDef Key(string owner, string name) => new(name, FieldType.String, Naming.Column(name), L(owner, name), required: true, max: 128);

    static readonly EntityDef Cart = new("shop", "Cart",
        [
            new("status", FieldType.Enum, "status", L("Cart", "status"), required: true, enumValues: ["Open", "CheckedOut"], readOnly: true, defaultValue: "Open"),
            new("note", FieldType.String, "note", L("Cart", "note"), max: 100),
        ])
    { StateMachines = [new StateMachineDef("status", [new StateMoves("Open", ["CheckedOut"])])] };
    static readonly EntityDef Order = new("shop", "Order",
        [new("cart", FieldType.Ref, Naming.ReferenceColumn("cart"), L("Order", "cart"), required: true, target: new ReferenceTarget("Shop.Cart", Naming.Table("shop", "Cart")))]);

    static readonly CommandDef Checkout = new("Checkout", "shop", "Shop.Cart", CommandKind.Custom, new TransitionDef("status", ["Open"], "CheckedOut"), null,
        [Key("Checkout", "requestKey")], [], [], handler: "Shop.PlaceOrder") { Idempotent = "requestKey" };
    static readonly CommandDef Pay = new("Pay", "shop", "Shop.Cart", CommandKind.Custom, null, null,
        [Key("Pay", "attemptKey"), new("method", FieldType.Enum, "method", L("Pay", "method"), required: true, enumValues: ["Success", "Decline"])],
        [], [], handler: "Shop.TakePayment") { Idempotent = "attemptKey" };

    readonly Db db;
    readonly AppModel model;
    readonly Handler handler = new();
    readonly CommandService commands;
    readonly RecordService records;
    readonly Caller ann = new("ann", new HashSet<string>()) { Subject = "dev:ann" };
    readonly Caller bob = new("bob", new HashSet<string>()) { Subject = "dev:bob" };

    public IdempotentScenarios(Db db)
    {
        this.db = db;
        var place = new ContractDef("PlaceOrder", "shop", MetaKind.CommandHandler, "Shop.Cart", null, [], data: new([], ["Shop.Order"], []));
        var pay = new ContractDef("TakePayment", "shop", MetaKind.CommandHandler, "Shop.Cart", null, []);
        model = new AppModel("shop", "Shop", [new FeatureDef("shop", "Shop", [Cart, Order], [])
            { Commands = [Checkout, Pay], Contracts = [place, pay] }], [new DataSourceDef("default", "sqlite", null)]);
        var invoker = new InProcessInvoker([new BoundContract(SchemaMap.Contract(place, model), handler),
            new BoundContract(SchemaMap.Contract(pay, model), handler)]);
        db.Provider.RegisterTypeHandlers();
        using (var c = db.Open())
            foreach (var e in new[] { Cart, Order })
                c.Execute(string.Join("\n", SchemaOperation.ForNewEntity(e).Select(db.Provider.Ddl.Render)));
        new PlatformMigrationRunner(db.Provider.PlatformMigrations).Initialize((c, t) => new PlatformRegistrySynchronizer(db.Provider).Synchronize(model, c, t));
        var users = new PlatformUserStore(db.Provider);
        users.Upsert("dev:ann", "ann", null);
        users.Upsert("dev:bob", "bob", null);
        var runtime = new ApprovalRuntimeContext(users, this, "idempotent-commit", name => "dev:" + name);
        records = new RecordService(db.Provider, model, invoker, runtime);
        commands = new CommandService(db.Provider, model, extensions: invoker, approvals: runtime);
    }

    public ApproverIdentity? Find(string subject) => subject is "dev:ann" or "dev:bob" ? new(subject, subject, []) : null;
    public IReadOnlyList<ApproverIdentity> ForRole(string role) => [];
    public bool HasRole(string subject, string role) => false;

    static JsonElement Json(object value) => JsonSerializer.SerializeToElement(value);

    long NewCart()
    {
        var r = records.Create(Cart, Json(new { note = "n" }), ann);
        Assert.True(r.IsValid, string.Join("; ", r.Errors));
        return Convert.ToInt64(r.Record!["id"]);
    }

    int Count(string table)
    {
        using var c = db.Open();
        return c.ExecuteScalar<int>($"SELECT count(*) FROM {table}");
    }

    /// <summary>"Checkout sent twice", "Replay after the state changed": the second run answers Ok with the current
    /// record and runs, writes and audits nothing, although the cart is no longer Open.</summary>
    public void A_replay_runs_nothing_and_succeeds_after_the_state_changed()
    {
        var cart = NewCart();
        var first = commands.Run(Checkout, cart, Json(new { requestKey = "k1" }), ann);
        Assert.True(first.IsOk, string.Join("; ", first.Errors));
        var audit = Count("karu_audit_entry");

        var second = commands.Run(Checkout, cart, Json(new { requestKey = "k1" }), ann);
        Assert.True(second.IsOk, string.Join("; ", second.Errors));
        Assert.Equal("CheckedOut", second.Record!["status"]);
        Assert.Equal(1, handler.Runs);
        Assert.Equal(1, Count("shop_order"));
        Assert.Equal(audit, Count("karu_audit_entry"));
        Assert.Equal(1, Count("karu_command_request"));

        // A new key is a new request, which the closed cart refuses.
        var other = commands.Run(Checkout, cart, Json(new { requestKey = "k2" }), ann);
        Assert.Equal(CommandStatus.NotAvailable, other.Status);
        Assert.Equal("notAvailable", Assert.Single(other.Errors).Code);
    }

    /// <summary>"Same key, other input": another input or another caller with a stored key is 409 requestKeyReused and
    /// runs nothing; the same key on another record is a new request.</summary>
    public void A_reused_key_is_refused()
    {
        var cart = NewCart();
        Assert.True(commands.Run(Pay, cart, Json(new { attemptKey = "a1", method = "Decline" }), ann).IsOk);

        var other = commands.Run(Pay, cart, Json(new { attemptKey = "a1", method = "Success" }), ann);
        Assert.Equal(CommandStatus.NotAvailable, other.Status);
        var e = Assert.Single(other.Errors);
        Assert.Equal(("attemptKey", "requestKeyReused"), (e.Field, e.Code));
        Assert.Equal(CommandStatus.NotAvailable, commands.Run(Pay, cart, Json(new { attemptKey = "a1", method = "Decline" }), bob).Status);
        Assert.Equal(1, handler.Runs);

        Assert.True(commands.Run(Pay, NewCart(), Json(new { attemptKey = "a1", method = "Decline" }), ann).IsOk);
        Assert.True(commands.Run(Checkout, cart, Json(new { requestKey = "a1" }), ann).IsOk);
        Assert.Equal(3, handler.Runs);
    }

    /// <summary>"Retry after a failure": a failed run stores nothing, so the same key runs again.</summary>
    public void A_failed_run_can_be_retried_with_the_same_key()
    {
        var cart = NewCart();
        handler.Fail = true;
        Assert.Equal(CommandStatus.Invalid, commands.Run(Pay, cart, Json(new { attemptKey = "a1", method = "Success" }), ann).Status);
        Assert.Equal(0, Count("karu_command_request"));
        handler.Fail = false;
        Assert.True(commands.Run(Pay, cart, Json(new { attemptKey = "a1", method = "Success" }), ann).IsOk);
        Assert.Equal(2, handler.Runs);
        Assert.Equal(1, Count("karu_command_request"));
    }

    /// <summary>Invalid input is reported before the key is looked up, and a missing record is 404 as before.</summary>
    public void Input_and_live_checks_come_first()
    {
        var cart = NewCart();
        Assert.True(commands.Run(Pay, cart, Json(new { attemptKey = "a1", method = "Decline" }), ann).IsOk);
        Assert.Equal(CommandStatus.Invalid, commands.Run(Pay, cart, Json(new { attemptKey = "a1", method = "Maybe" }), ann).Status);
        Assert.Equal(CommandStatus.NotFound, commands.Run(Pay, cart + 100, Json(new { attemptKey = "a1", method = "Decline" }), ann).Status);
        Assert.Equal(DeleteStatus.Deleted, records.Delete(Cart, cart, ann).Status);
        Assert.Equal(CommandStatus.NotFound, commands.Run(Pay, cart, Json(new { attemptKey = "a1", method = "Decline" }), ann).Status);
    }

    sealed class Handler : CommandHandler
    {
        public int Runs { get; private set; }
        public bool Fail { get; set; }
        public override HandlerResult Handle(EntityRecord record, EntityRecord input, HandlerContext context)
        {
            Runs++;
            if (Fail) return HandlerResult.Fail(null, "Try again.");
            if (input.Entity.EndsWith(".Checkout", StringComparison.Ordinal))
                context.Data.Create("Order", new Dictionary<string, object?> { ["cart"] = record.Id });
            return HandlerResult.Ok;
        }
    }
}
