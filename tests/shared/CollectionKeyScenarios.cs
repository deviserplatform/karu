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
/// add-collection-commands D2: two live items of one root never share a collection key, on every save path that proposes
/// the collection. One copy, linked into the SQLite and PostgreSQL test projects. The model: a <c>Cart</c> root whose
/// <c>lines</c> are keyed by <c>product</c> and whose <c>extras</c> (the same fields) declare no key, and the custom
/// command <c>Rework</c> whose handler <c>Shop.Rewrite</c> replaces the lines.
/// </summary>
internal sealed class CollectionKeyScenarios
{
    public sealed record Db(IDialectProvider Provider, Func<DbConnection> Open);

    static Label L(string owner, string name) => Label.ForField("shop", owner, name);
    static ReferenceTarget To(string entity) => new("Shop." + entity, Naming.Table("shop", entity));

    static readonly EntityDef Product = new("shop", "Product", [new("name", FieldType.String, "name", L("Product", "name"), required: true, max: 100)]);

    static readonly EntityDef Cart = new("shop", "Cart",
        [new("note", FieldType.String, "note", L("Cart", "note"), max: 100)], isAggregate: true,
        children:
        [
            new ChildCollectionDef("lines", "Shop.CartLine", new Label("shop.Cart.lines", "Lines"), Key: "product"),
            new ChildCollectionDef("extras", "Shop.CartExtra", new Label("shop.Cart.extras", "Extras")),
        ]);

    static EntityDef Line(string name, string collection) => new("shop", name,
        [
            new("product", FieldType.Ref, Naming.ReferenceColumn("product"), L(name, "product"), required: true, target: To("Product")),
            new("quantity", FieldType.Int, "quantity", L(name, "quantity"), required: true, min: 1),
        ],
        owner: new OwnerDef("Shop.Cart", collection),
        ownerField: FieldDef.ForOwner("shop", name, "Cart", To("Cart")));

    static readonly EntityDef CartLine = Line("CartLine", "lines");
    static readonly EntityDef CartExtra = Line("CartExtra", "extras");

    static readonly CommandDef Rework = new("Rework", "shop", "Shop.Cart", CommandKind.Custom, null, null, [], [], [], handler: "Shop.Rewrite");

    readonly Db db;
    readonly AppModel model;
    readonly Handler handler = new();
    readonly IExtensionInvoker invoker;
    readonly RecordService records;
    readonly long widget, gadget;

    public CollectionKeyScenarios(Db db)
    {
        this.db = db;
        var rewrite = new ContractDef("Rewrite", "shop", MetaKind.CommandHandler, "Shop.Cart", null, []);
        model = new AppModel("shop", "Shop", [new FeatureDef("shop", "Shop", [Product, Cart, CartLine, CartExtra], [])
            { Commands = [Rework], Contracts = [rewrite] }], [new DataSourceDef("default", "sqlite", null)]);
        invoker = new InProcessInvoker([new BoundContract(SchemaMap.Contract(rewrite, model), handler)]);
        using (var c = db.Open())
            foreach (var e in new[] { Product, Cart, CartLine, CartExtra })
                c.Execute(string.Join("\n", SchemaOperation.ForNewEntity(e).Select(db.Provider.Ddl.Render)));
        records = new RecordService(db.Provider, model, invoker);
        widget = Create(Product, new { name = "Widget" });
        gadget = Create(Product, new { name = "Gadget" });
    }

    static JsonElement Json(object value) => JsonSerializer.SerializeToElement(value);

    long Create(EntityDef entity, object body)
    {
        var r = records.Create(entity, Json(body));
        Assert.True(r.IsValid, string.Join("; ", r.Errors.Select(e => $"{e.Field}:{e.Code}:{e.Message}")));
        return Convert.ToInt64(r.Record!["id"]);
    }

    long NewCart() => Create(Cart, new { note = "n", lines = new object[] { new { product = widget, quantity = 1 } } });

    /// <summary>The live items of a cart's collection table as (id, product, quantity), in id order.</summary>
    List<(long Id, long Product, int Quantity)> Items(long cart, string table = "shop_cart_line")
    {
        using var c = db.Open();
        return c.Query($"SELECT id, product_id, quantity FROM {table} WHERE cart_id = {cart} AND deleted_at IS NULL ORDER BY id")
            .Select(r => ((long)Convert.ToInt64(r.id), (long)Convert.ToInt64(r.product_id), (int)Convert.ToInt32(r.quantity))).ToList();
    }

