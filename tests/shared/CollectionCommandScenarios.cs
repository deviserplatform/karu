using System.Data.Common;
using System.Text.Json;
using Dapper;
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
/// add-collection-commands D5–D7: the collection-commands spec scenarios on a code-built model with the runtime
/// platform context (so the audit trail is on). One copy, linked into the SQLite and PostgreSQL test projects. A
/// <c>Cart</c> root whose <c>lines</c> (product, quantity at most 1000000; the rule <c>LineLimit</c> refuses a quantity
/// above <see cref="LineLimit.Limit"/>) are keyed by <c>product</c> and read-only while it is CheckedOut. Commands:
/// <c>AddItem</c> and <c>ChangeItem</c> merge quantities, <c>AddOnce</c> and <c>SetItem</c> do not, <c>RemoveItem</c>.
/// AddItem emits <c>CartChanged</c>, whose subscriber counts its calls. An <c>Order</c> root whose <c>lines</c> (product
/// key, quantity, a required <c>sku</c>) are edited by <c>AddOrderItem</c> (<c>fields: [quantity]</c>, merge) and
/// <c>RemoveOrderItem</c>, both with the handler <c>Shop.Reprice</c> (D6).
/// </summary>
internal sealed class CollectionCommandScenarios : IApproverDirectory
{
    public sealed record Db(IDialectProvider Provider, Func<DbConnection> Open);

    static Label L(string owner, string name) => Label.ForField("shop", owner, name);
    static ReferenceTarget To(string entity) => new("Shop." + entity, Naming.Table("shop", entity));

    static readonly EntityDef Product = new("shop", "Product", [new("name", FieldType.String, "name", L("Product", "name"), required: true, max: 100)]);

    static readonly EntityDef Cart = new("shop", "Cart",
        [
            new("note", FieldType.String, "note", L("Cart", "note"), max: 100),
            new("status", FieldType.Enum, "status", L("Cart", "status"), required: true, enumValues: ["Open", "CheckedOut"], defaultValue: "Open"),
        ], isAggregate: true,
        children: [new ChildCollectionDef("lines", "Shop.CartLine", new Label("shop.Cart.lines", "Lines"), new CondCompare("status", CondOp.Eq, "CheckedOut"), Key: "product")]);

    static readonly FieldDef LineProduct = new("product", FieldType.Ref, Naming.ReferenceColumn("product"), L("CartLine", "product"), required: true, target: To("Product"));
    static readonly FieldDef LineQuantity = new("quantity", FieldType.Int, "quantity", L("CartLine", "quantity"), required: true, min: 1, max: 1000000);

    static readonly EntityDef CartLine = new("shop", "CartLine", [LineProduct, LineQuantity],
        owner: new OwnerDef("Shop.Cart", "lines"), ownerField: FieldDef.ForOwner("shop", "CartLine", "Cart", To("Cart")))
    { Rules = ["Shop.LineLimit"] };

    static readonly EntityDef Order = new("shop", "Order",
        [new("number", FieldType.String, "number", L("Order", "number"), required: true, max: 20)], isAggregate: true,
        children: [new ChildCollectionDef("lines", "Shop.OrderLine", new Label("shop.Order.lines", "Lines"), Key: "product")]);

    static readonly FieldDef OrderProduct = new("product", FieldType.Ref, Naming.ReferenceColumn("product"), L("OrderLine", "product"), required: true, target: To("Product"));
    static readonly FieldDef OrderQuantity = new("quantity", FieldType.Int, "quantity", L("OrderLine", "quantity"), required: true, min: 1);

    static readonly EntityDef OrderLine = new("shop", "OrderLine",
        [OrderProduct, OrderQuantity, new("sku", FieldType.String, "sku", L("OrderLine", "sku"), required: true, max: 40)],
        owner: new OwnerDef("Shop.Order", "lines"), ownerField: FieldDef.ForOwner("shop", "OrderLine", "Order", To("Order")));

