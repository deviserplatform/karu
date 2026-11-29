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
/// add-handler-child-collections: command handlers read and replace an aggregate root's child collections, and handler
/// data reads and creates roots with their children. One copy, linked into the SQLite and PostgreSQL test projects.
/// The model: an <c>Order</c> root whose <c>lines</c> (product, quantity; rule: at most 10) are read-only while it is
/// Closed, and one handler contract <c>Rewrite</c> behind the custom command <c>Rework</c> and the explicit create and
/// update commands.
/// </summary>
internal sealed class HandlerChildScenarios
{
    public sealed record Db(IDialectProvider Provider, Func<DbConnection> Open);

    static FieldDef S(string entity, string name, bool required = true, bool unique = false) =>
        new(name, FieldType.String, Naming.Column(name), Label.ForField("orders", entity, name), required: required, unique: unique, max: 100);

    static readonly EntityDef Product = new("orders", "Product", [S("Product", "name")]);

    static readonly EntityDef Order = new("orders", "Order",
        [
            S("Order", "number", unique: true),
            S("Order", "note", required: false),
            new("status", FieldType.Enum, Naming.Column("status"), Label.ForField("orders", "Order", "status"), required: true,
                enumValues: ["Open", "Closed"], defaultValue: "Open"),
        ], isAggregate: true,
        children: [new ChildCollectionDef("lines", "Orders.OrderLine", new Label("orders.Order.lines", "Lines"), new CondCompare("status", CondOp.Eq, "Closed"))]);

    static readonly EntityDef OrderLine = new("orders", "OrderLine",
        [
            new("product", FieldType.Ref, Naming.ReferenceColumn("product"), Label.ForField("orders", "OrderLine", "product"), required: true,
                target: new ReferenceTarget("Orders.Product", Naming.Table("orders", "Product"))),
            new("quantity", FieldType.Int, Naming.Column("quantity"), Label.ForField("orders", "OrderLine", "quantity"), required: true, min: 1),
        ],
        owner: new OwnerDef("Orders.Order", "lines"),
        ownerField: FieldDef.ForOwner("orders", "OrderLine", "Order", new ReferenceTarget("Orders.Order", Naming.Table("orders", "Order"))))
    { Rules = ["Orders.SmallLine"] };

    static readonly CommandDef Rework = new("Rework", "orders", "Orders.Order", CommandKind.Custom, null, null, [], [], [], handler: "Orders.Rewrite");
    static readonly CommandDef AddOrder = new("AddOrder", "orders", "Orders.Order", CommandKind.Create, null, null, [], [], [], handler: "Orders.Rewrite");
    static readonly CommandDef SaveOrder = new("SaveOrder", "orders", "Orders.Order", CommandKind.Update, null, null, [], [], [], handler: "Orders.Rewrite");

    readonly Db db;
    readonly AppModel model;
    readonly Handler handler = new();
    readonly IExtensionInvoker invoker;
    readonly RecordService records;
    readonly long widget, gadget;

    public HandlerChildScenarios(Db db)
    {
        this.db = db;
        var rewrite = new ContractDef("Rewrite", "orders", MetaKind.CommandHandler, "Orders.Order", null, [],
            data: new(["Orders.Orders"], ["Orders.Order"], []));
        var smallLine = new ContractDef("SmallLine", "orders", MetaKind.Rule, "Orders.OrderLine", null, []);
        model = new AppModel("shop", "Shop", [new FeatureDef("orders", "Orders", [Product, Order, OrderLine],
            [new QueryDef("Orders", "orders", "Orders.Order", ["id"], null, [])])
        { Commands = [Rework, AddOrder, SaveOrder], Contracts = [rewrite, smallLine] }], [new DataSourceDef("default", "sqlite", null)]);
        invoker = new InProcessInvoker([new BoundContract(SchemaMap.Contract(rewrite, model), handler),
            new BoundContract(SchemaMap.Contract(smallLine, model), new SmallLine())]);
        using (var c = db.Open())
            foreach (var e in new[] { Product, Order, OrderLine })
                c.Execute(string.Join("\n", SchemaOperation.ForNewEntity(e).Select(db.Provider.Ddl.Render)));
        records = new RecordService(db.Provider, model, invoker);
        widget = Create(Product, new { name = "Widget" });
        gadget = Create(Product, new { name = "Gadget" });
    }

    static JsonElement Json(object value) => JsonSerializer.SerializeToElement(value);
    static Dictionary<string, object?> V(params (string Key, object? Value)[] values) => values.ToDictionary(v => v.Key, v => v.Value);

