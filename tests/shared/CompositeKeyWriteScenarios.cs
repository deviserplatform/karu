using System.Data.Common;
using System.Text.Json;
using Dapper;
using Karu.Data.Approvals;
using Karu.Data.Dialect;
using Karu.Data.Platform;
using Karu.Data.Records;
using Karu.Extensions.Sdk;
using Karu.Metamodel;

namespace Karu.Tests;

/// <summary>
/// add-composite-keys 4.1, 4.2 and the audit half of 4.4: writes of a composite-keyed entity on one provider, with the tables
/// created by the test. One copy, linked into the SQLite and PostgreSQL test projects; both assert the same literal results.
/// Entities (mapped, built in code): <c>Order</c> (integer key), <c>OrderLine</c> (key <c>order</c> reference + <c>product</c>
/// integer, plus <c>quantity</c>; hard delete) and <c>SoftLine</c> (the same shape, soft delete on a <c>deleted_at</c> column).
/// With <c>audit</c> the platform tables are created and the trail is on.
/// </summary>
internal sealed class CompositeKeyWriteScenarios : IApproverDirectory
{
    /// <param name="Provider">The provider the tables are created on.</param>
    /// <param name="Open">Opens a connection to the database that holds them.</param>
    /// <param name="Postgres">True for PostgreSQL (its column types).</param>
    public sealed record Db(IDialectProvider Provider, Func<DbConnection> Open, bool Postgres);

    // ---- model ---------------------------------------------------------------------------------------------------

    static EntityStorage Storage(SoftDeleteDef soft, DeleteMode delete) =>
        new(StorageMode.Mapped, null, KeyGeneration.None, null, soft, delete, false, [], null);

    static readonly EntityStorage OrderStorage = new(StorageMode.Mapped, null, KeyGeneration.Identity, null, SoftDeleteDef.None, DeleteMode.Hard, false, [], null);
    static readonly SoftDeleteDef Timestamp = new(SoftDeleteKind.Timestamp, "deleted_at");

    static FieldDef F(string entity, string name, FieldType type, string column, bool required = true, ReferenceTarget? target = null, decimal? max = null) =>
        new(name, type, column, Label.ForField("sales", entity, name), required: required, target: target, max: max, mapped: true);

    static readonly ReferenceTarget OrderTarget = new("Sales.Order", "orders", null, "order_id", Mapped: true);
    static readonly ReferenceTarget BayTarget = new("Sales.Bay", "bays", null, "bay_id", Mapped: true, KeyType: KeyType.Uuid);

    static readonly EntityDef Order = new("sales", "Order", [F("Order", "customer", FieldType.String, "customer", max: 50)],
        storage: OrderStorage, table: "orders", id: FieldDef.ForMappedId("order_id"));

    static EntityDef Line(string name, string table, EntityStorage storage)
    {
        var order = F(name, "order", FieldType.Ref, "order_id", target: OrderTarget);
        var product = F(name, "product", FieldType.Int, "product_id");
        return new("sales", name, [order, product, F(name, "quantity", FieldType.Int, "quantity")],
            storage: storage, table: table, key: KeyDef.Composite([order, product]));
    }

    static readonly EntityDef OrderLine = Line("OrderLine", "order_lines", Storage(SoftDeleteDef.None, DeleteMode.Hard));
    static readonly EntityDef SoftLine = Line("SoftLine", "soft_lines", Storage(Timestamp, DeleteMode.Soft));

    // A key of a reference to a uuid-keyed entity and a string: the golden SQL of every part type.
    static readonly EntityDef Slot = new Func<EntityDef>(() =>
    {
        var bay = F("Slot", "bay", FieldType.Ref, "bay_id", target: BayTarget);
        var code = F("Slot", "code", FieldType.String, "code", max: 10);
        return new("sales", "Slot", [bay, code, F("Slot", "size", FieldType.Int, "size")],
            storage: Storage(Timestamp, DeleteMode.Soft), table: "slots", key: KeyDef.Composite([bay, code]));
    })();

