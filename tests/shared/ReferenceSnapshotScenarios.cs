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
/// add-reference-snapshot D3 and D4: the reference-snapshots "copied when the reference is set" and "read-only"
/// scenarios on a code-built model. One copy, linked into the SQLite and PostgreSQL test projects. An <c>OrderLine</c>
/// copies <c>sku</c>, <c>unitPrice</c> (the product's price) and <c>taxClass</c> (the product's category's) from its
/// product; an <c>Invoice</c> copies <c>customerName</c> from its optional customer. Commands on an Order:
/// <c>AddOrderItem</c> (handler <c>Shop.Price</c>, which records the lines it sees), <c>ChangeOrderItem</c>,
/// <c>Replace</c> (its handler creates a new Order whose lines send the old unit prices), <c>Fiddle</c> (its handler
/// changes a line's unit price) and <c>Resend</c> (its handler sends the lines back as they are). <c>Rebill</c> on an
/// Invoice sets the customer to its input.
/// </summary>
internal sealed class ReferenceSnapshotScenarios
{
    public sealed record Db(IDialectProvider Provider, Func<DbConnection> Open);

    static Label L(string owner, string name) => Label.ForField("shop", owner, name);
    static ReferenceTarget To(string entity) => new("Shop." + entity, Naming.Table("shop", entity));

    static readonly FieldDef CategoryTax = new("taxClass", FieldType.Enum, "tax_class", L("Category", "taxClass"), required: true,
        enumValues: ["Standard", "Reduced", "Zero"], defaultValue: "Standard");
    static readonly EntityDef Category = new("shop", "Category", [new("name", FieldType.String, "name", L("Category", "name"), required: true, max: 80), CategoryTax]);

    static readonly FieldDef ProductSku = new("sku", FieldType.String, "sku", L("Product", "sku"), required: true, unique: true, max: 40);
    static readonly FieldDef ProductPrice = new("price", FieldType.Decimal, "price", L("Product", "price"), required: true, min: 0, precision: 12, scale: 2);
    static readonly EntityDef Product = new("shop", "Product",
    [
        ProductSku,
        new("name", FieldType.String, "name", L("Product", "name"), required: true, max: 100),
        ProductPrice,
        new("category", FieldType.Ref, Naming.ReferenceColumn("category"), L("Product", "category"), required: true, target: To("Category")),
    ]);

    static readonly FieldDef CustomerName = new("name", FieldType.String, "name", L("Customer", "name"), required: true, max: 100);
    static readonly EntityDef Customer = new("shop", "Customer", [CustomerName]);

    static FieldDef Snapshot(string owner, string name, string path, FieldDef source, bool required) =>
        new FieldDef(name, source.Type, Naming.Column(name), L(owner, name), required: required, min: source.Min, max: source.Max,
            enumValues: source.EnumValues, enumLabels: source.EnumLabels, precision: source.Precision, scale: source.Scale, readOnly: true)
        { Snapshot = new SnapshotDef(path, path[..path.IndexOf('.')], source) };

    static readonly EntityDef Invoice = new("shop", "Invoice",
    [
        new("customer", FieldType.Ref, Naming.ReferenceColumn("customer"), L("Invoice", "customer"), target: To("Customer")),
        Snapshot("Invoice", "customerName", "customer.name", CustomerName, required: false),
        new("note", FieldType.String, "note", L("Invoice", "note"), max: 100),
    ]);

    static readonly FieldDef LineProduct = new("product", FieldType.Ref, Naming.ReferenceColumn("product"), L("OrderLine", "product"), required: true, target: To("Product"));
    static readonly FieldDef LineQuantity = new("quantity", FieldType.Int, "quantity", L("OrderLine", "quantity"), required: true, min: 1);

    static readonly EntityDef Order = new("shop", "Order", [new("number", FieldType.String, "number", L("Order", "number"), required: true, max: 20)],
        isAggregate: true, children: [new ChildCollectionDef("lines", "Shop.OrderLine", new Label("shop.Order.lines", "Lines"), Key: "product")]);
    static readonly EntityDef OrderLine = new("shop", "OrderLine",
    [
        LineProduct, LineQuantity,
        Snapshot("OrderLine", "sku", "product.sku", ProductSku, required: true),
        Snapshot("OrderLine", "unitPrice", "product.price", ProductPrice, required: true),
        Snapshot("OrderLine", "taxClass", "product.category.taxClass", CategoryTax, required: true),
    ], owner: new OwnerDef("Shop.Order", "lines"), ownerField: FieldDef.ForOwner("shop", "OrderLine", "Order", To("Order")));

