using System.Data.Common;
using System.Text.Json;
using Dapper;
using Karu.Data.Dialect;
using Karu.Data.Records;
using Karu.Data.Schema;
using Karu.Extensions;
using Karu.Extensions.Sdk;
using Karu.Metamodel;
using MetaKind = Karu.Metamodel.ContractKind;

namespace Karu.Data.Sqlite.Tests;

/// <summary>
/// add-children-and-value-objects group 6 on a code-built Order / OrderLine model (aggregates "Soft-delete cascade":
/// "Cascade rolls back", "Product referenced by a line"; "Read-only child collections": the entity-level
/// <c>readonlyWhen</c> still wins). The PostgreSQL project's AggregateCascadeTests runs the same scenarios (the model and
/// <c>AggregateCascadeScenarios</c> are copied there; keep the copies in step). "Brand in use" stays in DeleteTests.
/// </summary>
public class AggregateCascadeTests : IDisposable
{
    private readonly TestSupport.TempDb _db = new();

    public void Dispose() => _db.Dispose();

    private AggregateCascadeScenarios.Db D => new(_db.Provider, _db.Open);

    [Fact] public void Delete_cascades_with_one_deleted_at_and_leaves_removed_lines_alone() => AggregateCascadeScenarios.Delete_cascades(D);
    [Fact] public void Cascade_rolls_back() => AggregateCascadeScenarios.Cascade_rolls_back(D);
    [Fact] public void Product_referenced_by_a_line() => AggregateCascadeScenarios.Product_referenced_by_a_line(D);
    [Fact] public void A_collection_readonlyWhen_refuses_a_changed_array_only() => AggregateCascadeScenarios.Collection_readonly(D);
    [Fact] public void Entity_readonlyWhen_wins_over_the_collection() => AggregateCascadeScenarios.Entity_readonly_wins(D);
}

internal static class AggregateCascadeScenarios
{
    internal sealed record Db(IDialectProvider Provider, Func<DbConnection> Open);

    private static FieldDef S(string entity, string name, bool required = true, bool unique = false) =>
        new(name, FieldType.String, Naming.Column(name), Label.ForField("orders", entity, name), required: required, unique: unique, max: 100);

    private static readonly ConditionDef Closed = new CondCompare("status", CondOp.Eq, "Closed");

    public static readonly EntityDef Product = new("orders", "Product", [S("Product", "name")]);

    private static FieldDef Status() =>
        new("status", FieldType.Enum, Naming.Column("status"), Label.ForField("orders", "Order", "status"), required: true,
            enumValues: ["Open", "Closed"], defaultValue: "Open");

    /// <summary>The Order root; its <c>lines</c> collection is read-only while it is Closed, and so is the order itself
    /// when <paramref name="entityReadonly"/>.</summary>
    public static EntityDef Order(bool entityReadonly = false) =>
        new("orders", "Order", [S("Order", "number", unique: true), Status()], isAggregate: true,
            children: [new ChildCollectionDef("lines", "Orders.OrderLine", new Label("orders.Order.lines", "Lines"), Closed)])
        {
            ReadonlyWhen = entityReadonly ? Closed : null,
        };

    public static readonly EntityDef OrderLine = new("orders", "OrderLine",
        [
            new("product", FieldType.Ref, Naming.ReferenceColumn("product"), Label.ForField("orders", "OrderLine", "product"), required: true,
                target: new ReferenceTarget("Orders.Product", Naming.Table("orders", "Product"))),
            new("quantity", FieldType.Int, Naming.Column("quantity"), Label.ForField("orders", "OrderLine", "quantity"), required: true, min: 1),
        ],
        owner: new OwnerDef("Orders.Order", "lines"),
        ownerField: FieldDef.ForOwner("orders", "OrderLine", "Order", new ReferenceTarget("Orders.Order", Naming.Table("orders", "Order"))));

    public static readonly CommandDef DeleteOrder =
        new("DeleteOrder", "orders", "Orders.Order", CommandKind.Delete, null, null, [], [], [], emits: ["Orders.OrderDeleted"]);

    public sealed class Freeze : EventSubscriber
    {
        public override SubscriberResult Handle(EventRecord e) => SubscriberResult.Fail("Orders are frozen.");
    }

    public static AppModel Build(bool entityReadonly = false, bool withDeleteCommand = false)
    {
        var order = Order(entityReadonly);
        var feature = new FeatureDef("orders", "Orders", [Product, order, OrderLine], [])
        {
            Commands = withDeleteCommand ? [DeleteOrder] : [],
            Events = withDeleteCommand ? [new EventDef("OrderDeleted", "orders", [new EventFieldDef("number", FieldType.String)])] : [],
            Contracts = withDeleteCommand
                ? [new ContractDef("Freeze", "orders", MetaKind.EventHandler, "", null, [], "Orders.OrderDeleted")]
                : [],
            Subscribers = withDeleteCommand ? [new SubscriberDef("Orders.OrderDeleted", "Orders.Freeze", "orders")] : [],
        };
        return new AppModel("shop", "Shop", [feature], [new DataSourceDef("default", "sqlite", null)]);
    }