    static readonly AppModel Model = new("sales", "Sales", [new FeatureDef("sales", "Sales", [Order, OrderLine, SoftLine])],
        new DataSourceDef("default", "sqlite", null));

    // ---- golden SQL ------------------------------------------------------------------------------------------------

    /// <summary>The golden cases of 4.1: the SQL the write builder makes for a composite key.</summary>
    public static readonly IReadOnlyList<string> GoldenNames =
    [
        "composite_key_write_insert", "composite_key_write_update", "composite_key_write_update_guard", "composite_key_write_soft_delete",
        "composite_key_write_hard_delete", "composite_key_write_key_exists", "composite_key_write_update_uuid_part",
        "composite_key_write_soft_delete_uuid_part", "composite_key_write_hard_delete_uuid_part",
    ];

    static RecordKey K(long order, long product) => RecordKey.Of(order, product);

    /// <summary>The golden text of <paramref name="name"/> for a dialect's write builder and converter: the statement, then each
    /// parameter with its .NET type.</summary>
    public static string GoldenSql(string name, IWriteBuilder writes, IValueConverter values)
    {
        var deleted = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        var bay = RecordKey.Of(Guid.Parse("0b7e5c2a-1d3f-4a6b-8c9d-0e1f2a3b4c5d"), "A-1");
        var sql = name switch
        {
            "composite_key_write_insert" => writes.Insert(OrderLine, new Dictionary<string, object?> { ["order"] = 10248L, ["product"] = 11L, ["quantity"] = 5L }),
            "composite_key_write_update" => writes.Update(SoftLine, K(10248, 11), new Dictionary<string, object?> { ["quantity"] = 6L }),
            "composite_key_write_update_guard" => writes.Update(SoftLine, K(10248, 11), new Dictionary<string, object?> { ["quantity"] = 6L }, new UpdateGuard("quantity", [5L])),
            "composite_key_write_soft_delete" => writes.SoftDelete(SoftLine, K(10248, 11), values.ToDb(new FieldDef("deletedAt", FieldType.DateTime, "deleted_at", new Label("deletedAt", "Deleted at")), deleted)!),
            "composite_key_write_hard_delete" => writes.HardDelete(OrderLine, K(10248, 11)),
            "composite_key_write_key_exists" => writes.KeyExists(OrderLine, K(10248, 11)),
            "composite_key_write_update_uuid_part" => writes.Update(Slot, bay, new Dictionary<string, object?> { ["size"] = 3L }),
            "composite_key_write_soft_delete_uuid_part" => writes.SoftDelete(Slot, bay, values.ToDb(new FieldDef("deletedAt", FieldType.DateTime, "deleted_at", new Label("deletedAt", "Deleted at")), deleted)!),
            "composite_key_write_hard_delete_uuid_part" => writes.HardDelete(Slot, bay),
            _ => throw new ArgumentException(name),
        };
        return $"-- {name}\n{sql.Sql}\n\n-- parameters\n" + string.Concat(sql.Parameters.Select(p => $"@{p.Key} = {Render(p.Value)}\n"));
    }

    static string Render(object? value) => value switch
    {
        null => "NULL",
        DateTime d => $"{d:yyyy-MM-dd HH:mm:ss} ({d.Kind})",
        _ => $"{Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture)} ({value.GetType().Name})",
    };

    // ---- fixture ---------------------------------------------------------------------------------------------------

    readonly Db db;
    readonly RecordService records;
    readonly Caller ann = new("ann", new HashSet<string>()) { Subject = "dev:ann" };

