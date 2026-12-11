using System.Data.Common;
using System.Text.Json;
using Dapper;
using Karu.Data;
using Karu.Data.Commands;
using Karu.Data.Dialect;
using Karu.Data.Query;
using Karu.Data.Records;
using Karu.Data.Schema;
using Karu.Extensions;
using Karu.Extensions.Sdk;
using Karu.Metamodel;
using MetaKind = Karu.Metamodel.ContractKind;

namespace Karu.Tests;

/// <summary>
/// add-record-ownership: the record-ownership spec scenarios on a code-built model. One copy, linked into the SQLite and
/// PostgreSQL test projects. Customer and Order are owned by their <c>owner</c> field (staff role Support), Payment via
/// its <c>order</c>; an order's lines may name a customer to gift; Product is not owned.
/// </summary>
internal sealed class OwnershipScenarios
{
    public sealed record Db(IDialectProvider Provider, Func<DbConnection> Open);

    static Label L(string entity, string name) => Label.ForField("shop", entity, name);
    static FieldDef S(string entity, string name, bool required = true, bool unique = false, bool readOnly = false) =>
        new(name, FieldType.String, Naming.Column(name), L(entity, name), required: required, unique: unique, max: 300, readOnly: readOnly);
    static FieldDef Ref(string entity, string name, string target, bool required = true) =>
        new(name, FieldType.Ref, Naming.ReferenceColumn(name), L(entity, name), required: required,
            target: new ReferenceTarget("Shop." + target, Naming.Table("shop", target)));

    static readonly string[] Staff = ["Support"];

    static readonly EntityDef Product = new("shop", "Product", [S("Product", "name")]);
    static readonly EntityDef Customer = new("shop", "Customer",
        [S("Customer", "owner", required: false, unique: true, readOnly: true), S("Customer", "name")])
    { Ownership = new OwnershipDef("owner", null, Staff) };
    static readonly EntityDef Order = new("shop", "Order",
        [S("Order", "owner", required: true, readOnly: true), Ref("Order", "customer", "Customer"), S("Order", "note", required: false)],
        isAggregate: true, children: [new ChildCollectionDef("lines", "Shop.OrderLine", new Label("shop.Order.lines", "Lines"))])
    { Ownership = new OwnershipDef("owner", null, Staff) };
    static readonly EntityDef OrderLine = new("shop", "OrderLine",
        [Ref("OrderLine", "product", "Product"), Ref("OrderLine", "gift", "Customer", required: false)],
        owner: new OwnerDef("Shop.Order", "lines"),
        ownerField: FieldDef.ForOwner("shop", "OrderLine", "Order", new ReferenceTarget("Shop.Order", Naming.Table("shop", "Order"))));
    static readonly EntityDef Payment = new("shop", "Payment",
        [Ref("Payment", "order", "Order"), new("amount", FieldType.Int, "amount", L("Payment", "amount"), required: true)])
    { Ownership = new OwnershipDef(null, "order") };
    static readonly EntityDef[] Entities = [Product, Customer, Order, OrderLine, Payment];

    static readonly QueryDef Customers = new("Customers", "shop", "Shop.Customer", ["id", "name"], null, [new OrderDef("name")]);
    static readonly CommandDef Touch = new("Touch", "shop", "Shop.Customer", CommandKind.Custom, null, null, [], [], [], handler: "Shop.Pass");
    static readonly CommandDef Gift = new("Gift", "shop", "Shop.Order", CommandKind.Custom, null, null,
        [Ref("Gift", "to", "Customer")], [], [], handler: "Shop.Replace");
    static readonly CommandDef Replace = new("Replace", "shop", "Shop.Order", CommandKind.Custom, null, null, [], [], [], handler: "Shop.Replace");

    static Caller User(string name, string role) => new(name, new HashSet<string> { role }) { Subject = "dev:" + name };
    static readonly Caller Ann = User("ann", "Customer");
    static readonly Caller Bob = User("bob", "Customer");
    static readonly Caller Sue = User("sue", "Support");
    static readonly Caller Anonymous = new(null, new HashSet<string>());

    readonly Db db;
    readonly AppModel model;
    readonly Handler handler = new();
    readonly RecordService records;
    readonly CommandService commands;
    readonly long widget;

