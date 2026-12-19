using System.Data.Common;
using System.Text.Json;
using Dapper;
using Karu.Data.Approvals;
using Karu.Data.Commands;
using Karu.Data.Dialect;
using Karu.Data.Platform;
using Karu.Data.Records;
using Karu.Extensions.Sdk;
using Karu.Metamodel;

namespace Karu.Tests;

/// <summary>
/// add-composite-keys 4.3 and the aggregate half of 4.4: a composite-keyed child of a single-key root, on one provider, with the
/// tables created by the test. One copy, linked into the SQLite and PostgreSQL test projects; both assert the same literal results.
/// Entities (mapped, built in code): <c>Order</c> (integer key, aggregate, soft delete, collection <c>lines</c>) and <c>Line</c>
/// (key <c>order</c> + <c>product</c>; <c>order</c> is its owner; soft delete), edited also by the collection commands
/// <c>AddLine</c>, <c>ChangeLine</c> and <c>RemoveLine</c> (keyed by <c>product</c>). With <c>audit</c> the trail is on.
/// </summary>
internal sealed class CompositeKeyAggregateScenarios : IApproverDirectory
{
    /// <param name="Provider">The provider the tables are created on.</param>
    /// <param name="Open">Opens a connection to the database that holds them.</param>
    /// <param name="Postgres">True for PostgreSQL. The column types come from <c>Dialect.MappedTypes</c>; the flag is not read.</param>
    public sealed record Db(IDialectProvider Provider, Func<DbConnection> Open, bool Postgres);

    // ---- model ---------------------------------------------------------------------------------------------------

    static readonly SoftDeleteDef Timestamp = new(SoftDeleteKind.Timestamp, "deleted_at");

    static EntityStorage Storage(KeyGeneration generation) =>
        new(StorageMode.Mapped, null, generation, null, Timestamp, DeleteMode.Soft, false, [], null);

    static FieldDef F(string entity, string name, FieldType type, string column, decimal? min = null, decimal? max = null) =>
        new(name, type, column, Label.ForField("sales", entity, name), required: true, min: min, max: max, mapped: true);

    static readonly ReferenceTarget OrderTarget = new("Sales.Order", "orders", null, "order_id", Mapped: true);

    static readonly EntityDef Order = new("sales", "Order", [F("Order", "customer", FieldType.String, "customer", max: 50)],
        isAggregate: true, children: [new ChildCollectionDef("lines", "Sales.Line", new Label("sales.Order.lines", "Lines"))],
        storage: Storage(KeyGeneration.Identity), table: "orders", id: FieldDef.ForMappedId("order_id"));

    static readonly FieldDef LineOrder = FieldDef.ForOwner("sales", "Line", "order", OrderTarget, "order_id");
    static readonly FieldDef LineProduct = F("Line", "product", FieldType.Int, "product_id");
    static readonly FieldDef LineQuantity = F("Line", "quantity", FieldType.Int, "quantity", min: 1);

    static readonly EntityDef Line = new("sales", "Line", [LineOrder, LineProduct, LineQuantity],
        owner: new OwnerDef("Sales.Order", "lines"), ownerField: LineOrder,
        storage: Storage(KeyGeneration.None), table: "order_lines", key: KeyDef.Composite([LineOrder, LineProduct]));

    static CommandDef LineCommand(string name, CollectionAction action)
    {
        var def = new CollectionActionDef("lines", action, "product", action == CollectionAction.Remove ? [] : ["quantity"], action == CollectionAction.Add ? ["quantity"] : []);
        IReadOnlyList<FieldDef> input = action == CollectionAction.Remove ? [LineProduct] : [LineProduct, LineQuantity];
        return new(name, "sales", "Sales.Order", CommandKind.Custom, null, null, input, [], [], collection: def);
    }

    static readonly CommandDef AddLine = LineCommand("AddLine", CollectionAction.Add);
    static readonly CommandDef RemoveLine = LineCommand("RemoveLine", CollectionAction.Remove);

    static readonly AppModel Model = new("sales", "Sales", [new FeatureDef("sales", "Sales", [Order, Line]) { Commands = [AddLine, RemoveLine] }],
        new DataSourceDef("default", "sqlite", null));

    // ---- fixture ---------------------------------------------------------------------------------------------------

    readonly Db db;
    readonly RecordService records;
    readonly CommandService commands;
    readonly Caller ann = new("ann", new HashSet<string>()) { Subject = "dev:ann" };