    public CompositeKeyWriteScenarios(Db db, bool audit = false)
    {
        this.db = db;
        db.Provider.RegisterTypeHandlers();
        var (id, @int, text, ts) = db.Postgres ? ("bigint", "integer", "varchar(50)", "timestamp") : ("INTEGER", "INTEGER", "TEXT", "TEXT");
        var ident = db.Postgres ? "bigint GENERATED BY DEFAULT AS IDENTITY" : "INTEGER";
        Exec($"CREATE TABLE orders (order_id {ident} PRIMARY KEY, customer {text} NOT NULL)");
        Exec($"CREATE TABLE order_lines (order_id {id} NOT NULL REFERENCES orders (order_id), product_id {@int} NOT NULL, " +
             $"quantity {@int} NOT NULL, PRIMARY KEY (order_id, product_id))");
        Exec($"CREATE TABLE soft_lines (order_id {id} NOT NULL REFERENCES orders (order_id), product_id {@int} NOT NULL, " +
             $"quantity {@int} NOT NULL, deleted_at {ts} NULL, PRIMARY KEY (order_id, product_id))");
        Exec("INSERT INTO orders (order_id, customer) VALUES (10248, 'Ann'), (10249, 'Bob')");
        if (audit)
        {
            new PlatformMigrationRunner(db.Provider.PlatformMigrations).Initialize((c, t) => new PlatformRegistrySynchronizer(db.Provider).Synchronize(Model, c, t));
            var users = new PlatformUserStore(db.Provider);
            users.Upsert("dev:ann", "ann", null);
            var runtime = new ApprovalRuntimeContext(users, this, "composite-commit", name => "dev:" + name);
            records = new RecordService(db.Provider, Model, null, runtime);
        }
        else records = new RecordService(db.Provider, Model);
    }

    public ApproverIdentity? Find(string subject) => subject == "dev:ann" ? new(subject, subject, []) : null;
    public IReadOnlyList<ApproverIdentity> ForRole(string role) => [];
    public bool HasRole(string subject, string role) => false;

    void Exec(string sql)
    {
        using var c = db.Open();
        c.Execute(sql);
    }

    static JsonElement Body(params (string Name, object? Value)[] properties) =>
        JsonSerializer.SerializeToElement(properties.ToDictionary(p => p.Name, p => p.Value));

    static string Errs(IReadOnlyList<FieldError> errors) => string.Join(" | ", errors.Select(e => $"{e.Field}:{e.Code}:{e.Message}"));

    /// <summary>The rows of a line table as "order,product,quantity[,deleted]" in key order.</summary>
    List<string> Rows(EntityDef entity)
    {
        using var c = db.Open();
        return c.Query<string>($"SELECT CAST(order_id AS text) || ',' || CAST(product_id AS text) || ',' || CAST(quantity AS text){(entity == SoftLine ? " || CASE WHEN deleted_at IS NULL THEN '' ELSE ',deleted' END" : "")} " +
            $"FROM {entity.Table} ORDER BY order_id, product_id").ToList();
    }

    // ---- 4.1 insert, update, soft delete, hard delete -----------------------------------------------------------------

    /// <summary>"Insert names every key column", "Update matches both columns": a soft-deleting composite entity is created, read,
    /// updated and soft-deleted by its full key; neighbouring rows sharing one key column are untouched.</summary>
    public void A_soft_deleting_composite_entity_is_created_updated_and_deleted_by_its_full_key()
    {
        foreach (var (order, product, quantity) in new[] { (10248L, 11L, 5L), (10248L, 42L, 6L), (10249L, 11L, 7L) })
        {
            var created = records.Create(SoftLine, Body(("order", order), ("product", product), ("quantity", quantity)));
            Assert.True(created.IsValid, Errs(created.Errors));
        }
        Assert.Equal(["10248,11,5", "10248,42,6", "10249,11,7"], Rows(SoftLine));
        Assert.Equal(5L, Convert.ToInt64(records.Get(SoftLine, K(10248, 11))!["quantity"]));
        Assert.Null(records.Get(SoftLine, K(11, 10248)));

        var updated = records.Update(SoftLine, K(10248, 11), Body(("quantity", 9L)));
        Assert.True(updated.IsValid, Errs(updated.Errors));
        Assert.Equal(["10248,11,9", "10248,42,6", "10249,11,7"], Rows(SoftLine));
        Assert.Equal(9L, Convert.ToInt64(records.Get(SoftLine, K(10248, 11))!["quantity"]));

        Assert.True(records.Delete(SoftLine, K(10248, 11)).IsDeleted);
        Assert.Equal(["10248,11,9,deleted", "10248,42,6", "10249,11,7"], Rows(SoftLine));
        Assert.Null(records.Get(SoftLine, K(10248, 11)));
        Assert.Equal(DeleteStatus.Missing, records.Delete(SoftLine, K(10248, 11)).Status);
        Assert.True(records.Update(SoftLine, K(10248, 11), Body(("quantity", 1L))).NotFound);
        Assert.Equal(["10248,11,9,deleted", "10248,42,6", "10249,11,7"], Rows(SoftLine));
    }

