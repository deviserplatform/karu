using System.Data.Common;
using System.Text.Json;
using Dapper;
using Karu.Data.Commands;
using Karu.Data.Dialect;
using Karu.Data.Records;
using Karu.Data.Schema;
using Karu.Extensions;
using Karu.Extensions.Sdk;
using Karu.Metamodel;
using MetaKind = Karu.Metamodel.ContractKind;

namespace Karu.Tests;

/// <summary>
/// add-reference-snapshot D6 and D7: the entity-references "Reference conditions checked when the reference is set"
/// scenarios on a code-built model. One copy, linked into the SQLite and PostgreSQL test projects. A <c>Product</c> has
/// a <c>status</c> (Active or Discontinued). <c>CartLine.product</c>, <c>OrderLine.product</c> and <c>Pick.product</c>
/// have <c>refWhen: { status: Active }</c>. Commands: <c>AddItem</c> (merge) and <c>RemoveItem</c> on a cart's lines;
/// <c>PlaceOrder</c> on a cart, whose handler creates an Order with a line per cart line (a trusted nested write);
/// <c>Repoint</c> on a Pick, whose handler sets the product to its input; <c>Relist</c> on an Order, whose handler
/// replaces the lines with one for its input product.
/// </summary>
internal sealed class ReferenceConditionScenarios
{
    public sealed record Db(IDialectProvider Provider, Func<DbConnection> Open);

    static Label L(string owner, string name) => Label.ForField("shop", owner, name);
    static ReferenceTarget To(string entity) => new("Shop." + entity, Naming.Table("shop", entity));
    static readonly ConditionDef Active = new CondCompare("status", CondOp.Eq, "Active");

    static readonly EntityDef Product = new("shop", "Product",
    [
        new("name", FieldType.String, "name", L("Product", "name"), required: true, max: 100),
        new("status", FieldType.Enum, "status", L("Product", "status"), required: true, enumValues: ["Active", "Discontinued"], defaultValue: "Active"),
    ]);

    static FieldDef ProductRef(string owner, bool required = true) =>
        new FieldDef("product", FieldType.Ref, Naming.ReferenceColumn("product"), L(owner, "product"), required: required, target: To("Product"))
        { RefWhen = Active };

    static readonly FieldDef CartProduct = ProductRef("CartLine");
    static readonly FieldDef Quantity = new("quantity", FieldType.Int, "quantity", L("CartLine", "quantity"), required: true, min: 1);

    static readonly EntityDef Cart = new("shop", "Cart", [new("note", FieldType.String, "note", L("Cart", "note"), max: 100)], isAggregate: true,
        children: [new ChildCollectionDef("lines", "Shop.CartLine", new Label("shop.Cart.lines", "Lines"), Key: "product")]);
    static readonly EntityDef CartLine = new("shop", "CartLine", [CartProduct, Quantity],
        owner: new OwnerDef("Shop.Cart", "lines"), ownerField: FieldDef.ForOwner("shop", "CartLine", "Cart", To("Cart")));

    static readonly EntityDef Order = new("shop", "Order", [new("number", FieldType.String, "number", L("Order", "number"), required: true, max: 20)],
        isAggregate: true, children: [new ChildCollectionDef("lines", "Shop.OrderLine", new Label("shop.Order.lines", "Lines"), Key: "product")]);
    static readonly EntityDef OrderLine = new("shop", "OrderLine",
        [ProductRef("OrderLine"), new("quantity", FieldType.Int, "quantity", L("OrderLine", "quantity"), required: true, min: 1)],
        owner: new OwnerDef("Shop.Order", "lines"), ownerField: FieldDef.ForOwner("shop", "OrderLine", "Order", To("Order")));

    static readonly EntityDef Pick = new("shop", "Pick",
        [ProductRef("Pick", required: false), new("note", FieldType.String, "note", L("Pick", "note"), max: 100)]);

    static readonly FieldDef ToInput = new("to", FieldType.Ref, Naming.ReferenceColumn("to"), new Label("shop.commands.to", "To"), required: true, target: To("Product"));