    long Create(EntityDef entity, object body)
    {
        var r = records.Create(entity, Json(body));
        Assert.True(r.IsValid, string.Join("; ", r.Errors.Select(e => $"{e.Field}:{e.Code}:{e.Message}")));
        return Convert.ToInt64(r.Record!["id"]);
    }

    long NewOrder(string number, string status = "Open") =>
        Create(Order, new { number, status, lines = new object[] { new { product = widget, quantity = 1 }, new { product = gadget, quantity = 2 } } });

    CommandResult Run(long id) => new CommandService(db.Provider, model, extensions: invoker).Run(Rework, id, Json(new { }), Caller.Unrestricted);

    /// <summary>The live lines of an order as (id, product, quantity), in id order.</summary>
    List<(long Id, long Product, int Quantity)> Lines(long order)
    {
        using var c = db.Open();
        return c.Query($"SELECT id, product_id, quantity FROM orders_order_line WHERE order_id = {order} AND deleted_at IS NULL ORDER BY id")
            .Select(r => ((long)Convert.ToInt64(r.id), (long)Convert.ToInt64(r.product_id), (int)Convert.ToInt32(r.quantity))).ToList();
    }

    string? Note(long order)
    {
        using var c = db.Open();
        return c.ExecuteScalar<string?>($"SELECT note FROM orders_order WHERE id = {order}");
    }

    /// <summary>A custom command's handler sees the stored lines (references with display text) and replaces them: the
    /// first is updated by id, the second left out (deleted) and a new one added, in the command's transaction.</summary>
    public void A_command_reads_and_replaces_the_stored_children()
    {
        var order = NewOrder("O-1");
        var before = Lines(order);
        handler.Actions["Orders.Rework"] = (record, _) =>
        {
            var lines = record.Children("lines");
            Assert.Equal(2, lines.Count);
            Assert.Equal("Widget", lines[0].Ref("product")!.Display);
            Assert.Equal(2, lines[1].Get<int>("quantity"));
            return HandlerResult.Ok.Set("note", "reworked").SetChildren("lines",
                [V(("id", lines[0].Id), ("product", lines[0].Ref("product")), ("quantity", 5)), V(("product", widget), ("quantity", 3))]);
        };

        var result = Run(order);

        Assert.True(result.IsOk, string.Join("; ", result.Errors.Select(e => e.Message)));
        var after = Lines(order);
        Assert.Equal(2, after.Count);
        Assert.Equal((before[0].Id, widget, 5), after[0]);
        Assert.Equal((widget, 3), (after[1].Product, after[1].Quantity));
        Assert.DoesNotContain(after, l => l.Id == before[1].Id);
        Assert.Equal("reworked", Note(order));
        Assert.Equal(2, ((ChildRecords)result.Record!["lines"]!).Items.Count);
    }

    /// <summary>A handler's collection change is not refused by the collection's readonlyWhen, which guards clients only.</summary>
    public void A_handler_change_bypasses_the_collection_readonlyWhen()
    {
        var order = NewOrder("O-1", status: "Closed");
        handler.Actions["Orders.Rework"] = (_, _) => HandlerResult.Ok.SetChildren("lines", [V(("product", gadget), ("quantity", 7))]);

        Assert.True(Run(order).IsOk);
        Assert.Equal((gadget, 7), (Lines(order)[0].Product, Lines(order)[0].Quantity));
        var refused = records.Update(Order, order, Json(new { number = "O-1", status = "Closed", lines = Array.Empty<object>() }));
        Assert.True(refused.NotAvailable);
    }

    /// <summary>The child rules run on the handler's items; a failure is a rule error at the item and rolls back the
    /// whole command, root field change included.</summary>
    public void A_child_rule_failure_rolls_back()
    {
        var order = NewOrder("O-1");
        var before = Lines(order);
        handler.Actions["Orders.Rework"] = (_, _) => HandlerResult.Ok.Set("note", "changed").SetChildren("lines", [V(("product", widget), ("quantity", 11))]);

        var result = Run(order);

        Assert.Equal(CommandStatus.Invalid, result.Status);
        var error = Assert.Single(result.Errors);
        Assert.Equal(("lines[0].quantity", "rule"), (error.Field, error.Code));
        Assert.Equal(before, Lines(order));
        Assert.Null(Note(order));
    }

    /// <summary>An item naming a child of another order is the handler's fault: an extension failure, nothing written.</summary>
    public void An_invalid_item_fails_the_handler()
    {
        var order = NewOrder("O-1");
        var other = NewOrder("O-2");
        var foreign = Lines(other)[0].Id;
        var before = Lines(order);
        handler.Actions["Orders.Rework"] = (_, _) => HandlerResult.Ok.SetChildren("lines", [V(("id", foreign), ("product", widget), ("quantity", 1))]);

        var failure = Assert.Throws<ExtensionFailedException>(() => Run(order));

        Assert.Contains("lines[0].id", failure.Message);
        Assert.Equal(before, Lines(order));
    }