    /// <summary>A hard-deleting composite entity: the DELETE matches both columns, so the rows that share one column stay.</summary>
    public void A_hard_deleting_composite_entity_is_created_updated_and_deleted_by_its_full_key()
    {
        foreach (var (order, product) in new[] { (10248L, 11L), (10248L, 42L), (10249L, 11L) })
            Assert.True(records.Create(OrderLine, Body(("order", order), ("product", product), ("quantity", 1L))).IsValid);

        Assert.True(records.Update(OrderLine, K(10249, 11), Body(("quantity", 4L))).IsValid);
        Assert.Equal(["10248,11,1", "10248,42,1", "10249,11,4"], Rows(OrderLine));

        Assert.True(records.Delete(OrderLine, K(10248, 11)).IsDeleted);
        Assert.Equal(["10248,42,1", "10249,11,4"], Rows(OrderLine));
        Assert.Null(records.Get(OrderLine, K(10248, 11)));
        Assert.Equal(DeleteStatus.Missing, records.Delete(OrderLine, K(10248, 11)).Status);
    }

    /// <summary>A key that is already taken (live or soft deleted) is the <c>unique</c> error at the last key part, and nothing is written.</summary>
    public void A_duplicate_composite_key_is_refused_also_against_a_soft_deleted_row()
    {
        Assert.True(records.Create(SoftLine, Body(("order", 10248L), ("product", 11L), ("quantity", 5L))).IsValid);
        var duplicate = records.Create(SoftLine, Body(("order", 10248L), ("product", 11L), ("quantity", 6L)));
        Assert.Equal("product:unique:Soft line 10248,11 already exists.", Errs(duplicate.Errors));
        Assert.True(records.Delete(SoftLine, K(10248, 11)).IsDeleted);
        Assert.Equal("product:unique:Soft line 10248,11 already exists.", Errs(records.Create(SoftLine, Body(("order", 10248L), ("product", 11L), ("quantity", 6L))).Errors));
        // The same product under another order, and another product under the same order, are different keys.
        Assert.True(records.Create(SoftLine, Body(("order", 10249L), ("product", 11L), ("quantity", 6L))).IsValid);
        Assert.True(records.Create(SoftLine, Body(("order", 10248L), ("product", 12L), ("quantity", 6L))).IsValid);
        Assert.Equal(["10248,11,5,deleted", "10248,12,6", "10249,11,6"], Rows(SoftLine));
    }

    // ---- 4.2 read-only key parts ---------------------------------------------------------------------------------------

    /// <summary>"Create requires every key part": a create without one part is 422 <c>required</c> at that part; nothing is written.</summary>
    public void A_create_without_a_key_part_is_required()
    {
        var noProduct = records.Create(SoftLine, Body(("order", 10248L), ("quantity", 5L)));
        Assert.Equal("product:required:Product is required.", Errs(noProduct.Errors));
        var noOrder = records.Create(SoftLine, Body(("product", 11L), ("quantity", 5L)));
        Assert.Equal("order:required:Order is required.", Errs(noOrder.Errors));
        var neither = records.Create(SoftLine, Body(("quantity", 5L)));
        Assert.Equal("order:required:Order is required. | product:required:Product is required.", Errs(neither.Errors));
        Assert.Empty(Rows(SoftLine));
    }