    static readonly CommandDef AddItem = new("AddItem", "shop", "Shop.Cart", CommandKind.Custom, null, null, [CartProduct with { RefWhen = null }, Quantity], [], [],
        collection: new CollectionActionDef("lines", CollectionAction.Add, "product", ["quantity"], ["quantity"]));
    static readonly CommandDef RemoveItem = new("RemoveItem", "shop", "Shop.Cart", CommandKind.Custom, null, null, [CartProduct with { RefWhen = null }], [], [],
        collection: new CollectionActionDef("lines", CollectionAction.Remove, "product", [], []));
    static readonly CommandDef PlaceOrder = new("PlaceOrder", "shop", "Shop.Cart", CommandKind.Custom, null, null, [], [], [], handler: "Shop.Checkout");
    static readonly CommandDef Repoint = new("Repoint", "shop", "Shop.Pick", CommandKind.Custom, null, null, [ToInput], [], [], handler: "Shop.Point");
    static readonly CommandDef Relist = new("Relist", "shop", "Shop.Order", CommandKind.Custom, null, null, [ToInput], [], [], handler: "Shop.Relines");

    readonly Db db;
    readonly AppModel model;
    readonly CommandService commands;
    readonly RecordService records;
    readonly Caller ann = new("ann", new HashSet<string>()) { Subject = "dev:ann" };
    readonly long p1, p2, p4;

    public ReferenceConditionScenarios(Db db)
    {
        this.db = db;
        var checkout = new ContractDef("Checkout", "shop", MetaKind.CommandHandler, "Shop.Cart", null, [], data: new([], ["Shop.Order"], []));
        var point = new ContractDef("Point", "shop", MetaKind.CommandHandler, "Shop.Pick", null, []);
        var relines = new ContractDef("Relines", "shop", MetaKind.CommandHandler, "Shop.Order", null, []);
        model = new AppModel("shop", "Shop", [new FeatureDef("shop", "Shop", [Product, Cart, CartLine, Order, OrderLine, Pick], [])
        {
            Commands = [AddItem, RemoveItem, PlaceOrder, Repoint, Relist],
            Contracts = [checkout, point, relines],
        }], [new DataSourceDef("default", "sqlite", null)]);
        var invoker = new InProcessInvoker([
            new BoundContract(SchemaMap.Contract(checkout, model), new Checkout()),
            new BoundContract(SchemaMap.Contract(point, model), new Point()),
            new BoundContract(SchemaMap.Contract(relines, model), new Relines())]);
        db.Provider.RegisterTypeHandlers();
        using (var c = db.Open())
            foreach (var e in new[] { Product, Cart, CartLine, Order, OrderLine, Pick })
                c.Execute(string.Join("\n", SchemaOperation.ForNewEntity(e).Select(db.Provider.Ddl.Render)));
        records = new RecordService(db.Provider, model, invoker);
        commands = new CommandService(db.Provider, model, extensions: invoker);
        p1 = Create(Product, new { name = "P1" });
        p2 = Create(Product, new { name = "P2" });
        Create(Product, new { name = "P3" });
        p4 = Create(Product, new { name = "P4", status = "Discontinued" });
    }

    static JsonElement Json(object value) => JsonSerializer.SerializeToElement(value);

    long Create(EntityDef entity, object body)
    {
        var r = records.Create(entity, Json(body), ann);
        Assert.True(r.IsValid, string.Join("; ", r.Errors.Select(e => $"{e.Field}:{e.Code}:{e.Message}")));
        return Convert.ToInt64(r.Record!["id"]);
    }

    void SetStatus(long product, string status)
    {
        using var c = db.Open();
        c.Execute($"UPDATE shop_product SET status = '{status}' WHERE id = {product}");
    }

    CommandResult Run(CommandDef command, long id, object input) => commands.Run(command, id, Json(input), ann);

    static string Errors(IEnumerable<FieldError> errors) => string.Join("; ", errors.Select(e => $"{e.Field}:{e.Code}:{e.Message}"));