    public CompositeKeyAggregateScenarios(Db db, bool audit = false)
    {
        this.db = db;
        db.Provider.RegisterTypeHandlers();
        var t = Dialect.MappedTypes;
        var (id, @int, text, ts, ident) = (t.BigInt, t.Int, t.ShortText, t.Timestamp, t.Identity);
        Exec($"CREATE TABLE orders (order_id {ident} PRIMARY KEY, customer {text} NOT NULL, deleted_at {ts} NULL)");
        Exec($"CREATE TABLE order_lines (order_id {id} NOT NULL REFERENCES orders (order_id), product_id {@int} NOT NULL, " +
             $"quantity {@int} NOT NULL, deleted_at {ts} NULL, PRIMARY KEY (order_id, product_id))");
        if (audit)
        {
            new PlatformMigrationRunner(db.Provider.PlatformMigrations).Initialize((c, t) => new PlatformRegistrySynchronizer(db.Provider).Synchronize(Model, c, t));
            var users = new PlatformUserStore(db.Provider);
            users.Upsert("dev:ann", "ann", null);
            var runtime = new ApprovalRuntimeContext(users, this, "composite-aggregate-commit", name => "dev:" + name);
            records = new RecordService(db.Provider, Model, null, runtime);
            commands = new CommandService(db.Provider, Model, approvals: runtime);
        }
        else
        {
            records = new RecordService(db.Provider, Model);
            commands = new CommandService(db.Provider, Model);
        }
    }

    public ApproverIdentity? Find(string subject) => subject == "dev:ann" ? new(subject, subject, []) : null;
    public IReadOnlyList<ApproverIdentity> ForRole(string role) => [];
    public bool HasRole(string subject, string role) => false;

    // ---- helpers ---------------------------------------------------------------------------------------------------

    static JsonElement Json(object value) => JsonSerializer.SerializeToElement(value);

    static string Errs(IReadOnlyList<FieldError> errors) => string.Join(" | ", errors.Select(e => $"{e.Field}:{e.Code}:{e.Message}"));

    void Exec(string sql)
    {
        using var c = db.Open();
        c.Execute(sql);
    }

    RecordKey Created(object body)
    {
        var created = records.Create(Order, Json(body));
        Assert.True(created.IsValid, Errs(created.Errors));
        return RecordKey.Of(Convert.ToInt64(created.Record!["id"]));
    }

    /// <summary>An update of the root with a full replace of its own field, and the collection as given.</summary>
    UpdateResult Update(RecordKey order, object lines) =>
        records.Update(Order, order, Json(new Dictionary<string, object?> { ["customer"] = "Ann", ["lines"] = lines }));

    List<string> Live(long order) => Rows(order, deleted: false);

    List<string> Gone(long order) => Rows(order, deleted: true);

    /// <summary>The lines of an order as "order,product,quantity", live or soft deleted, in product order.</summary>
    List<string> Rows(long order, bool deleted)
    {
        using var c = db.Open();
        return c.Query<string>($"SELECT CAST(order_id AS text) || ',' || CAST(product_id AS text) || ',' || CAST(quantity AS text) FROM order_lines " +
            $"WHERE order_id = {order} AND deleted_at IS {(deleted ? "NOT " : "")}NULL ORDER BY product_id").ToList();
    }

    // ---- 4.3 ---------------------------------------------------------------------------------------------------------

    /// <summary>"Order line as a composite child": an order is created with several lines (the owner part comes from the order, the other
    /// from each item), and the lines read back without the owner.</summary>
    public void A_composite_child_is_created_with_the_root_and_read_back()
    {
        var order = Created(new { customer = "Ann", lines = new[] { new { product = 11, quantity = 1 }, new { product = 42, quantity = 2 } } });
        Assert.Equal(["1,11,1", "1,42,2"], Live(1));

        var read = records.Get(Order, order)!;
        var lines = Assert.IsType<ChildRecords>(read["lines"]);
        Assert.Equal(["11:1", "42:2"], lines.Items.Select(i => $"{i["product"]}:{i["quantity"]}"));
        Assert.All(lines.Items, i => Assert.False(i.ContainsKey("order")));
        var json = JsonSerializer.Serialize(RecordJson.ToJson(Order, read));
        Assert.DoesNotContain("\"order\"", json);

        // A second order has its own lines with the same products.
        Created(new { customer = "Bob", lines = new[] { new { product = 11, quantity = 7 } } });
        Assert.Equal(["2,11,7"], Live(2));
        Assert.Equal(["1,11,1", "1,42,2"], Live(1));
    }