    public OwnershipScenarios(Db db)
    {
        this.db = db;
        var replace = new ContractDef("Replace", "shop", MetaKind.CommandHandler, "Shop.Order", null, [], data: new([], ["Shop.Order"], []));
        var pass = new ContractDef("Pass", "shop", MetaKind.CommandHandler, "Shop.Customer", null, []);
        model = new AppModel("shop", "Shop", [new FeatureDef("shop", "Shop", Entities, [Customers])
            { Commands = [Touch, Gift, Replace], Contracts = [replace, pass] }], [new DataSourceDef("default", "sqlite", null)]);
        var invoker = new InProcessInvoker([new BoundContract(SchemaMap.Contract(replace, model), handler),
            new BoundContract(SchemaMap.Contract(pass, model), new Handler())]);
        using (var c = db.Open())
            foreach (var e in Entities)
                c.Execute(string.Join("\n", SchemaOperation.ForNewEntity(e).Select(db.Provider.Ddl.Render)));
        records = new RecordService(db.Provider, model, invoker);
        commands = new CommandService(db.Provider, model, extensions: invoker);
        widget = Created(records.Create(Product, Json(new { name = "Widget" })));
    }

    static JsonElement Json(object value) => JsonSerializer.SerializeToElement(value);

    static long Created(CreateResult r)
    {
        Assert.True(r.IsValid, string.Join("; ", r.Errors.Select(e => $"{e.Field}:{e.Code}:{e.Message}")));
        return Convert.ToInt64(r.Record!["id"]);
    }

    long NewCustomer(Caller caller, string name) => Created(records.Create(Customer, Json(new { name }), caller));
    long NewOrder(Caller caller, long customer) => Created(records.Create(Order, Json(new { customer }), caller));

    string? Owner(EntityDef entity, long id)
    {
        using var c = db.Open();
        return c.ExecuteScalar<string?>($"SELECT owner FROM {entity.Table} WHERE id = {id}");
    }

    static FieldError One(IReadOnlyList<FieldError> errors) => Assert.Single(errors);

    /// <summary>"Two customers", "Another user's record by id", "Staff" and "Anonymous caller": every read path shows only
    /// the caller's records; staff see all, a caller without identity none.</summary>
    public void Reads_show_only_the_callers_own_records()
    {
        var ann = NewCustomer(Ann, "Ann");
        var bob = NewCustomer(Bob, "Bob");
        Assert.Equal("dev:ann", Owner(Customer, ann));
        Assert.Equal("dev:bob", Owner(Customer, bob));

        var list = records.List(Customer, new ListRequest(), Ann);
        Assert.Equal(1, list.Total);
        Assert.Equal(ann, Convert.ToInt64(Assert.Single(list.Items)["id"]));
        var query = records.Query(Customers, new ListRequest(), Ann);
        Assert.Equal((1, "Ann"), (query.Total, (string?)Assert.Single(query.Items)["name"]));
        var lookup = records.Lookup(Customer, null, null, Ann);
        Assert.Equal(ann, Assert.Single(lookup.Items).Id.AsInt64());
        Assert.Null(records.Get(Customer, bob, Ann));
        Assert.NotNull(records.Get(Customer, ann, Ann));

        Assert.Equal(2, records.List(Customer, new ListRequest(), Sue).Total);
        Assert.Equal(0, records.List(Customer, new ListRequest(), Anonymous).Total);
        Assert.Equal(0, records.Lookup(Customer, null, null, Caller.Unrestricted).Total);
    }

    /// <summary>"Via a reference": a payment belongs to the owner of its order.</summary>
    public void Via_filters_through_the_reference()
    {
        var annOrder = NewOrder(Ann, NewCustomer(Ann, "Ann"));
        var bobOrder = NewOrder(Bob, NewCustomer(Bob, "Bob"));
        var annPayment = Created(records.Create(Payment, Json(new { order = annOrder, amount = 10 }), Ann));
        Created(records.Create(Payment, Json(new { order = bobOrder, amount = 20 }), Bob));

        var mine = records.List(Payment, new ListRequest(), Ann);
        Assert.Equal(annPayment, Convert.ToInt64(Assert.Single(mine.Items)["id"]));
        Assert.Equal(2, records.List(Payment, new ListRequest(), Sue).Total);
        // A payment on bob's order is a reference ann cannot make.
        var refused = records.Create(Payment, Json(new { order = bobOrder, amount = 5 }), Ann);
        Assert.Equal(("order", "reference"), (One(refused.Errors).Field, One(refused.Errors).Code));
    }

    /// <summary>"Create stamps the owner", "Sending the owner": a sent owner is readOnly; no identity is required.</summary>
    public void Create_stamps_the_owner_and_refuses_a_sent_one()
    {
        var sent = records.Create(Customer, Json(new { name = "Ann", owner = "dev:bob" }), Ann);
        var e = One(sent.Errors);
        Assert.Equal(("owner", "readOnly", "Owner is set from the signed-in user and cannot be sent."), (e.Field, e.Code, e.Message));
        Assert.Equal(0, records.List(Customer, new ListRequest()).Total);

        var anonymous = records.Create(Customer, Json(new { name = "Nobody" }), Anonymous);
        e = One(anonymous.Errors);
        Assert.Equal(("owner", "required", "Sign in to create a Customer."), (e.Field, e.Code, e.Message));

        // A staff caller's own record is stamped with the staff identity.
        Assert.Equal("dev:sue", Owner(Customer, NewCustomer(Sue, "Sue")));
    }

