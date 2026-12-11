using System.Data.Common;
using System.Text.Json;
using Dapper;
using Karu.Data.Approvals;
using Karu.Data.Audit;
using Karu.Data.Commands;
using Karu.Data.Dialect;
using Karu.Data.Platform;
using Karu.Data.Records;
using Karu.Data.Schema;
using Karu.Extensions.Sdk;
using Karu.Metamodel;

namespace Karu.Data.Sqlite.Tests;

/// <summary>
/// A code-built model for the audit trail (add-conditions-audit-row-filter group 11): Catalogue.Product with a state
/// machine, <c>DiscontinueProduct</c>, <c>RepriceProduct</c> (emits <c>PriceChanged</c>, whose subscriber creates a
/// <c>PriceChange</c>), a handler-only <c>TouchProduct</c> and an explicit <c>kind: create</c> command; and the
/// Customers.Customer aggregate with a value-object field and addresses. The runtime platform context is given to the
/// services, so the trail is on. The PostgreSQL project holds a copy; keep the two in step.
/// </summary>
internal sealed class AuditTrailFixture : IDisposable, IExtensionInvoker, IApproverDirectory
{
    public const string Commit = "audit-commit";
    private readonly TestSupport.TempDb _db = new();
    public IDialectProvider Provider => _db.Provider;
    public AppModel Model { get; }
    public EntityDef Product { get; }
    public EntityDef PriceChange { get; }
    public EntityDef Customer { get; }
    public EntityDef Address { get; }
    public PlatformUser Manager { get; }
    public PlatformUser Admin { get; }
    public ApprovalRuntimeContext Runtime { get; }
    public AuditTrailWriter Trail { get; }
    public bool RefuseSubscriber { get; set; }
    public RecordService Records { get; }
    public CommandService Commands { get; }

    public CommandDef Discontinue { get; }
    public CommandDef Reprice { get; }
    public CommandDef Touch { get; }
    public CommandDef CreateProduct { get; }

    public AuditTrailFixture(bool explicitCreate = false)
    {
        FieldDef P(string name, FieldType type, bool required = false, IReadOnlyList<string>? values = null, bool readOnly = false, string? @default = null) =>
            new(name, type, Naming.Column(name), Label.ForField("catalogue", "Product", name), required: required, enumValues: values,
                precision: 12, scale: 2, readOnly: readOnly, defaultValue: @default, max: type == FieldType.String ? 200 : null);
        Product = new("catalogue", "Product",
        [
            P("name", FieldType.String, required: true),
            P("price", FieldType.Decimal) with { ReadonlyWhen = new CondCompare("status", CondOp.Eq, "Active") },
            P("stock", FieldType.Int),
            P("status", FieldType.Enum, values: ["Draft", "Active", "Discontinued"], readOnly: true, @default: "Draft"),
        ]) { StateMachines = [new("status", [new("Draft", ["Active"]), new("Active", ["Discontinued"]), new("Discontinued", [])])] };
        PriceChange = new("catalogue", "PriceChange",
        [
            new("note", FieldType.String, "note", Label.ForField("catalogue", "PriceChange", "note"), required: true, max: 200),
            new("times", FieldType.Int, "times", Label.ForField("catalogue", "PriceChange", "times")),
        ]);

        FieldDef C(string name, bool required, bool unique = false) =>
            new(name, FieldType.String, Naming.Column(name), Label.ForField("customers", "Customer", name), required: required, unique: unique, max: 200);
        Customer = new("customers", "Customer",
        [
            C("number", true, unique: true), C("name", true), C("email", false),
            CustomerModel.Value("Customer", "billing", CustomerModel.Address(), required: false),
        ], isAggregate: true, children: [new ChildCollectionDef("addresses", "Customers.CustomerAddress", new Label("customers.Customer.addresses", "Addresses"))]);
        Address = CustomerModel.CustomerAddress();

        Discontinue = new("DiscontinueProduct", "catalogue", Product.QualifiedName, CommandKind.Custom, new("status", ["Active"], "Discontinued"), null, [], [], ["Manager"]);
        var price = new FieldDef("price", FieldType.Decimal, "price", Label.ForField("catalogue", "RepriceProduct", "price"), required: true, precision: 12, scale: 2);
        Reprice = new("RepriceProduct", "catalogue", Product.QualifiedName, CommandKind.Custom, null, null, [price], [new("price", SetToken.Input("price"))],
            ["Manager"], emits: ["Catalogue.PriceChanged"]);
        Touch = new("TouchProduct", "catalogue", Product.QualifiedName, CommandKind.Custom, null, null, [], [], ["Manager"], "Catalogue.Noop");
        CreateProduct = new("CreateProduct", "catalogue", Product.QualifiedName, CommandKind.Create, null, null, [], [], []);
        Model = new("audit", "Audit",
        [
            new FeatureDef("catalogue", "Catalogue", [Product, PriceChange])
            {
                Commands = explicitCreate ? [Discontinue, Reprice, Touch, CreateProduct] : [Discontinue, Reprice, Touch],
                Events = [new("PriceChanged", "catalogue", [])],
                Subscribers = [new("Catalogue.PriceChanged", "Catalogue.RecordPriceChange", "catalogue"), new("Catalogue.PriceChanged", "Catalogue.Veto", "catalogue")],
            },
            new FeatureDef("customers", "Customers", [Customer, Address]),
        ], new DataSourceDef("default", "sqlite", null)) { Roles = ["Manager", "Admin"] };

        Provider.RegisterTypeHandlers();
        using (var connection = Open())
            foreach (var entity in new[] { Product, PriceChange, Customer, Address })
                connection.Execute(string.Join("\n", SchemaOperation.ForNewEntity(entity).Select(Provider.Ddl.Render)));
        new PlatformMigrationRunner(Provider.PlatformMigrations).Initialize((c, t) => new PlatformRegistrySynchronizer(Provider).Synchronize(Model, c, t));
        var users = new PlatformUserStore(Provider);
        Manager = users.Upsert("dev:manager.dev", "manager.dev", null);
        Admin = users.Upsert("dev:admin.dev", "admin.dev", null);
        Runtime = new(users, this, Commit, name => "dev:" + name);
        Trail = new(Provider);
        Records = new(Provider, Model, this, Runtime);
        Commands = new(Provider, Model, extensions: this, approvals: Runtime);
    }