    /// <summary>"Update one line among several", "Omitted line is soft-deleted by its full key": keep one line unchanged, change one, add
    /// one and omit one; the omitted line is soft-deleted and no other order's line is touched.</summary>
    public void An_update_keeps_changes_adds_and_soft_deletes_lines_by_their_full_key()
    {
        var order = Created(new { customer = "Ann", lines = new[] { new { product = 11, quantity = 1 }, new { product = 42, quantity = 2 }, new { product = 77, quantity = 3 } } });
        Created(new { customer = "Bob", lines = new[] { new { product = 11, quantity = 7 }, new { product = 42, quantity = 8 } } });

        // keep 11 as read, change 42, add 5, omit 77
        var updated = Update(order, new object[]
        {
            new { product = 11, quantity = 1 }, new { product = 42, quantity = 9 }, new { product = 5, quantity = 4 },
        });
        Assert.True(updated.IsValid, Errs(updated.Errors));
        Assert.Equal(["1,5,4", "1,11,1", "1,42,9"], Live(1));
        Assert.Equal(["1,77,3"], Gone(1));
        Assert.Equal(["2,11,7", "2,42,8"], Live(2));
        Assert.Empty(Gone(2));

        // an item in another order than the sent root is not possible: the owner is the root, and `order` is no field of an item
        var withOrder = Update(order, new object[] { new { order = 2, product = 11, quantity = 5 } });
        Assert.False(withOrder.IsValid);
        Assert.Equal(["2,11,7", "2,42,8"], Live(2));

        // an empty array removes every line of this order, and only of this order
        Assert.True(Update(order, Array.Empty<object>()).IsValid);
        Assert.Empty(Live(1));
        Assert.Equal(["2,11,7", "2,42,8"], Live(2));
        Assert.Equal(4, Gone(1).Count);
    }

    /// <summary>Changing a line's product is a different key: the old line is soft-deleted and the new one inserted.</summary>
    public void Changing_the_product_of_a_line_replaces_the_line()
    {
        var order = Created(new { customer = "Ann", lines = new[] { new { product = 11, quantity = 1 } } });
        Assert.True(Update(order, new[] { new { product = 12, quantity = 1 } }).IsValid);
        Assert.Equal(["1,12,1"], Live(1));
        Assert.Equal(["1,11,1"], Gone(1));
    }

    /// <summary>Item errors of a composite child: a missing key part is <c>required</c> at <c>lines[i].product</c>, a product listed twice is
    /// <c>duplicateChild</c>, an <c>id</c> is no field; nothing is written.</summary>
    public void Composite_child_items_with_errors_are_refused_with_their_paths()
    {
        var created = records.Create(Order, Json(new { customer = "Ann", lines = new object[] { new { product = 11, quantity = 1 }, new { quantity = 2 } } }));
        Assert.Equal("lines[1].product:required:Product is required.", Errs(created.Errors));

        var twice = records.Create(Order, Json(new { customer = "Ann", lines = new[] { new { product = 11, quantity = 1 }, new { product = 11, quantity = 2 } } }));
        Assert.Equal("lines[1].product:duplicateChild:Line 11 is listed twice.", Errs(twice.Errors));

        var order = Created(new { customer = "Ann", lines = new[] { new { product = 11, quantity = 1 } } });
        var duplicate = Update(order, new[] { new { product = 11, quantity = 1 }, new { product = 11, quantity = 2 } });
        Assert.Equal("lines[1].product:duplicateChild:Line 11 is listed twice.", Errs(duplicate.Errors));
        var quantity = Update(order, new[] { new { product = 11, quantity = 0 } });
        Assert.Equal("lines[0].quantity:min:Quantity must be at least 1.", Errs(quantity.Errors));
        Assert.Equal(["1,11,1"], Live(1));
        using var c = db.Open();
        Assert.Equal(1, c.ExecuteScalar<long>("SELECT COUNT(*) FROM orders"));
    }