    /// <summary>"Another user's record on update", "Changing the owner": others' records are missing on update, delete and
    /// commands; the owner never changes.</summary>
    public void Writes_on_others_records_are_missing_and_the_owner_stays()
    {
        var ann = NewCustomer(Ann, "Ann");
        var bob = NewCustomer(Bob, "Bob");

        Assert.True(records.Update(Customer, bob, Json(new { name = "Taken" }), Ann).NotFound);
        Assert.Equal(DeleteStatus.Missing, records.Delete(Customer, bob, Ann).Status);
        Assert.Equal(CommandStatus.NotFound, commands.Run(Touch, bob, Json(new { }), Ann).Status);
        Assert.Equal("Bob", (string?)records.Get(Customer, bob)!["name"]);

        var change = records.Update(Customer, ann, Json(new { name = "Ann", owner = "dev:bob" }), Ann);
        Assert.Equal(("owner", "readOnly"), (One(change.Errors).Field, One(change.Errors).Code));
        var renamed = records.Update(Customer, ann, Json(new { name = "Ann B." }), Ann);
        Assert.True(renamed.Errors.Count == 0, string.Join("; ", renamed.Errors));
        Assert.Equal("dev:ann", Owner(Customer, ann));

        // Staff may change anyone's record; the owner stays.
        Assert.Empty(records.Update(Customer, ann, Json(new { name = "Ann C." }), Sue).Errors);
        Assert.Equal("dev:ann", Owner(Customer, ann));
    }

    /// <summary>"A cart for another user's profile", "Own profile": references to owned records, in root fields, child rows
    /// and command inputs, must be records the caller may see.</summary>
    public void References_to_owned_records_must_be_visible()
    {
        var ann = NewCustomer(Ann, "Ann");
        var bob = NewCustomer(Bob, "Bob");

        var refused = records.Create(Order, Json(new { customer = bob }), Ann);
        var e = One(refused.Errors);
        Assert.Equal(("customer", "reference", $"Customer {bob} does not exist."), (e.Field, e.Code, e.Message));
        var order = NewOrder(Ann, ann);
        Assert.Equal("dev:ann", Owner(Order, order));

        var line = records.Create(Order, Json(new { customer = ann, lines = new[] { new { product = widget, gift = bob } } }), Ann);
        e = One(line.Errors);
        Assert.EndsWith("gift", e.Field);
        Assert.Equal("reference", e.Code);
        Created(records.Create(Order, Json(new { customer = ann, lines = new[] { new { product = widget, gift = ann } } }), Ann));

        var gift = commands.Run(Gift, order, Json(new { to = bob }), Ann);
        Assert.Equal(("to", "reference"), (One(gift.Errors).Field, One(gift.Errors).Code));
        Assert.True(commands.Run(Gift, order, Json(new { to = ann }), Ann).IsOk);

        // Staff may reference any customer.
        Assert.Equal("dev:sue", Owner(Order, NewOrder(Sue, bob)));
    }

    /// <summary>"A handler keeps the owner": a handler's nested create may set the owner (and references anyone's records);
    /// without one it is the caller's identity; a handler that changes the owner fails the request.</summary>
    public void Handlers_set_the_owner_only_on_their_creates()
    {
        var ann = NewCustomer(Ann, "Ann");
        var order = NewOrder(Ann, ann);
        long copy = 0, stamped = 0;
        handler.Action = (record, context) =>
        {
            copy = context.Data.Create("Order", new Dictionary<string, object?> { ["owner"] = record.Get<string>("owner"), ["customer"] = record.Ref("customer")!.Id });
            stamped = context.Data.Create("Order", new Dictionary<string, object?> { ["customer"] = record.Ref("customer")!.Id });
            return HandlerResult.Ok;
        };
        var run = commands.Run(Replace, order, Json(new { }), Sue);
        Assert.True(run.IsOk, string.Join("; ", run.Errors));
        Assert.Equal("dev:ann", Owner(Order, copy));
        Assert.Equal("dev:sue", Owner(Order, stamped));

        handler.Action = (_, _) => HandlerResult.Ok.Set("owner", "dev:sue");
        var failed = Assert.Throws<ExtensionFailedException>(() => commands.Run(Replace, order, Json(new { }), Sue));
        Assert.Contains("the owner field", failed.Message);
        Assert.Equal("dev:ann", Owner(Order, order));
    }

    sealed class Handler : CommandHandler
    {
        public Func<EntityRecord, HandlerContext, HandlerResult> Action { get; set; } = (_, _) => HandlerResult.Ok;
        public override HandlerResult Handle(EntityRecord record, EntityRecord input, HandlerContext context) => Action(record, context);
    }
}