    static readonly FieldDef ToInput = new("to", FieldType.Ref, Naming.ReferenceColumn("to"), new Label("shop.commands.to", "To"), target: To("Customer"));

    static readonly CommandDef AddOrderItem = new("AddOrderItem", "shop", "Shop.Order", CommandKind.Custom, null, null, [LineProduct, LineQuantity], [], [],
        handler: "Shop.Price", collection: new CollectionActionDef("lines", CollectionAction.Add, "product", ["quantity"], ["quantity"]));
    static readonly CommandDef ChangeOrderItem = new("ChangeOrderItem", "shop", "Shop.Order", CommandKind.Custom, null, null,
        [LineProduct, LineQuantity, new("newProduct", FieldType.Ref, Naming.ReferenceColumn("newProduct"), new Label("shop.commands.ChangeOrderItem.newProduct", "New product"), target: To("Product"))],
        [], [], collection: new CollectionActionDef("lines", CollectionAction.Change, "product", ["quantity"], []));
    static readonly CommandDef Replace = new("Replace", "shop", "Shop.Order", CommandKind.Custom, null, null, [], [], [], handler: "Shop.Replacement");
    static readonly CommandDef Fiddle = new("Fiddle", "shop", "Shop.Order", CommandKind.Custom, null, null, [], [], [], handler: "Shop.Fiddler");
    static readonly CommandDef Resend = new("Resend", "shop", "Shop.Order", CommandKind.Custom, null, null, [], [], [], handler: "Shop.Resender");
    static readonly CommandDef Rebill = new("Rebill", "shop", "Shop.Invoice", CommandKind.Custom, null, null, [ToInput], [], [], handler: "Shop.Biller");

    readonly Db db;
    readonly AppModel model;
    readonly CommandService commands;
    readonly RecordService records;
    readonly Price price = new();
    readonly Caller ann = new("ann", new HashSet<string>()) { Subject = "dev:ann" };
    readonly long books, p4, p5, ann7, bob8;

    public ReferenceSnapshotScenarios(Db db)
    {
        this.db = db;
        ContractDef Handler(string name, string input, HandlerDataDef? data = null) => new(name, "shop", MetaKind.CommandHandler, input, null, [], data: data);
        var contracts = new[]
        {
            Handler("Price", "Shop.Order"), Handler("Replacement", "Shop.Order", new([], ["Shop.Order"], [])),
            Handler("Fiddler", "Shop.Order"), Handler("Resender", "Shop.Order"), Handler("Biller", "Shop.Invoice"),
        };
        model = new AppModel("shop", "Shop", [new FeatureDef("shop", "Shop", [Category, Product, Customer, Invoice, Order, OrderLine], [])
        {
            Commands = [AddOrderItem, ChangeOrderItem, Replace, Fiddle, Resend, Rebill],
            Contracts = contracts,
        }], [new DataSourceDef("default", "sqlite", null)]);
        CommandHandler[] handlers = [price, new Replacement(), new Fiddler(), new Resender(), new Biller()];
        var invoker = new InProcessInvoker(contracts.Zip(handlers, (c, h) => new BoundContract(SchemaMap.Contract(c, model), h)).ToArray());
        db.Provider.RegisterTypeHandlers();
        using (var c = db.Open())
            foreach (var e in new[] { Category, Product, Customer, Invoice, Order, OrderLine })
                c.Execute(string.Join("\n", SchemaOperation.ForNewEntity(e).Select(db.Provider.Ddl.Render)));
        records = new RecordService(db.Provider, model, invoker);
        commands = new CommandService(db.Provider, model, extensions: invoker);
        books = Create(Category, new { name = "Books", taxClass = "Reduced" });
        var tools = Create(Category, new { name = "Tools" });
        p4 = Create(Product, new { sku = "P-4", name = "Atlas", price = "12.50", category = books });
        p5 = Create(Product, new { sku = "P-5", name = "Hammer", price = "20.00", category = tools });
        ann7 = Create(Customer, new { name = "Ann" });
        bob8 = Create(Customer, new { name = "Bob" });
    }