    private static IExtensionInvoker Invoker(AppModel model) =>
        new InProcessInvoker(model.Contracts.Select(c => new BoundContract(SchemaMap.Contract(c, model), new Freeze())));

    private static RecordService Service(Db db, AppModel model, bool invoker = false)
    {
        using (var c = db.Open())
            foreach (var e in new[] { Product, model.FindEntity("Orders.Order")!, OrderLine })
                c.Execute(string.Join("\n", SchemaOperation.ForNewEntity(e).Select(db.Provider.Ddl.Render)));
        return new RecordService(db.Provider, model, invoker ? Invoker(model) : null);
    }

    private static JsonElement Json(object value) => JsonSerializer.SerializeToElement(value);

    private static long Create(RecordService service, EntityDef entity, object body)
    {
        var r = service.Create(entity, Json(body));
        Assert.True(r.IsValid, string.Join("; ", r.Errors.Select(e => $"{e.Field}:{e.Code}")));
        return Convert.ToInt64(r.Record!["id"]);
    }

    private static long Count(Db db, string sql)
    {
        using var c = db.Open();
        return Convert.ToInt64(c.ExecuteScalar(sql));
    }

    private static string Stamp(Db db, string table, long id)
    {
        using var c = db.Open();
        return c.ExecuteScalar<string?>($"SELECT CAST(deleted_at AS TEXT) FROM {table} WHERE id = {id}")!;
    }

    private static object[] Lines(long product, params int[] quantities) =>
        [.. quantities.Select(q => new { product, quantity = q })];

    /// <summary>The cascade soft-deletes the live lines with the order's own deleted_at, a line removed earlier keeps its
    /// timestamp, another order's lines stay live, and the owner references do not make the order "referenced".</summary>
    public static void Delete_cascades(Db db)
    {
        var model = Build();
        var service = Service(db, model);
        var order = model.FindEntity("Orders.Order")!;
        var product = Create(service, Product, new { name = "Widget" });
        var id = Create(service, order, new { number = "O-1", lines = Lines(product, 1, 2, 3) });
        var other = Create(service, order, new { number = "O-2", lines = Lines(product, 5) });
        var lines = ((ChildRecords)service.Get(order, id)!["lines"]!).Items.Select(l => Convert.ToInt64(l["id"])).ToList();

        // The third line leaves through an update and gets its own deleted_at.
        var kept = lines.Take(2).Select((l, i) => new { id = l, product, quantity = i + 1 }).ToArray();
        Assert.True(service.Update(order, id, Json(new { number = "O-1", status = "Open", lines = kept })).IsValid);
        var removedStamp = Stamp(db, "orders_order_line", lines[2]);
        Assert.NotNull(removedStamp);
        Thread.Sleep(20);

        Assert.Equal(DeleteStatus.Deleted, service.Delete(order, id).Status);

        var root = Stamp(db, "orders_order", id);
        Assert.NotNull(root);
        Assert.Equal(2, Count(db, $"SELECT count(*) FROM orders_order_line WHERE order_id = {id} AND deleted_at = (SELECT deleted_at FROM orders_order WHERE id = {id})"));
        Assert.Equal(removedStamp, Stamp(db, "orders_order_line", lines[2]));
        Assert.NotEqual(root, removedStamp);
        Assert.Equal(1, Count(db, $"SELECT count(*) FROM orders_order_line WHERE order_id = {other} AND deleted_at IS NULL"));
        Assert.Null(service.Get(order, id));
        Assert.NotNull(service.Get(order, other));
        // The product's only live line is now other's, so it is still referenced, by one line.
        var referenced = service.Delete(Product, product);
        Assert.Equal(DeleteStatus.Referenced, referenced.Status);
        Assert.Equal("Product Widget is used by 1 Order lines.", Assert.Single(referenced.Errors).Message);
    }