    static readonly CommandDef AddOrderItem = new("AddOrderItem", "shop", "Shop.Order", CommandKind.Custom, null, null,
        [OrderProduct, OrderQuantity], [], [], handler: "Shop.Reprice",
        collection: new CollectionActionDef("lines", CollectionAction.Add, "product", ["quantity"], ["quantity"]));
    static readonly CommandDef RemoveOrderItem = new("RemoveOrderItem", "shop", "Shop.Order", CommandKind.Custom, null, null,
        [OrderProduct], [], [], handler: "Shop.Reprice",
        collection: new CollectionActionDef("lines", CollectionAction.Remove, "product", [], []));

    static CommandDef Collection(string name, CollectionAction action, bool merge, IReadOnlyList<string>? emits = null)
    {
        var fields = action == CollectionAction.Remove ? Array.Empty<string>() : ["quantity"];
        var def = new CollectionActionDef("lines", action, "product", fields, merge ? ["quantity"] : []);
        IReadOnlyList<FieldDef> input = action switch
        {
            CollectionAction.Remove => [LineProduct],
            CollectionAction.Add => [LineProduct, LineQuantity],
            _ => [LineProduct, LineQuantity, new("newProduct", FieldType.Ref, Naming.ReferenceColumn("newProduct"),
                new Label($"shop.commands.{name}.newProduct", "New product"), target: To("Product"))],
        };
        return new(name, "shop", "Shop.Cart", CommandKind.Custom, null, null, input, [], [], emits: emits, collection: def);
    }

    static readonly CommandDef AddItem = Collection("AddItem", CollectionAction.Add, merge: true, emits: ["Shop.CartChanged"]);
    static readonly CommandDef AddOnce = Collection("AddOnce", CollectionAction.Add, merge: false);
    static readonly CommandDef ChangeItem = Collection("ChangeItem", CollectionAction.Change, merge: true);
    static readonly CommandDef SetItem = Collection("SetItem", CollectionAction.Change, merge: false);
    static readonly CommandDef RemoveItem = Collection("RemoveItem", CollectionAction.Remove, merge: false);

    readonly Db db;
    readonly AppModel model;
    readonly LineLimit limit = new();
    readonly Counter counter = new();
    readonly Reprice reprice = new();
    readonly CommandService commands;
    readonly RecordService records;
    readonly Caller ann = new("ann", new HashSet<string>()) { Subject = "dev:ann" };
    readonly long p1, p2, p3;

    public CollectionCommandScenarios(Db db)
    {
        this.db = db;
        var lineLimit = new ContractDef("LineLimit", "shop", MetaKind.Rule, "Shop.CartLine", null, []);
        var count = new ContractDef("CountChanges", "shop", MetaKind.EventHandler, "", null, [], "Shop.CartChanged");
        var repriceContract = new ContractDef("Reprice", "shop", MetaKind.CommandHandler, "Shop.Order", null, []);
        model = new AppModel("shop", "Shop", [new FeatureDef("shop", "Shop", [Product, Cart, CartLine, Order, OrderLine], [])
        {
            Commands = [AddItem, AddOnce, ChangeItem, SetItem, RemoveItem, AddOrderItem, RemoveOrderItem],
            Contracts = [lineLimit, count, repriceContract],
            Events = [new EventDef("CartChanged", "shop", [])],
            Subscribers = [new SubscriberDef("Shop.CartChanged", "Shop.CountChanges", "shop")],
        }], [new DataSourceDef("default", "sqlite", null)]);
        var invoker = new InProcessInvoker([new BoundContract(SchemaMap.Contract(lineLimit, model), limit),
            new BoundContract(SchemaMap.Contract(count, model), counter), new BoundContract(SchemaMap.Contract(repriceContract, model), reprice)]);
        db.Provider.RegisterTypeHandlers();
        using (var c = db.Open())
            foreach (var e in new[] { Product, Cart, CartLine, Order, OrderLine })
                c.Execute(string.Join("\n", SchemaOperation.ForNewEntity(e).Select(db.Provider.Ddl.Render)));
        new PlatformMigrationRunner(db.Provider.PlatformMigrations).Initialize((c, t) => new PlatformRegistrySynchronizer(db.Provider).Synchronize(model, c, t));
        var users = new PlatformUserStore(db.Provider);
        users.Upsert("dev:ann", "ann", null);
        var runtime = new ApprovalRuntimeContext(users, this, "collection-commit", name => "dev:" + name);
        records = new RecordService(db.Provider, model, invoker, runtime);
        commands = new CommandService(db.Provider, model, extensions: invoker, approvals: runtime);
        p1 = Create(Product, new { name = "P1" });
        p2 = Create(Product, new { name = "P2" });
        p3 = Create(Product, new { name = "P3" });
    }