    static JsonElement Json(object value) => JsonSerializer.SerializeToElement(value);

    long Create(EntityDef entity, object body)
    {
        var r = records.Create(entity, Json(body), ann);
        Assert.True(r.IsValid, Errors(r.Errors));
        return Convert.ToInt64(r.Record!["id"]);
    }

    CommandResult Run(CommandDef command, long id, object? input = null) => commands.Run(command, id, Json(input ?? new { }), ann);

    static string Errors(IEnumerable<FieldError> errors) => string.Join("; ", errors.Select(e => $"{e.Field}:{e.Code}:{e.Message}"));

    void Sql(string sql)
    {
        using var c = db.Open();
        c.Execute(sql);
    }

    /// <summary>The live lines of an order as (id, product, quantity, sku, unit price, tax class), in id order.</summary>
    List<(long Id, long Product, int Quantity, string Sku, decimal UnitPrice, string TaxClass)> Lines(long order)
    {
        using var c = db.Open();
        return c.Query($"SELECT id, product_id, quantity, sku, unit_price, tax_class FROM shop_order_line WHERE order_id = {order} AND deleted_at IS NULL ORDER BY id")
            .Select(r => ((long)Convert.ToInt64(r.id), (long)Convert.ToInt64(r.product_id), (int)Convert.ToInt32(r.quantity), (string)r.sku,
                (decimal)Convert.ToDecimal(r.unit_price), (string)r.tax_class)).ToList();
    }

    string? InvoiceName(long invoice)
    {
        using var c = db.Open();
        return c.ExecuteScalar<string?>($"SELECT customer_name FROM shop_invoice WHERE id = {invoice}");
    }

    long OrderCount()
    {
        using var c = db.Open();
        return c.ExecuteScalar<long>("SELECT COUNT(*) FROM shop_order");
    }

    long NewOrder() => Create(Order, new { number = "O-1", lines = new[] { new { product = p4, quantity = 1 } } });

    /// <summary>"New order line": the collection command's new line copies sku, unit price and tax class, and the handler
    /// sees them, on the new line and on the stored one.</summary>
    public void New_order_line()
    {
        var order = Create(Order, new { number = "O-1", lines = new[] { new { product = p5, quantity = 1 } } });

        var r = Run(AddOrderItem, order, new { product = p4, quantity = 2 });

        Assert.True(r.IsOk, Errors(r.Errors));
        Assert.Equal([("P-5", 20.00m, "Standard", 1), ("P-4", 12.50m, "Reduced", 2)], Lines(order).Select(l => (l.Sku, l.UnitPrice, l.TaxClass, l.Quantity)));
        Assert.Equal(["P-5 20.00 Standard", "P-4 12.50 Reduced"], price.Seen);
    }

    /// <summary>"Later price change": a line keeps the unit price it was given when its quantity changes.</summary>
    public void Later_price_change()
    {
        var order = NewOrder();
        Sql($"UPDATE shop_product SET price = 15.00 WHERE id = {p4}");

        var r = Run(ChangeOrderItem, order, new { product = p4, quantity = 3 });

        Assert.True(r.IsOk, Errors(r.Errors));
        Assert.Equal([(p4, 3, "P-4", 12.50m)], Lines(order).Select(l => (l.Product, l.Quantity, l.Sku, l.UnitPrice)));
    }

    /// <summary>A change to a new key adds a new line, which copies the new product's values.</summary>
    public void A_move_to_another_product_copies_again()
    {
        var order = NewOrder();

        var r = Run(ChangeOrderItem, order, new { product = p4, quantity = 2, newProduct = p5 });

        Assert.True(r.IsOk, Errors(r.Errors));
        Assert.Equal([(p5, "P-5", 20.00m, "Standard")], Lines(order).Select(l => (l.Product, l.Sku, l.UnitPrice, l.TaxClass)));
    }