    /// <summary>"Cascade rolls back": the delete command's subscriber fails after the cascade, so the order and its lines
    /// stay live with no deleted_at at all.</summary>
    public static void Cascade_rolls_back(Db db)
    {
        var model = Build(withDeleteCommand: true);
        var service = Service(db, model, invoker: true);
        var order = model.FindEntity("Orders.Order")!;
        var product = Create(service, Product, new { name = "Widget" });
        var id = Create(service, order, new { number = "O-1", lines = Lines(product, 1, 2) });

        var result = service.Delete(order, id);

        Assert.Equal(DeleteStatus.Invalid, result.Status);
        Assert.Equal(new FieldError(null, "subscriber", "Orders are frozen."), Assert.Single(result.Errors));
        Assert.Equal(0, Count(db, "SELECT count(*) FROM orders_order WHERE deleted_at IS NOT NULL"));
        Assert.Equal(0, Count(db, "SELECT count(*) FROM orders_order_line WHERE deleted_at IS NOT NULL"));
        Assert.Equal(2, ((ChildRecords)service.Get(order, id)!["lines"]!).Items.Count);
    }

    /// <summary>"Product referenced by a line": a live line of a live order refuses the product's delete, naming Order
    /// lines and 1; once the order (and with it the line) is deleted the product can go.</summary>
    public static void Product_referenced_by_a_line(Db db)
    {
        var model = Build();
        var service = Service(db, model);
        var order = model.FindEntity("Orders.Order")!;
        var product = Create(service, Product, new { name = "Widget" });
        var id = Create(service, order, new { number = "O-1", lines = Lines(product, 1) });

        var refused = service.Delete(Product, product);

        Assert.Equal(DeleteStatus.Referenced, refused.Status);
        Assert.Equal(new FieldError(null, "referenced", "Product Widget is used by 1 Order lines."), Assert.Single(refused.Errors));
        Assert.NotNull(service.Get(Product, product));

        Assert.Equal(DeleteStatus.Deleted, service.Delete(order, id).Status);
        Assert.Equal(DeleteStatus.Deleted, service.Delete(Product, product).Status);
    }

    /// <summary>A Closed order: a changed array is notAvailable at `lines`; the same array (ids and values) saves.</summary>
    public static void Collection_readonly(Db db)
    {
        var model = Build();
        var service = Service(db, model);
        var order = model.FindEntity("Orders.Order")!;
        var product = Create(service, Product, new { name = "Widget" });
        var id = Create(service, order, new { number = "O-1", lines = Lines(product, 1, 2) });
        var lines = ((ChildRecords)service.Get(order, id)!["lines"]!).Items.Select(l => Convert.ToInt64(l["id"])).ToList();
        using (var c = db.Open()) c.Execute($"UPDATE orders_order SET status = 'Closed' WHERE id = {id}");
        var same = new[] { new { id = lines[0], product, quantity = 1 }, new { id = lines[1], product, quantity = 2 } };

        var changed = service.Update(order, id, Json(new { number = "O-1", status = "Closed", lines = new[] { same[0], new { id = lines[1], product, quantity = 9 } } }));
        Assert.True(changed.NotAvailable);
        Assert.Equal(new FieldError("lines", "notAvailable", "Lines of Order O-1 cannot be changed now."), Assert.Single(changed.Errors));
        Assert.True(service.Update(order, id, Json(new { number = "O-1", status = "Closed", lines = same.Take(1) })).NotAvailable);
        Assert.True(service.Update(order, id, Json(new { number = "O-1", status = "Closed", lines = Lines(product, 1) })).NotAvailable);
        Assert.Equal(2, Count(db, $"SELECT count(*) FROM orders_order_line WHERE order_id = {id} AND deleted_at IS NULL AND quantity IN (1, 2)"));

        Assert.True(service.Update(order, id, Json(new { number = "O-1b", status = "Closed", lines = same })).IsValid);
        Assert.True(service.Update(order, id, Json(new { number = "O-1c", status = "Closed" })).IsValid);
        Assert.Equal(0, Count(db, "SELECT count(*) FROM orders_order_line WHERE deleted_at IS NOT NULL"));
    }

    /// <summary>With `readonlyWhen` on the entity as well, the update is refused as a whole with the entity message, not the
    /// collection's, whatever the array holds.</summary>
    public static void Entity_readonly_wins(Db db)
    {
        var model = Build(entityReadonly: true);
        var service = Service(db, model);
        var order = model.FindEntity("Orders.Order")!;
        var product = Create(service, Product, new { name = "Widget" });
        var id = Create(service, order, new { number = "O-1", lines = Lines(product, 1) });
        using (var c = db.Open()) c.Execute($"UPDATE orders_order SET status = 'Closed' WHERE id = {id}");

        var changed = service.Update(order, id, Json(new { number = "O-1", lines = Lines(product, 1, 2) }));
        Assert.True(changed.NotAvailable);
        Assert.Equal(new FieldError(null, "notAvailable", $"Update is not available for Order {id}."), Assert.Single(changed.Errors));
        var plain = service.Update(order, id, Json(new { number = "O-2" }));
        Assert.True(plain.NotAvailable);
        Assert.Equal(1, Count(db, "SELECT count(*) FROM orders_order_line WHERE deleted_at IS NULL"));
    }
}