    long Count(string table)
    {
        using var c = db.Open();
        return c.ExecuteScalar<long>($"SELECT COUNT(*) FROM {table}");
    }

    /// <summary>A create that lists one product twice is 422 <c>duplicateKey</c> at the later item; nothing is written.</summary>
    public void A_create_with_a_duplicate_key_is_refused()
    {
        var r = records.Create(Cart, Json(new { lines = new object[] { new { product = widget, quantity = 1 }, new { product = widget, quantity = 2 } } }));

        var error = Assert.Single(r.Errors);
        Assert.Equal(("lines[1].product", "duplicateKey"), (error.Field, error.Code));
        Assert.Contains("Widget", error.Message);
        Assert.Contains("lines[0]", error.Message);
        Assert.Equal(0L, Count("shop_cart"));
        Assert.Equal(0L, Count("shop_cart_line"));
    }

    /// <summary>The spec scenario "Product listed twice in an update".</summary>
    public void An_update_with_a_duplicate_key_is_refused()
    {
        var cart = NewCart();
        var before = Items(cart);

        var r = records.Update(Cart, cart, Json(new { note = "changed",
            lines = new object[] { new { product = gadget, quantity = 1 }, new { product = gadget, quantity = 2 } } }));

        Assert.False(r.IsValid);
        Assert.False(r.NotAvailable);
        var error = Assert.Single(r.Errors);
        Assert.Equal(("lines[1].product", "duplicateKey"), (error.Field, error.Code));
        Assert.Equal(before, Items(cart));
        using var c = db.Open();
        Assert.Equal("n", c.ExecuteScalar<string>($"SELECT note FROM shop_cart WHERE id = {cart}"));
    }

    /// <summary>Uniqueness is among the proposed live items: an update that drops a line and adds a new one with the
    /// same product is accepted (the stored line is deleted, the new one gets a new id).</summary>
    public void A_key_may_move_to_a_new_item()
    {
        var cart = NewCart();
        var old = Items(cart)[0].Id;

        var r = records.Update(Cart, cart, Json(new { note = "n", lines = new object[] { new { product = widget, quantity = 4 } } }));

        Assert.True(r.IsValid, string.Join("; ", r.Errors.Select(e => $"{e.Field}:{e.Code}")));
        var line = Assert.Single(Items(cart));
        Assert.NotEqual(old, line.Id);
        Assert.Equal((widget, 4), (line.Product, line.Quantity));
    }

    /// <summary>The spec scenario "Handler duplicates a key": an extension failure, nothing written.</summary>
    public void A_handler_duplicate_is_an_extension_failure()
    {
        var cart = NewCart();
        var before = Items(cart);
        handler.Action = _ => HandlerResult.Ok.Set("note", "changed").SetChildren("lines",
            [new Dictionary<string, object?> { ["product"] = gadget, ["quantity"] = 1 }, new Dictionary<string, object?> { ["product"] = gadget, ["quantity"] = 2 }]);

        var failure = Assert.Throws<ExtensionFailedException>(() =>
            new CommandService(db.Provider, model, extensions: invoker).Run(Rework, cart, Json(new { }), Caller.Unrestricted));

        Assert.Contains("lines[1].product", failure.Message);
        Assert.Equal(before, Items(cart));
    }

    /// <summary>A collection without a key still accepts two items with the same values.</summary>
    public void A_collection_without_a_key_accepts_duplicates()
    {
        var cart = Create(Cart, new { extras = new object[] { new { product = widget, quantity = 1 }, new { product = widget, quantity = 2 } } });

        Assert.Equal([(widget, 1), (widget, 2)], Items(cart, "shop_cart_extra").Select(i => (i.Product, i.Quantity)));
    }

    sealed class Handler : CommandHandler
    {
        public Func<EntityRecord, HandlerResult> Action { get; set; } = _ => HandlerResult.Ok;
        public override HandlerResult Handle(EntityRecord record, EntityRecord input, HandlerContext context) => Action(record);
    }
}