    public ApproverIdentity? Find(string subject) => subject == "dev:ann" ? new(subject, subject, []) : null;
    public IReadOnlyList<ApproverIdentity> ForRole(string role) => [];
    public bool HasRole(string subject, string role) => false;

    static JsonElement Json(object value) => JsonSerializer.SerializeToElement(value);

    long Create(EntityDef entity, object body)
    {
        var r = records.Create(entity, Json(body), ann);
        Assert.True(r.IsValid, string.Join("; ", r.Errors.Select(e => $"{e.Field}:{e.Code}:{e.Message}")));
        return Convert.ToInt64(r.Record!["id"]);
    }

    long NewCart(string status = "Open", params (long Product, int Quantity)[] lines) =>
        Create(Cart, new { status, lines = lines.Select(l => new { product = l.Product, quantity = l.Quantity }).ToArray() });

    CommandResult Run(CommandDef command, long cart, object input) => commands.Run(command, cart, Json(input), ann);

    static string Errors(CommandResult r) => string.Join("; ", r.Errors.Select(e => $"{e.Field}:{e.Code}:{e.Message}"));

    /// <summary>The live lines of a cart as (id, product, quantity), in id order.</summary>
    List<(long Id, long Product, int Quantity)> Lines(long cart)
    {
        using var c = db.Open();
        return c.Query($"SELECT id, product_id, quantity FROM shop_cart_line WHERE cart_id = {cart} AND deleted_at IS NULL ORDER BY id")
            .Select(r => ((long)Convert.ToInt64(r.id), (long)Convert.ToInt64(r.product_id), (int)Convert.ToInt32(r.quantity))).ToList();
    }

    bool Deleted(long line)
    {
        using var c = db.Open();
        return c.ExecuteScalar<long>($"SELECT COUNT(*) FROM shop_cart_line WHERE id = {line} AND deleted_at IS NOT NULL") == 1;
    }

    /// <summary>The audit entries after <paramref name="after"/> as "Entity#id Action Command", oldest first.</summary>
    List<string> Audit(long after = 0)
    {
        using var c = db.Open();
        return c.Query($"SELECT e.record_key, e.action, e.command_name, t.qualified_name FROM karu_audit_entry e JOIN karu_entity_type t ON t.id = e.entity_type_id WHERE e.id > {after} ORDER BY e.id")
            .Select(r => $"{r.qualified_name}#{Convert.ToInt64(r.record_key)} {r.action} {r.command_name ?? "-"}").ToList();
    }

    long LastAudit()
    {
        using var c = db.Open();
        return c.ExecuteScalar<long?>("SELECT MAX(id) FROM karu_audit_entry") ?? 0;
    }

    /// <summary>"Add a new product".</summary>
    public void Add_a_new_product()
    {
        var cart = NewCart(lines: (p1, 2));

        var r = Run(AddItem, cart, new { product = p2, quantity = 1 });

        Assert.True(r.IsOk, Errors(r));
        Assert.Equal([(p1, 2), (p2, 1)], Lines(cart).Select(l => (l.Product, l.Quantity)));
    }

    /// <summary>"Add a product that is there": the quantities are summed into the line, which keeps its id.</summary>
    public void Add_a_product_that_is_there()
    {
        var cart = NewCart(lines: (p1, 2));
        var line = Lines(cart)[0].Id;

        Assert.True(Run(AddItem, cart, new { product = p1, quantity = 3 }).IsOk);

        Assert.Equal([(line, p1, 5)], Lines(cart));
    }