    /// <summary>The live lines of a cart as (product, quantity), in id order.</summary>
    List<(long Product, int Quantity)> CartLines(long cart)
    {
        using var c = db.Open();
        return c.Query($"SELECT product_id, quantity FROM shop_cart_line WHERE cart_id = {cart} AND deleted_at IS NULL ORDER BY id")
            .Select(r => ((long)Convert.ToInt64(r.product_id), (int)Convert.ToInt32(r.quantity))).ToList();
    }

    long Count(string table)
    {
        using var c = db.Open();
        return c.ExecuteScalar<long>($"SELECT COUNT(*) FROM {table}");
    }

    long? PickProduct(long pick)
    {
        using var c = db.Open();
        return c.ExecuteScalar<long?>($"SELECT product_id FROM shop_pick WHERE id = {pick}");
    }

    static void Unavailable(IReadOnlyList<FieldError> errors, string field, long product)
    {
        var error = Assert.Single(errors);
        Assert.Equal((field, "reference", $"Product {product} is not available."), (error.Field, error.Code, error.Message));
    }

    /// <summary>"Add a discontinued product": 422 reference at the key input; the cart is unchanged.</summary>
    public void Add_a_discontinued_product()
    {
        var cart = Create(Cart, new { lines = new[] { new { product = p1, quantity = 1 } } });

        var r = Run(AddItem, cart, new { product = p4, quantity = 1 });

        Assert.Equal(CommandStatus.Invalid, r.Status);
        Unavailable(r.Errors, "product", p4);
        Assert.Equal([(p1, 1)], CartLines(cart));
    }

    /// <summary>"Product discontinued after it was added": the line's reference does not change, so neither a merge into it
    /// nor a remove of another line checks it.</summary>
    public void Product_discontinued_after_it_was_added()
    {
        var cart = Create(Cart, new { lines = new[] { new { product = p1, quantity = 1 }, new { product = p2, quantity = 1 } } });
        SetStatus(p1, "Discontinued");

        var add = Run(AddItem, cart, new { product = p1, quantity = 2 });
        Assert.True(add.IsOk, Errors(add.Errors));
        var remove = Run(RemoveItem, cart, new { product = p2 });
        Assert.True(remove.IsOk, Errors(remove.Errors));

        Assert.Equal([(p1, 3)], CartLines(cart));
    }

    /// <summary>"Nested create by a handler": the handler's trusted create of an Order line for a discontinued product is
    /// refused; the request is 422 handler with the platform's message, and nothing is written.</summary>
    public void Nested_create_by_a_handler()
    {
        var cart = Create(Cart, new { lines = new[] { new { product = p1, quantity = 1 }, new { product = p2, quantity = 1 } } });
        SetStatus(p2, "Discontinued");

        var r = Run(PlaceOrder, cart, new { });

        Assert.Equal(CommandStatus.Invalid, r.Status);
        var error = Assert.Single(r.Errors);
        Assert.Equal(("handler", $"Product {p2} is not available."), (error.Code, error.Message));
        Assert.Equal(0, Count("shop_order"));
        Assert.Equal(0, Count("shop_order_line"));
    }

    /// <summary>With every product active the handler's nested create succeeds.</summary>
    public void Nested_create_of_active_products()
    {
        var cart = Create(Cart, new { lines = new[] { new { product = p1, quantity = 1 } } });

        var r = Run(PlaceOrder, cart, new { });

        Assert.True(r.IsOk, Errors(r.Errors));
        Assert.Equal(1, Count("shop_order_line"));
    }

    /// <summary>A root record: a create and an update that sets the reference are checked; an update that keeps it is not.</summary>
    public void A_root_reference_is_checked_when_set_or_changed()
    {
        Unavailable(records.Create(Pick, Json(new { product = p4 }), ann).Errors, "product", p4);
        Assert.True(records.Create(Pick, Json(new { product = (long?)null }), ann).IsValid);

        var pick = Create(Pick, new { product = p1, note = "a" });
        SetStatus(p1, "Discontinued");
        var kept = records.Update(Pick, pick, Json(new { product = p1, note = "b" }), ann);
        Assert.True(kept.IsValid, Errors(kept.Errors));

        var changed = records.Update(Pick, pick, Json(new { product = p4, note = "c" }), ann);
        Unavailable(changed.Errors, "product", p4);
        Assert.Equal(p1, PickProduct(pick));
    }