    /// <summary>"Reference changed": an update that sets another customer copies its name; one that keeps the customer
    /// keeps the stored name, and a create without a customer stores null.</summary>
    public void Reference_changed()
    {
        var invoice = Create(Invoice, new { customer = ann7 });
        Assert.Equal("Ann", InvoiceName(invoice));
        Sql($"UPDATE shop_customer SET name = 'Anna' WHERE id = {ann7}");

        var kept = records.Update(Invoice, invoice, Json(new { customer = ann7, note = "n" }), ann);
        Assert.True(kept.IsValid, Errors(kept.Errors));
        Assert.Equal("Ann", InvoiceName(invoice));

        var changed = records.Update(Invoice, invoice, Json(new { customer = bob8 }), ann);
        Assert.True(changed.IsValid, Errors(changed.Errors));
        Assert.Equal("Bob", InvoiceName(invoice));
        Assert.Equal("Bob", changed.Record!["customerName"]);

        var cleared = records.Update(Invoice, invoice, Json(new { customer = (long?)null }), ann);
        Assert.True(cleared.IsValid, Errors(cleared.Errors));
        Assert.Null(InvoiceName(invoice));
        Assert.Null(InvoiceName(Create(Invoice, new { note = "x" })));
    }

    /// <summary>A submitted collection: a stored line that keeps its product keeps its values, a new line and a re-linked
    /// one copy.</summary>
    public void A_submitted_collection_copies_new_and_relinked_lines()
    {
        var order = NewOrder();
        var line = Lines(order)[0].Id;
        Sql($"UPDATE shop_product SET price = 15.00 WHERE id = {p4}");

        var kept = records.Update(Order, order, Json(new { number = "O-1", lines = new object[] { new { id = line, product = p4, quantity = 4 }, new { product = p5, quantity = 1 } } }), ann);
        Assert.True(kept.IsValid, Errors(kept.Errors));
        Assert.Equal([(p4, 12.50m), (p5, 20.00m)], Lines(order).Select(l => (l.Product, l.UnitPrice)));

        var relinked = records.Update(Order, order, Json(new { number = "O-1", lines = new object[] { new { id = line, product = p5, quantity = 4 } } }), ann);
        Assert.True(relinked.IsValid, Errors(relinked.Errors));
        Assert.Equal([(line, p5, "P-5", 20.00m)], Lines(order).Select(l => (l.Id, l.Product, l.Sku, l.UnitPrice)));
    }

    /// <summary>"Client sends a snapshot": readOnly at the field or the item's field, and nothing is written.</summary>
    public void Client_sends_a_snapshot()
    {
        var invoice = Create(Invoice, new { customer = ann7 });
        var root = records.Update(Invoice, invoice, Json(new { customer = ann7, customerName = "Eve" }), ann);
        var error = Assert.Single(root.Errors);
        Assert.Equal(("customerName", "readOnly", "Customer name is copied from Customer and cannot be set."), (error.Field, error.Code, error.Message));
        Assert.Equal("Ann", InvoiceName(invoice));

        var order = NewOrder();
        var line = Lines(order)[0].Id;
        var item = records.Update(Order, order, Json(new { number = "O-1", lines = new object[] { new { id = line, product = p4, quantity = 1, unitPrice = "0.01" } } }), ann);
        error = Assert.Single(item.Errors);
        Assert.Equal(("lines[0].unitPrice", "readOnly"), (error.Field, error.Code));
        Assert.Equal(12.50m, Lines(order)[0].UnitPrice);
    }

    /// <summary>"Replacement keeps old prices": a handler's nested create sends the old unit price, which is kept; the
    /// values it leaves out are copied.</summary>
    public void Replacement_keeps_old_prices()
    {
        var order = NewOrder();
        Sql($"UPDATE shop_product SET price = 15.00, sku = 'P-4b' WHERE id = {p4}");

        var r = Run(Replace, order);

        Assert.True(r.IsOk, Errors(r.Errors));
        using var c = db.Open();
        var replacement = c.ExecuteScalar<long>("SELECT MAX(id) FROM shop_order");
        Assert.NotEqual(order, replacement);
        Assert.Equal([(p4, "P-4b", 12.50m, "Reduced")], Lines(replacement).Select(l => (l.Product, l.Sku, l.UnitPrice, l.TaxClass)));
    }