    public DbConnection Open() => _db.Open();
    public Caller AsManager => new("manager.dev", new HashSet<string> { "Manager" });
    public Caller AsAdmin => new("admin.dev", new HashSet<string> { "Admin", "Manager" });
    public Caller Stranger => new("stranger.dev", new HashSet<string> { "Manager" });

    public static JsonElement Json(object value) => JsonSerializer.SerializeToElement(value);

    public long CreateRecord(EntityDef entity, object body, Caller? caller = null)
    {
        var result = Records.Create(entity, Json(body), caller ?? AsManager);
        Xunit.Assert.True(result.IsValid, string.Join("; ", result.Errors.Select(e => $"{e.Field}:{e.Code} {e.Message}")));
        return Convert.ToInt64(result.Record!["id"]);
    }

    public void SetState(long id, string status)
    {
        using var c = Open();
        c.Execute("UPDATE catalogue_product SET status=@status WHERE id=@id", new { status, id });
    }

    /// <summary>Entries of one record oldest first, read after commit.</summary>
    public IReadOnlyList<AuditRecord> Entries(EntityDef entity, long id)
    {
        using var c = Open();
        return Trail.ReadForRecord(c, null, entity.QualifiedName, id);
    }

    public int Count(string table)
    {
        using var c = Open();
        return c.ExecuteScalar<int>($"SELECT count(*) FROM {table}");
    }

    /// <summary>Every entry and change in storage order with ids and times dropped, for comparing providers.</summary>
    public IReadOnlyList<string> Flatten()
    {
        using var c = Open();
        var entries = c.Query("SELECT e.id, t.qualified_name AS entity, e.record_key, e.action, e.command_name, e.actor_kind, e.actor_id, e.cause_entry_id, e.model_commit FROM karu_audit_entry e JOIN karu_entity_type t ON t.id = e.entity_type_id ORDER BY e.id").ToList();
        var index = entries.Select((e, i) => ((long)e.id, i)).ToDictionary(x => x.Item1, x => x.i);
        var lines = new List<string>();
        foreach (var e in entries)
        {
            var cause = e.cause_entry_id is null ? "-" : index[(long)e.cause_entry_id].ToString();
            var actor = e.actor_id is null ? "-" : (long)e.actor_id == Manager.Id ? "manager" : (long)e.actor_id == Admin.Id ? "admin" : "?";
            lines.Add($"{index[(long)e.id]} {e.entity}#{e.record_key} {e.action} {e.command_name ?? "-"} {e.actor_kind}:{actor} cause={cause} {e.model_commit}");
            foreach (var ch in c.Query("SELECT field_name, old_value, new_value FROM karu_audit_change WHERE entry_id = @id ORDER BY id", new { id = (long)e.id }))
                lines.Add($"    {ch.field_name}: {ch.old_value ?? "null"} -> {ch.new_value ?? "null"}");
        }
        return lines;
    }

    public Task<InvocationResult> InvokeAsync(string contract, JsonElement input, CancellationToken ct = default) => contract switch
    {
        "Catalogue.Noop" => Task.FromResult(InvocationResult.ForHandler(contract, [], [])),
        "Catalogue.RecordPriceChange" => Task.FromResult(InvocationResult.ForSubscriber(contract, null,
            [new WriteRequest.Create(PriceChange.QualifiedName, [new("note", Json("repriced")), new("times", Json(1))])])),
        // Runs after RecordPriceChange: its write is already in the transaction when this one refuses.
        "Catalogue.Veto" => Task.FromResult(InvocationResult.ForSubscriber(contract, RefuseSubscriber ? "price change refused" : null, [])),
        _ => throw new InvalidOperationException("Unknown fixture contract " + contract),
    };

    public ApproverIdentity? Find(string subject) => subject is "dev:manager.dev" or "dev:admin.dev" ? new(subject, subject, ["Manager"]) : null;
    public IReadOnlyList<ApproverIdentity> ForRole(string role) => [];
    public bool HasRole(string subject, string role) => false;

    public void Dispose() => _db.Dispose();
}