    /// <summary>"delete with cascade": deleting the root soft-deletes each of its live lines by their full key, and no other order's line.</summary>
    public void Deleting_the_root_cascades_to_its_composite_children()
    {
        var order = Created(new { customer = "Ann", lines = new[] { new { product = 11, quantity = 1 }, new { product = 42, quantity = 2 } } });
        Created(new { customer = "Bob", lines = new[] { new { product = 11, quantity = 7 } } });
        Assert.True(Update(order, new[] { new { product = 11, quantity = 1 } }).IsValid); // 42 is gone before the delete

        Assert.True(records.Delete(Order, order).IsDeleted);
        Assert.Empty(Live(1));
        Assert.Equal(["1,11,1", "1,42,2"], Gone(1));
        Assert.Equal(["2,11,7"], Live(2));
        Assert.Empty(Gone(2));
        using var c = db.Open();
        Assert.Equal(1, c.ExecuteScalar<long>("SELECT COUNT(*) FROM orders WHERE deleted_at IS NULL"));
    }

    // ---- 4.4 ---------------------------------------------------------------------------------------------------------

    /// <summary>Regression of ADR-0033 on a composite child: a collection command keyed by the child's own <c>product</c> field finds,
    /// merges, adds and removes the lines (matched by their full key), unaffected by the child entity's composite key.</summary>
    public void Collection_commands_keyed_by_a_field_run_on_a_composite_child()
    {
        var order = Created(new { customer = "Ann", lines = new[] { new { product = 11, quantity = 1 } } });
        Created(new { customer = "Bob", lines = new[] { new { product = 11, quantity = 7 } } });

        var add = commands.Run(AddLine, order, Json(new { product = 42, quantity = 3 }), ann);
        Assert.True(add.IsOk, Errs(add.Errors));
        Assert.Equal(["1,11,1", "1,42,3"], Live(1));

        var merge = commands.Run(AddLine, order, Json(new { product = 11, quantity = 4 }), ann);
        Assert.True(merge.IsOk, Errs(merge.Errors));
        Assert.Equal(["1,11,5", "1,42,3"], Live(1));

        var remove = commands.Run(RemoveLine, order, Json(new { product = 11 }), ann);
        Assert.True(remove.IsOk, Errs(remove.Errors));
        Assert.Equal(["1,42,3"], Live(1));
        Assert.Equal(["1,11,5"], Gone(1));
        Assert.Equal(["2,11,7"], Live(2));

        var missing = commands.Run(RemoveLine, order, Json(new { product = 11 }), ann);
        Assert.Equal("product:notFound:Lines has no Line with Product 11.", Errs(missing.Errors));
    }

    List<string> Audit(long after = 0)
    {
        using var c = db.Open();
        return c.Query("SELECT CAST(e.record_key AS text) AS k, e.action, e.command_name, t.qualified_name FROM karu_audit_entry e " +
                $"JOIN karu_entity_type t ON t.id = e.entity_type_id WHERE e.id > {after} ORDER BY e.id")
            .Select(r => $"{r.qualified_name}#{r.k} {r.action} {r.command_name ?? "-"}").ToList();
    }

    long LastAudit()
    {
        using var c = db.Open();
        return c.ExecuteScalar<long?>("SELECT MAX(id) FROM karu_audit_entry") ?? 0;
    }

    /// <summary>"Audit entry for an order line": the child entries of a create, an update, a collection command and a delete hold the
    /// composite key text of the line, the root entry its integer key.</summary>
    public void Audit_entries_of_composite_children_hold_the_composite_key_text()
    {
        var after = LastAudit();
        var order = Created(new { customer = "Ann", lines = new[] { new { product = 11, quantity = 1 }, new { product = 42, quantity = 2 } } });
        Assert.Equal(["Sales.Order#1 Created -", "Sales.Line#1,11 Created -", "Sales.Line#1,42 Created -"], Audit(after));

        after = LastAudit();
        Assert.True(Update(order, new[] { new { product = 11, quantity = 5 }, new { product = 77, quantity = 1 } }).IsValid);
        Assert.Equal(["Sales.Order#1 Updated -", "Sales.Line#1,42 Deleted -", "Sales.Line#1,11 Updated -", "Sales.Line#1,77 Created -"], Audit(after));

        after = LastAudit();
        Assert.True(commands.Run(RemoveLine, order, Json(new { product = 77 }), ann).IsOk);
        Assert.Equal(["Sales.Order#1 Command Sales.RemoveLine", "Sales.Line#1,77 Deleted -"], Audit(after));

        after = LastAudit();
        Assert.True(records.Delete(Order, order).IsDeleted);
        Assert.Equal(["Sales.Order#1 Deleted -", "Sales.Line#1,11 Deleted -"], Audit(after));
    }
}