    /// <summary>The liveness check comes first: a missing product is "does not exist", not "not available".</summary>
    public void Liveness_comes_before_the_condition()
    {
        var error = Assert.Single(records.Create(Pick, Json(new { product = 999 }), ann).Errors);
        Assert.Equal(("product", "reference", "Product 999 does not exist."), (error.Field, error.Code, error.Message));
    }

    /// <summary>A submitted collection: a new item is checked at <c>lines[1].product</c>; a stored item that keeps its
    /// reference is not.</summary>
    public void A_submitted_collection_checks_new_and_relinked_items()
    {
        var cart = Create(Cart, new { lines = new[] { new { product = p1, quantity = 1 } } });
        SetStatus(p1, "Discontinued");
        var line = LineId(cart);

        var kept = records.Update(Cart, cart, Json(new { lines = new object[] { new { id = line, product = p1, quantity = 5 } } }), ann);
        Assert.True(kept.IsValid, Errors(kept.Errors));

        var added = records.Update(Cart, cart, Json(new { lines = new object[] { new { id = line, product = p1, quantity = 5 }, new { product = p4, quantity = 1 } } }), ann);
        Unavailable(added.Errors, "lines[1].product", p4);

        var relinked = records.Update(Cart, cart, Json(new { lines = new object[] { new { id = line, product = p4, quantity = 5 } } }), ann);
        Unavailable(relinked.Errors, "lines[0].product", p4);
        Assert.Equal([(p1, 5)], CartLines(cart));
    }

    long LineId(long cart)
    {
        using var c = db.Open();
        return c.ExecuteScalar<long>($"SELECT id FROM shop_cart_line WHERE cart_id = {cart}");
    }

    /// <summary>A handler's own change of a reference to a target that does not match: 422 reference at the field, not a
    /// handler failure.</summary>
    public void A_handler_change_of_a_reference()
    {
        var pick = Create(Pick, new { product = p1 });

        var refused = Run(Repoint, pick, new { to = p4 });
        Assert.Equal(CommandStatus.Invalid, refused.Status);
        Unavailable(refused.Errors, "product", p4);
        Assert.Equal(p1, PickProduct(pick));

        Assert.True(Run(Repoint, pick, new { to = p2 }).IsOk);
        Assert.Equal(p2, PickProduct(pick));
    }

    /// <summary>A handler that replaces a collection with an item for a discontinued product: 422 reference at the item.</summary>
    public void A_handler_replaced_collection()
    {
        var order = Create(Order, new { number = "O-1", lines = new[] { new { product = p1, quantity = 1 } } });

        var refused = Run(Relist, order, new { to = p4 });
        Assert.Equal(CommandStatus.Invalid, refused.Status);
        Unavailable(refused.Errors, "lines[0].product", p4);

        Assert.True(Run(Relist, order, new { to = p2 }).IsOk);
    }

    sealed class Checkout : CommandHandler
    {
        public override HandlerResult Handle(EntityRecord record, EntityRecord input, HandlerContext context)
        {
            var lines = record.Children("lines").Select(l => (IReadOnlyDictionary<string, object?>)new Dictionary<string, object?>
            {
                ["product"] = l.Ref("product")!.Id,
                ["quantity"] = l.Get<int>("quantity"),
            }).ToList();
            context.Data.Create("Order", new Dictionary<string, object?> { ["number"] = "O-" + record.Id, ["lines"] = lines });
            return HandlerResult.Ok;
        }
    }

    sealed class Point : CommandHandler
    {
        public override HandlerResult Handle(EntityRecord record, EntityRecord input, HandlerContext context) =>
            HandlerResult.Ok.Set("product", input.Ref("to")!.Id);
    }

    sealed class Relines : CommandHandler
    {
        public override HandlerResult Handle(EntityRecord record, EntityRecord input, HandlerContext context) =>
            HandlerResult.Ok.SetChildren("lines", [new Dictionary<string, object?> { ["product"] = input.Ref("to")!.Id, ["quantity"] = 1 }]);
    }
}