    /// <summary>"Update cannot change a key part": a key part that differs from the record's is 422 <c>readOnly</c> at that part and the row
    /// is unchanged; the same values, or none, are accepted.</summary>
    public void An_update_cannot_change_a_key_part()
    {
        Assert.True(records.Create(SoftLine, Body(("order", 10248L), ("product", 11L), ("quantity", 5L))).IsValid);

        var product = records.Update(SoftLine, K(10248, 11), Body(("order", 10248L), ("product", 72L), ("quantity", 8L)));
        Assert.Equal("product:readOnly:Product cannot be changed.", Errs(product.Errors));
        var order = records.Update(SoftLine, K(10248, 11), Body(("order", 10249L), ("product", 11L), ("quantity", 8L)));
        Assert.Equal("order:readOnly:Order cannot be changed.", Errs(order.Errors));
        var both = records.Update(SoftLine, K(10248, 11), Body(("order", 10249L), ("product", 72L), ("quantity", 8L)));
        Assert.Equal("order:readOnly:Order cannot be changed. | product:readOnly:Product cannot be changed.", Errs(both.Errors));
        var wrongKind = records.Update(SoftLine, K(10248, 11), Body(("product", "11"), ("quantity", 8L)));
        Assert.Equal("product:readOnly:Product cannot be changed.", Errs(wrongKind.Errors));
        Assert.Equal(["10248,11,5"], Rows(SoftLine));

        Assert.True(records.Update(SoftLine, K(10248, 11), Body(("order", 10248L), ("product", 11L), ("quantity", 8L))).IsValid);
        Assert.True(records.Update(SoftLine, K(10248, 11), Body(("quantity", 9L))).IsValid);
        Assert.Equal(["10248,11,9"], Rows(SoftLine));
    }

    // ---- 4.4 audit ---------------------------------------------------------------------------------------------------

    /// <summary>"Audit entry for an order line": the entries of a composite-keyed record hold the composite <c>record_key</c> text, and
    /// the trail reads back by that key.</summary>
    public void Audit_entries_of_a_composite_keyed_record_hold_the_composite_key_text()
    {
        Assert.True(records.Create(SoftLine, Body(("order", 10248L), ("product", 11L), ("quantity", 5L))).IsValid);
        Assert.True(records.Update(SoftLine, K(10248, 11), Body(("quantity", 6L))).IsValid);
        Assert.True(records.Delete(SoftLine, K(10248, 11)).IsDeleted);

        using var c = db.Open();
        var entries = c.Query("SELECT CAST(e.record_key AS text) AS k, e.action, t.qualified_name FROM karu_audit_entry e " +
                "JOIN karu_entity_type t ON t.id = e.entity_type_id ORDER BY e.id")
            .Select(r => $"{r.qualified_name}#{r.k} {r.action}").ToList();
        Assert.Equal(["Sales.SoftLine#10248,11 Created", "Sales.SoftLine#10248,11 Updated", "Sales.SoftLine#10248,11 Deleted"], entries);

        var trail = new Karu.Data.Audit.AuditTrailWriter(db.Provider).ReadForRecord(c, null, "Sales.SoftLine", K(10248, 11));
        Assert.Equal(["Created", "Updated", "Deleted"], trail.Select(e => e.Entry.Action));
        Assert.All(trail, e => Assert.Equal(K(10248, 11), e.Entry.RecordId));
        var change = Assert.Single(trail[1].Changes);
        Assert.Equal(("quantity", "5", "6"), (change.Field, change.OldValue, change.NewValue));
        Assert.Empty(new Karu.Data.Audit.AuditTrailWriter(db.Provider).ReadForRecord(c, null, "Sales.SoftLine", K(10248, 12)));
    }
}