    /// <summary>Handler data creates a root with its children in one call, and query rows carry their children.</summary>
    public void Handler_data_creates_and_reads_roots_with_children()
    {
        var order = NewOrder("O-1");
        long created = 0;
        handler.Actions["Orders.Rework"] = (_, context) =>
        {
            created = context.Data.Create("Order", V(("number", "O-2"),
                ("lines", new[] { V(("product", gadget), ("quantity", 4)), V(("product", new RecordRef(widget, "Widget")), ("quantity", 1)) })));
            var rows = context.Data.Query("Orders").Rows;
            Assert.Equal(2, rows.Single(r => r.Id == order).Children("lines").Count);
            var row = rows.Single(r => r.Id == created);
            Assert.Equal([4, 1], row.Children("lines").Select(l => l.Get<int>("quantity")));
            return HandlerResult.Ok;
        };

        Assert.True(Run(order).IsOk);
        Assert.Equal([(gadget, 4), (widget, 1)], Lines(created).Select(l => (l.Product, l.Quantity)));
    }

    /// <summary>A child rule failure inside a nested create rolls the root command back.</summary>
    public void A_nested_create_with_a_failing_child_rolls_back()
    {
        var order = NewOrder("O-1");
        handler.Actions["Orders.Rework"] = (_, context) =>
        {
            context.Data.Create("Order", V(("number", "O-2"), ("lines", new[] { V(("product", gadget), ("quantity", 40)) })));
            return HandlerResult.Ok.Set("note", "changed");
        };

        Assert.False(Run(order).IsOk);
        Assert.Null(Note(order));
        using var c = db.Open();
        Assert.Equal(1L, c.ExecuteScalar<long>("SELECT COUNT(*) FROM orders_order"));
    }

    /// <summary>The explicit create and update handlers see the submitted collection (on update merged with the stored
    /// collections the body leaves out) and may rewrite it.</summary>
    public void Create_and_update_handlers_see_and_rewrite_the_submitted_children()
    {
        handler.Actions["Orders.AddOrder"] = (record, _) =>
        {
            var lines = record.Children("lines");
            Assert.All(lines, l => Assert.Null(l.Id));
            // Merge duplicate products, as a cart would.
            return HandlerResult.Ok.SetChildren("lines", lines.GroupBy(l => l.Ref("product")!.Id)
                .Select(g => V(("product", g.Key), ("quantity", g.Sum(l => l.Get<int>("quantity"))))));
        };
        var order = Create(Order, new { number = "O-1", lines = new object[] { new { product = widget, quantity = 1 }, new { product = widget, quantity = 2 } } });
        Assert.Equal([(widget, 3)], Lines(order).Select(l => (l.Product, l.Quantity)));

        var seen = -1;
        handler.Actions["Orders.SaveOrder"] = (record, _) => { seen = record.Children("lines").Count; return HandlerResult.Ok; };
        Assert.True(records.Update(Order, order, Json(new { number = "O-1", status = "Open" })).IsValid);
        Assert.Equal(1, seen); // the stored line, as the body leaves the collection out

        var line = Lines(order)[0].Id;
        handler.Actions["Orders.SaveOrder"] = (record, _) =>
        {
            var lines = record.Children("lines");
            Assert.Equal([line, null], lines.Select(l => l.Id));
            return HandlerResult.Ok.SetChildren("lines", [V(("id", line), ("product", gadget), ("quantity", 9))]);
        };
        var updated = records.Update(Order, order, Json(new { number = "O-1", status = "Open",
            lines = new object[] { new { id = line, product = widget, quantity = 3 }, new { product = gadget, quantity = 1 } } }));
        Assert.True(updated.IsValid, string.Join("; ", updated.Errors.Select(e => e.Message)));
        Assert.Equal([(line, gadget, 9)], Lines(order));
    }

    sealed class Handler : CommandHandler
    {
        public Dictionary<string, Func<EntityRecord, HandlerContext, HandlerResult>> Actions { get; } = [];
        public override HandlerResult Handle(EntityRecord record, EntityRecord input, HandlerContext context) =>
            Actions.TryGetValue(input.Entity, out var action) ? action(record, context) : HandlerResult.Ok;
    }

    sealed class SmallLine : Rule
    {
        public override RuleResult Check(EntityRecord record) =>
            record.Get<int>("quantity") <= 10 ? RuleResult.Ok : RuleResult.Fail("quantity", "At most 10 per line.");
    }
}