    /// <summary>Without merge, adding a key that is there is 422 duplicateKey at the key input.</summary>
    public void Add_without_merge_refuses_a_key_that_is_there()
    {
        var cart = NewCart(lines: (p1, 2));
        var before = Lines(cart);

        var r = Run(AddOnce, cart, new { product = p1, quantity = 3 });

        Assert.Equal(CommandStatus.Invalid, r.Status);
        var error = Assert.Single(r.Errors);
        Assert.Equal(("product", "duplicateKey"), (error.Field, error.Code));
        Assert.Contains("P1", error.Message);
        Assert.Equal(before, Lines(cart));
    }

    /// <summary>"A sum over the maximum": 422 max at the input, the line unchanged.</summary>
    public void A_sum_over_the_maximum()
    {
        var cart = NewCart(lines: (p1, 999999));
        var before = Lines(cart);

        var r = Run(AddItem, cart, new { product = p1, quantity = 2 });

        Assert.Equal(CommandStatus.Invalid, r.Status);
        var error = Assert.Single(r.Errors);
        Assert.Equal(("quantity", "max"), (error.Field, error.Code));
        Assert.Equal(before, Lines(cart));
    }

    /// <summary>"Change a quantity": the line keeps its id.</summary>
    public void Change_a_quantity()
    {
        var cart = NewCart(lines: (p1, 2));
        var line = Lines(cart)[0].Id;

        Assert.True(Run(ChangeItem, cart, new { product = p1, quantity = 7 }).IsOk);

        Assert.Equal([(line, p1, 7)], Lines(cart));
    }

    /// <summary>"Swap to a product that is there": the quantities are summed into that line, the old one is soft-deleted.</summary>
    public void Swap_to_a_product_that_is_there()
    {
        var cart = NewCart(lines: [(p1, 2), (p2, 1)]);
        var (first, second) = (Lines(cart)[0].Id, Lines(cart)[1].Id);

        var r = Run(ChangeItem, cart, new { product = p1, quantity = 2, newProduct = p2 });

        Assert.True(r.IsOk, Errors(r));
        Assert.Equal([(second, p2, 3)], Lines(cart));
        Assert.True(Deleted(first));
    }

    /// <summary>A swap to a product that is not there removes the line and adds one with a new id.</summary>
    public void Swap_to_a_new_product_adds_a_new_line()
    {
        var cart = NewCart(lines: [(p1, 2), (p2, 1)]);
        var first = Lines(cart)[0].Id;

        Assert.True(Run(ChangeItem, cart, new { product = p1, quantity = 4, newProduct = p3 }).IsOk);

        var lines = Lines(cart);
        Assert.Equal([(p2, 1), (p3, 4)], lines.Select(l => (l.Product, l.Quantity)));
        Assert.DoesNotContain(lines, l => l.Id == first);
        Assert.True(Deleted(first));
    }

    /// <summary>Without merge, a swap to a product that is there is 422 duplicateKey at newProduct.</summary>
    public void Swap_without_merge_refuses_a_key_that_is_there()
    {
        var cart = NewCart(lines: [(p1, 2), (p2, 1)]);
        var before = Lines(cart);

        var r = Run(SetItem, cart, new { product = p1, quantity = 2, newProduct = p2 });

        var error = Assert.Single(r.Errors);
        Assert.Equal(("newProduct", "duplicateKey"), (error.Field, error.Code));
        Assert.Equal(before, Lines(cart));
    }

    /// <summary>"A product that is not in the cart": change and remove are 422 notFound at the key input.</summary>
    public void A_product_that_is_not_in_the_cart()
    {
        var cart = NewCart(lines: (p1, 2));
        var before = Lines(cart);
        var audit = LastAudit();

        foreach (var r in new[] { Run(ChangeItem, cart, new { product = p3, quantity = 1 }), Run(RemoveItem, cart, new { product = p3 }) })
        {
            Assert.Equal(CommandStatus.Invalid, r.Status);
            var error = Assert.Single(r.Errors);
            Assert.Equal(("product", "notFound"), (error.Field, error.Code));
        }
        Assert.Equal(before, Lines(cart));
        Assert.Empty(Audit(audit));
    }