    /// <summary>"Handler changes a snapshot": a changed unit price on a line that keeps its product fails the request,
    /// naming the handler and the field; nothing is written.</summary>
    public void Handler_changes_a_snapshot()
    {
        var order = NewOrder();

        var failure = Assert.Throws<ExtensionFailedException>(() => Run(Fiddle, order));

        Assert.Contains("Shop.Fiddler", failure.Message);
        Assert.Contains("unitPrice", failure.Message);
        Assert.Equal(12.50m, Lines(order)[0].UnitPrice);
    }

    /// <summary>A handler that sends the lines back with their snapshot values unchanged is accepted.</summary>
    public void A_handler_may_send_the_stored_values_back()
    {
        var order = NewOrder();

        var r = Run(Resend, order);

        Assert.True(r.IsOk, Errors(r.Errors));
        Assert.Equal([("P-4", 12.50m, 5)], Lines(order).Select(l => (l.Sku, l.UnitPrice, l.Quantity)));
    }

    /// <summary>A handler's change of a root reference copies the snapshot again, before the write.</summary>
    public void A_handler_change_of_a_reference_copies_again()
    {
        var invoice = Create(Invoice, new { customer = ann7 });

        var r = Run(Rebill, invoice, new { to = bob8 });

        Assert.True(r.IsOk, Errors(r.Errors));
        Assert.Equal("Bob", InvoiceName(invoice));
    }

    /// <summary>The compiled read of a line's snapshots: one statement for the products 4 and 5, with the join to the
    /// category (golden SQL per provider).</summary>
    public string Snapshot_read_sql()
    {
        var compiled = db.Provider.QueryCompiler.Compile(Karu.Data.Query.QueryResolver.Snapshots(model, Product, [4, 5], ["sku", "price", "category.taxClass"]));
        return compiled.Data.Sql + "\n-- " + string.Join(", ", compiled.Data.Parameters.Select(p => $"{p.Key}={p.Value}"));
    }

    static Dictionary<string, object?> V(params (string Key, object? Value)[] values) => values.ToDictionary(v => v.Key, v => v.Value);

    sealed class Price : CommandHandler
    {
        public List<string> Seen { get; } = [];
        public override HandlerResult Handle(EntityRecord record, EntityRecord input, HandlerContext context)
        {
            foreach (var l in record.Children("lines"))
                Seen.Add($"{l.Get<string>("sku")} {l.Get<decimal>("unitPrice").ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)} {l.Get<string>("taxClass")}");
            return HandlerResult.Ok;
        }
    }

    sealed class Replacement : CommandHandler
    {
        public override HandlerResult Handle(EntityRecord record, EntityRecord input, HandlerContext context)
        {
            var lines = record.Children("lines").Select(l => (IReadOnlyDictionary<string, object?>)V(
                ("product", l.Ref("product")!.Id), ("quantity", l.Get<int>("quantity")), ("unitPrice", l.Get<decimal>("unitPrice")))).ToList();
            context.Data.Create("Order", V(("number", "R-" + record.Id), ("lines", lines)));
            return HandlerResult.Ok;
        }
    }

    sealed class Fiddler : CommandHandler
    {
        public override HandlerResult Handle(EntityRecord record, EntityRecord input, HandlerContext context) =>
            HandlerResult.Ok.SetChildren("lines", record.Children("lines").Select(l => V(("id", l.Id), ("product", l.Ref("product")!.Id),
                ("quantity", l.Get<int>("quantity")), ("unitPrice", 0.01m))));
    }

    sealed class Resender : CommandHandler
    {
        public override HandlerResult Handle(EntityRecord record, EntityRecord input, HandlerContext context) =>
            HandlerResult.Ok.SetChildren("lines", record.Children("lines").Select(l => V(("id", l.Id), ("product", l.Ref("product")!.Id),
                ("quantity", 5), ("sku", l.Get<string>("sku")), ("unitPrice", l.Get<decimal>("unitPrice")), ("taxClass", l.Get<string>("taxClass")))));
    }

    sealed class Biller : CommandHandler
    {
        public override HandlerResult Handle(EntityRecord record, EntityRecord input, HandlerContext context) =>
            HandlerResult.Ok.Set("customer", input.Ref("to")!.Id);
    }
}