    /// <summary>"Remove a line": the line is soft-deleted, and the audit records it as Deleted under one Command entry.</summary>
    public void Remove_a_line()
    {
        var cart = NewCart(lines: [(p1, 2), (p2, 1)]);
        var second = Lines(cart)[1].Id;
        var audit = LastAudit();

        Assert.True(Run(RemoveItem, cart, new { product = p2 }).IsOk);

        Assert.Equal([(p1, 2)], Lines(cart).Select(l => (l.Product, l.Quantity)));
        Assert.Equal([$"Shop.Cart#{cart} Command Shop.RemoveItem", $"Shop.CartLine#{second} Deleted -"], Audit(audit));
    }

    /// <summary>An add writes the child Created entry under one Command entry, fires the command's events once, and a
    /// merge writes the line's Updated entry.</summary>
    public void Add_writes_the_audit_and_fires_the_events()
    {
        var cart = NewCart(lines: (p1, 2));
        var line = Lines(cart)[0].Id;
        var audit = LastAudit();

        Assert.True(Run(AddItem, cart, new { product = p2, quantity = 1 }).IsOk);
        var added = Lines(cart)[1].Id;
        Assert.Equal([$"Shop.Cart#{cart} Command Shop.AddItem", $"Shop.CartLine#{added} Created -"], Audit(audit));
        Assert.Equal(1, counter.Calls);

        audit = LastAudit();
        Assert.True(Run(AddItem, cart, new { product = p1, quantity = 1 }).IsOk);
        Assert.Equal([$"Shop.Cart#{cart} Command Shop.AddItem", $"Shop.CartLine#{line} Updated -"], Audit(audit));
        Assert.Equal(2, counter.Calls);
    }

    /// <summary>"Lines of a checked-out cart": 409 notAvailable at the collection, before any other check.</summary>
    public void Lines_of_a_checked_out_cart()
    {
        var cart = NewCart("CheckedOut", (p1, 2));

        foreach (var r in new[] { Run(AddItem, cart, new { product = p2, quantity = 1 }), Run(RemoveItem, cart, new { product = p3 }) })
        {
            Assert.Equal(CommandStatus.NotAvailable, r.Status);
            var error = Assert.Single(r.Errors);
            Assert.Equal(("lines", "notAvailable"), (error.Field, error.Code));
        }
        Assert.Equal([(p1, 2)], Lines(cart).Select(l => (l.Product, l.Quantity)));
    }

    /// <summary>"A child rule refuses the item": a rule error at the input, nothing written.</summary>
    public void A_child_rule_refuses_the_item()
    {
        var cart = NewCart(lines: (p1, 2));
        limit.Limit = 10;

        var r = Run(AddItem, cart, new { product = p2, quantity = 11 });

        Assert.Equal(CommandStatus.Invalid, r.Status);
        var error = Assert.Single(r.Errors);
        Assert.Equal(("quantity", "rule"), (error.Field, error.Code));
        Assert.Equal([(p1, 2)], Lines(cart).Select(l => (l.Product, l.Quantity)));
    }

    /// <summary>An error of a stored item the action did not touch keeps its collection path.</summary>
    public void An_untouched_item_error_keeps_its_path()
    {
        var cart = NewCart(lines: [(p1, 20), (p2, 1)]);
        limit.Limit = 10;

        var r = Run(ChangeItem, cart, new { product = p2, quantity = 3 });

        var error = Assert.Single(r.Errors);
        Assert.Equal(("lines[0].quantity", "rule"), (error.Field, error.Code));
    }

    long NewOrder() => Create(Order, new { number = "O-1", lines = new object[] { new { product = p1, quantity = 1, sku = "S-P1" }, new { product = p2, quantity = 2, sku = "S-P2" } } });

    /// <summary>The live lines of an order as (id, product, quantity, sku), in id order.</summary>
    List<(long Id, long Product, int Quantity, string Sku)> OrderLines(long order)
    {
        using var c = db.Open();
        return c.Query($"SELECT id, product_id, quantity, sku FROM shop_order_line WHERE order_id = {order} AND deleted_at IS NULL ORDER BY id")
            .Select(r => ((long)Convert.ToInt64(r.id), (long)Convert.ToInt64(r.product_id), (int)Convert.ToInt32(r.quantity), (string)r.sku)).ToList();
    }

    static Dictionary<string, object?> V(params (string Key, object? Value)[] values) => values.ToDictionary(v => v.Key, v => v.Value);

    /// <summary>"Re-price after adding a line": the handler sees the stored lines with their ids and the new line with id
    /// null, only its key and quantity set; the lines it returns are written.</summary>
    public void Handlers_see_the_proposed_collection()
    {
        var order = NewOrder();
        var before = OrderLines(order);
        reprice.Action = record =>
        {
            var lines = record.Children("lines");
            Assert.Equal([before[0].Id, before[1].Id, null], lines.Select(l => l.Id));
            Assert.Equal("S-P1", lines[0].Get<string>("sku"));
            Assert.Equal(p3, lines[2].Ref("product")!.Id);
            Assert.Equal("P3", lines[2].Ref("product")!.Display);
            Assert.Equal(1, lines[2].Get<int>("quantity"));
            Assert.Null(lines[2].Get<string?>("sku"));
            return HandlerResult.Ok.SetChildren("lines", lines.Select(l => V(("id", l.Id), ("product", l.Ref("product")!.Id),
                ("quantity", l.Get<int>("quantity")), ("sku", l.Get<string?>("sku") ?? "S-" + l.Ref("product")!.Display))));
        };

        var r = Run(AddOrderItem, order, new { product = p3, quantity = 1 });

        Assert.True(r.IsOk, Errors(r));
        Assert.Equal([.. before, (OrderLines(order)[2].Id, p3, 1, "S-P3")], OrderLines(order));
    }

    /// <summary>A handler that does not replace the collection gets the action's result written: a merge into a stored
    /// line, which keeps its sku.</summary>
    public void Without_a_replacement_the_action_is_written()
    {
        var order = NewOrder();
        var before = OrderLines(order);

        Assert.True(Run(AddOrderItem, order, new { product = p1, quantity = 4 }).IsOk);

        Assert.Equal([before[0] with { Quantity = 5 }, before[1]], OrderLines(order));
    }

    /// <summary>A <c>fields:</c> handler that leaves the new line's required sku unset is an extension failure; nothing
    /// is written.</summary>
    public void A_handler_that_leaves_a_required_field_unset_fails()
    {
        var order = NewOrder();
        var before = OrderLines(order);
        reprice.Action = _ => HandlerResult.Ok;

        var failure = Assert.Throws<ExtensionFailedException>(() => Run(AddOrderItem, order, new { product = p3, quantity = 1 }));

        Assert.Contains("lines[2]", failure.Message);
        Assert.Contains("SetChildren", failure.Message);
        Assert.Equal(before, OrderLines(order));
    }

    /// <summary>"Collection command reads the proposed lines" (command-handlers): after a remove, the handler sees only
    /// the lines that are left.</summary>
    public void A_collection_command_handler_reads_the_proposed_lines()
    {
        var order = NewOrder();
        var before = OrderLines(order);
        IReadOnlyList<long?> seen = [];
        reprice.Action = record =>
        {
            seen = record.Children("lines").Select(l => l.Id).ToList();
            return HandlerResult.Ok;
        };

        Assert.True(Run(RemoveOrderItem, order, new { product = p2 }).IsOk);

        Assert.Equal([before[0].Id], seen);
        Assert.Equal([before[0]], OrderLines(order));
    }

    sealed class Reprice : CommandHandler
    {
        public Func<EntityRecord, HandlerResult> Action { get; set; } = _ => HandlerResult.Ok;
        public override HandlerResult Handle(EntityRecord record, EntityRecord input, HandlerContext context) => Action(record);
    }

    sealed class LineLimit : Rule
    {
        public int Limit { get; set; } = int.MaxValue;
        public override RuleResult Check(EntityRecord record) =>
            record.Get<int>("quantity") <= Limit ? RuleResult.Ok : RuleResult.Fail("quantity", $"At most {Limit} per line.");
    }

    sealed class Counter : EventSubscriber
    {
        public int Calls { get; private set; }
        public override SubscriberResult Handle(EventRecord e)
        {
            Calls++;
            return SubscriberResult.Ok;
        }
    }
}
