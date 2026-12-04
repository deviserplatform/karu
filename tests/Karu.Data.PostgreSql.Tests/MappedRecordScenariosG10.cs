using System.Data.Common;
using System.Globalization;
using System.Text.Json;
using Dapper;
using Karu.Data.Dialect;
using Karu.Data.Records;
using Karu.Metamodel;

namespace Karu.Data.PostgreSql.Tests;

/// <summary>
/// add-storage-mapping group 10 on code-built mapped models (tables made by the tests' own SQL): the save pipeline of
/// mapped entities. The SQLite and PostgreSQL test projects each hold this file with their namespace; keep the copies in
/// step.
/// </summary>
internal static class MappedRecordScenariosG10
{
    internal sealed record Db(IDialectProvider Provider, Func<DbConnection> Open, bool Pg);

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    // ---- the model ------------------------------------------------------------------------------------------------

    private static EntityStorage Storage(SoftDeleteDef soft, DeleteMode? delete = null, KeyGeneration key = KeyGeneration.Identity,
        string? sequence = null) =>
        new(StorageMode.Mapped, null, key, sequence, soft, delete ?? (soft.IsSoft ? DeleteMode.Soft : DeleteMode.Hard), false, [], null);

    private static FieldDef F(string entity, string name, FieldType type, string column, bool required = false, bool unique = false,
        string? physicalType = null, ReferenceTarget? target = null) =>
        new(name, type, column, Label.ForField("sales", entity, name), required: required, unique: unique, max: type == FieldType.String ? 100 : null,
            precision: 12, scale: 2, target: target, physicalType: physicalType, mapped: true);

    private static ReferenceTarget Target(string name, string table, string key) => new("Sales." + name, table, null, key, Mapped: true);

    private static readonly SoftDeleteDef Stamp = new(SoftDeleteKind.Timestamp, "CancelledAt", "timestamp");

    public static readonly EntityDef Category = new("sales", "Category", [F("Category", "name", FieldType.String, "name", true, true)],
        storage: Storage(SoftDeleteDef.None), table: "categories", id: FieldDef.ForMappedId("category_id", "smallint"));

    public static readonly EntityDef Product = new("sales", "Product",
        [
            F("Product", "name", FieldType.String, "product_name", true, true),
            F("Product", "category", FieldType.Ref, "category_id", physicalType: "smallint", target: Target("Category", "categories", "category_id")),
            F("Product", "unitPrice", FieldType.Decimal, "unit_price"),
        ],
        storage: Storage(new SoftDeleteDef(SoftDeleteKind.Flag, "is_deleted")), table: "products", id: FieldDef.ForMappedId("product_id"));

    public static readonly EntityDef Employee = new("sales", "Employee", [F("Employee", "name", FieldType.String, "name", true)],
        storage: Storage(SoftDeleteDef.None, key: KeyGeneration.Sequence, sequence: "employee_seq"), table: "employees",
        id: FieldDef.ForMappedId("employee_id"));

    public static readonly EntityDef Item = new("sales", "Item", [F("Item", "label", FieldType.String, "label", true)],
        storage: Storage(SoftDeleteDef.None), table: "items", id: FieldDef.ForMappedId("item_id"));

    private static readonly ChildCollectionDef Lines = new("lines", "Sales.OrderLine", new Label("sales.Order.lines", "Lines"));

    public static readonly EntityDef Order = new("sales", "Order", [F("Order", "number", FieldType.String, "OrderNumber", true)],
        isAggregate: true, children: [Lines], storage: Storage(Stamp), table: "Orders", id: FieldDef.ForMappedId("OrderID"));

    public static readonly EntityDef OrderLine = new("sales", "OrderLine", [F("OrderLine", "note", FieldType.String, "Note", true)],
        owner: new OwnerDef("Sales.Order", "lines"),
        ownerField: FieldDef.ForOwner("sales", "OrderLine", "Order", Target("Order", "Orders", "OrderID"), "OrderID"),
        storage: Storage(new SoftDeleteDef(SoftDeleteKind.Timestamp, "VoidedAt", "timestamp")), table: "OrderLines", id: FieldDef.ForMappedId("LineID"));

    private static readonly ChildCollectionDef Notes = new("notes", "Sales.HardNote", new Label("sales.HardOrder.notes", "Notes"));

    public static readonly EntityDef HardOrder = new("sales", "HardOrder", [F("HardOrder", "title", FieldType.String, "title", true)],
        isAggregate: true, children: [Notes], storage: Storage(SoftDeleteDef.None), table: "h_orders", id: FieldDef.ForMappedId("h_order_id"));

    public static readonly EntityDef HardNote = new("sales", "HardNote", [F("HardNote", "text", FieldType.String, "text", true)],
        owner: new OwnerDef("Sales.HardOrder", "notes"),
        ownerField: FieldDef.ForOwner("sales", "HardNote", "HardOrder", Target("HardOrder", "h_orders", "h_order_id"), "h_order_id"),
        storage: Storage(SoftDeleteDef.None), table: "h_notes", id: FieldDef.ForMappedId("h_note_id"));

    private static readonly ChildCollectionDef Rows = new("rows", "Sales.FixedRow", new Label("sales.FixedOrder.rows", "Rows"));

    public static readonly EntityDef FixedOrder = new("sales", "FixedOrder", [F("FixedOrder", "title", FieldType.String, "title", true)],
        isAggregate: true, children: [Rows], storage: Storage(SoftDeleteDef.None, DeleteMode.Disabled), table: "d_orders", id: FieldDef.ForMappedId("d_order_id"));

    public static readonly EntityDef FixedRow = new("sales", "FixedRow", [F("FixedRow", "text", FieldType.String, "text", true)],
        owner: new OwnerDef("Sales.FixedOrder", "rows"),
        ownerField: FieldDef.ForOwner("sales", "FixedRow", "FixedOrder", Target("FixedOrder", "d_orders", "d_order_id"), "d_order_id"),
        storage: Storage(SoftDeleteDef.None, DeleteMode.Disabled), table: "d_rows", id: FieldDef.ForMappedId("d_row_id"));

    public static AppModel Model(bool pg) => new("legacy", "Legacy",
        [new FeatureDef("sales", "Sales", [Category, Product, Employee, Item, Order, OrderLine, HardOrder, HardNote, FixedOrder, FixedRow], [])],
        new DataSourceDef("default", pg ? "postgresql" : "sqlite", null));

    // ---- the tables -----------------------------------------------------------------------------------------------

    private static string Pk(Db db, string type = "integer") => db.Pg ? $"{type} GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY" : "INTEGER PRIMARY KEY";

    private static string Schema(Db db) => $$"""
        CREATE TABLE categories (category_id {{Pk(db, "smallint")}}, name text NOT NULL);
        CREATE TABLE products (product_id {{Pk(db)}}, product_name text NOT NULL, category_id {{(db.Pg ? "smallint" : "INTEGER")}},
            unit_price {{(db.Pg ? "numeric(12,2)" : "REAL")}}, is_deleted {{(db.Pg ? "boolean" : "INTEGER")}});
        CREATE TABLE items (item_id {{Pk(db)}}, label text NOT NULL);
        CREATE TABLE item_extras (extra_id {{Pk(db)}}, item_id integer NOT NULL REFERENCES items (item_id));
        CREATE TABLE "Orders" ("OrderID" {{Pk(db)}}, "OrderNumber" text NOT NULL, "CancelledAt" {{(db.Pg ? "timestamp" : "TEXT")}});
        CREATE TABLE "OrderLines" ("LineID" {{Pk(db)}}, "OrderID" integer NOT NULL, "Note" text NOT NULL, "VoidedAt" {{(db.Pg ? "timestamp" : "TEXT")}});
        CREATE TABLE h_orders (h_order_id {{Pk(db)}}, title text NOT NULL);
        CREATE TABLE h_notes (h_note_id {{Pk(db)}}, h_order_id integer NOT NULL REFERENCES h_orders (h_order_id), text text NOT NULL);
        CREATE TABLE d_orders (d_order_id {{Pk(db)}}, title text NOT NULL);
        CREATE TABLE d_rows (d_row_id {{Pk(db)}}, d_order_id integer NOT NULL, text text NOT NULL);
        {{(db.Pg ? "CREATE SEQUENCE employee_seq START 100; CREATE TABLE employees (employee_id integer PRIMARY KEY, name text NOT NULL);" : "")}}
        """;

    private static RecordService Service(Db db)
    {
        using (var c = db.Open()) Exec(c, Schema(db));
        return new RecordService(db.Provider, Model(db.Pg));
    }

    // ---- helpers --------------------------------------------------------------------------------------------------

    private static void Exec(DbConnection c, string sql)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    private static void Exec(Db db, string sql)
    {
        using var c = db.Open();
        Exec(c, sql);
    }

    private static long Count(Db db, string sql)
    {
        using var c = db.Open();
        return Convert.ToInt64(c.ExecuteScalar(sql), Inv);
    }

    private static JsonElement Json(object value) => JsonSerializer.SerializeToElement(value);

    private static long Create(RecordService service, EntityDef entity, object body)
    {
        var r = service.Create(entity, Json(body));
        Assert.True(r.IsValid, string.Join("; ", r.Errors.Select(e => $"{e.Field}:{e.Code}")));
        return Convert.ToInt64(r.Record!["id"], Inv);
    }

    // ---- 10.1 create, update, uniqueness, ranges ------------------------------------------------------------------

    /// <summary>"Identity key": the key is left to the database, the response carries what it generated.</summary>
    public static void Identity_key(Db db)
    {
        var service = Service(db);
        var first = Create(service, Product, new { name = "Chai", unitPrice = "4.50" });
        var second = Create(service, Product, new { name = "Chang" });
        Assert.Equal(first + 1, second);
        Assert.Equal(1, Count(db, $"SELECT COUNT(*) FROM products WHERE product_id = {first} AND product_name = 'Chai'"));
        var read = service.Get(Product, first)!;
        Assert.Equal(first, Convert.ToInt64(read["id"], Inv));
        Assert.Equal("Chai", read["name"]);
    }

    /// <summary>"Sequence key" (PostgreSQL): the id comes from <c>nextval</c> of the declared sequence.</summary>
    public static void Sequence_key(Db db)
    {
        var service = Service(db);
        var first = Create(service, Employee, new { name = "Ada" });
        var second = Create(service, Employee, new { name = "Grace" });
        Assert.Equal(100, first);
        Assert.Equal(101, second);
        Assert.Equal(2, Count(db, "SELECT COUNT(*) FROM employees WHERE employee_id IN (100, 101)"));
    }

    /// <summary>"Update a mapped record": the statement writes the mapped columns where the mapped key matches.</summary>
    public static void Update_a_mapped_record(Db db)
    {
        var service = Service(db);
        var id = Create(service, Product, new { name = "Chai", unitPrice = "4.50" });
        var other = Create(service, Product, new { name = "Chang", unitPrice = "1.00" });
        var updated = service.Update(Product, id, Json(new { name = "Chai Tea", unitPrice = "5.25" }));
        Assert.True(updated.IsValid, string.Join("; ", updated.Errors.Select(e => $"{e.Field}:{e.Code}")));
        Assert.Equal("Chai Tea", service.Get(Product, id)!["name"]);
        Assert.Equal(1, Count(db, $"SELECT COUNT(*) FROM products WHERE product_id = {id} AND product_name = 'Chai Tea'"));
        Assert.Equal("Chang", service.Get(Product, other)!["name"]);
        // The record keeps its own value without a unique clash with itself.
        Assert.True(service.Update(Product, id, Json(new { name = "Chai Tea", unitPrice = "6.00" })).IsValid);
        Assert.True(service.Update(Product, 999, Json(new { name = "x" })).NotFound);
    }

    /// <summary>"Duplicate category name".</summary>
    public static void Duplicate_category_name(Db db)
    {
        var service = Service(db);
        Create(service, Category, new { name = "Beverages" });
        var duplicate = service.Create(Category, Json(new { name = "Beverages" }));
        Assert.False(duplicate.IsValid);
        var error = Assert.Single(duplicate.Errors);
        Assert.Equal(("name", "unique"), (error.Field, error.Code));
        Assert.Equal(1, Count(db, "SELECT COUNT(*) FROM categories"));

        var other = Create(service, Category, new { name = "Condiments" });
        var clash = service.Update(Category, other, Json(new { name = "Beverages" }));
        Assert.Equal(("name", "unique"), (clash.Errors.Single().Field, clash.Errors.Single().Code));
        Assert.Equal("Condiments", service.Get(Category, other)!["name"]);
    }

    /// <summary>"Deleted product name reused": a flag-deleted row does not block its value.</summary>
    public static void Deleted_product_name_reused(Db db)
    {
        var service = Service(db);
        Exec(db, db.Pg
            ? "INSERT INTO products (product_id, product_name, is_deleted) VALUES (101, 'Chai', true), (102, 'Tea', NULL)"
            : "INSERT INTO products (product_id, product_name, is_deleted) VALUES (101, 'Chai', 1), (102, 'Tea', NULL)");
        Assert.True(service.Create(Product, Json(new { name = "Chai" })).IsValid);
        // A null flag is live, so it still blocks.
        Assert.Equal("unique", service.Create(Product, Json(new { name = "Tea" })).Errors.Single().Code);
    }

    /// <summary>"Reference out of range": a reference declared smallint refuses 70000 before SQL, nothing is written.</summary>
    public static void Reference_out_of_range(Db db)
    {
        var service = Service(db);
        Exec(db, "INSERT INTO categories (category_id, name) VALUES (3, 'Books')");
        var result = service.Create(Product, Json(new { name = "Chai", category = 70000 }));
        var error = Assert.Single(result.Errors);
        Assert.Equal(("category", "outOfRange"), (error.Field, error.Code));
        Assert.Equal("Category must be between -32768 and 32767.", error.Message);
        Assert.Equal(0, Count(db, "SELECT COUNT(*) FROM products"));
        Assert.True(service.Create(Product, Json(new { name = "Chai", category = 3 })).IsValid);
    }

    /// <summary>"Smallint key read on PostgreSQL" (and SQLite): the id is a JSON number.</summary>
    public static void Smallint_key_read(Db db)
    {
        var service = Service(db);
        Exec(db, "INSERT INTO categories (category_id, name) VALUES (3, 'Books')");
        var record = service.Get(Category, 3)!;
        Assert.Equal(3L, record["id"]);
        var json = JsonSerializer.Serialize(RecordJson.ToJson(Category, record));
        Assert.Contains("\"id\":3", json);
        Assert.Equal([3L], service.List(Category, new Karu.Data.Query.ListRequest()).Items.Select(i => (long)i["id"]!));
    }

    // ---- 10.2 delete strategies -----------------------------------------------------------------------------------

    /// <summary>"Flag delete": the row stays with the flag set and every other column unchanged.</summary>
    public static void Flag_delete(Db db)
    {
        var service = Service(db);
        var id = Create(service, Product, new { name = "Chai", unitPrice = "4.50" });
        Assert.Equal(DeleteStatus.Deleted, service.Delete(Product, id).Status);
        Assert.Equal(1, Count(db, $"SELECT COUNT(*) FROM products WHERE product_id = {id} AND is_deleted IS TRUE AND product_name = 'Chai' AND unit_price = 4.5"));
        Assert.Empty(service.List(Product, new Karu.Data.Query.ListRequest()).Items);
        Assert.Equal(DeleteStatus.Missing, service.Delete(Product, id).Status);
    }

    /// <summary>"Hard delete": the row is removed.</summary>
    public static void Hard_delete(Db db)
    {
        var service = Service(db);
        var id = Create(service, Item, new { label = "Crate" });
        Assert.True(service.Delete(Item, id).IsDeleted);
        Assert.Equal(0, Count(db, "SELECT COUNT(*) FROM items"));
    }

    /// <summary>"Row referenced outside the model": a foreign key of an unmapped table refuses the hard delete.</summary>
    public static void Row_referenced_outside_the_model(Db db)
    {
        var service = Service(db);
        var id = Create(service, Item, new { label = "Crate" });
        var other = Create(service, Item, new { label = "Pallet" });
        Exec(db, $"INSERT INTO item_extras (item_id) VALUES ({id})");
        var result = service.Delete(Item, id);
        Assert.Equal(DeleteStatus.Referenced, result.Status);
        var error = Assert.Single(result.Errors);
        Assert.Equal("referenced", error.Code);
        Assert.Equal("This record is referenced by other rows in the database.", error.Message);
        Assert.Equal(2, Count(db, "SELECT COUNT(*) FROM items"));
        Assert.True(service.Delete(Item, other).IsDeleted);
    }

    /// <summary>The platform <c>referenced</c> check counts live referencing rows only: a flag-deleted product does not.</summary>
    public static void Referenced_check_ignores_a_flag_deleted_row(Db db)
    {
        var service = Service(db);
        var category = Create(service, Category, new { name = "Books" });
        var product = Create(service, Product, new { name = "Chai", category });
        var refused = service.Delete(Category, category);
        Assert.Equal(DeleteStatus.Referenced, refused.Status);
        Assert.Equal("referenced", refused.Errors.Single().Code);
        Assert.Equal(1, Count(db, "SELECT COUNT(*) FROM categories"));

        Assert.True(service.Delete(Product, product).IsDeleted);
        Assert.True(service.Delete(Category, category).IsDeleted);
        Assert.Equal(0, Count(db, "SELECT COUNT(*) FROM categories"));
    }

    /// <summary>A timestamp delete stamps the column with the current UTC time and keeps the row.</summary>
    public static void Timestamp_delete_stamps_utc_now(Db db)
    {
        var service = Service(db);
        var id = Create(service, Order, new { number = "O-1" });
        var other = Create(service, Order, new { number = "O-2" });
        var before = DateTime.UtcNow;
        Assert.True(service.Delete(Order, id).IsDeleted);
        var after = DateTime.UtcNow;

        using var c = db.Open();
        var stored = c.ExecuteScalar($"""SELECT "CancelledAt" FROM "Orders" WHERE "OrderID" = {id}""");
        var stamp = stored is DateTime d ? DateTime.SpecifyKind(d, DateTimeKind.Utc)
            : DateTime.Parse((string)stored!, Inv, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);
        Assert.InRange(stamp, before.AddSeconds(-2), after.AddSeconds(2));
        Assert.Equal(1, Count(db, $"""SELECT COUNT(*) FROM "Orders" WHERE "OrderID" = {other} AND "CancelledAt" IS NULL"""));
        Assert.Null(service.Get(Order, id));
        Assert.NotNull(service.Get(Order, other));
    }

    // ---- 10.3 aggregates ------------------------------------------------------------------------------------------

    /// <summary>"Hard delete of a root with children": the notes go first, then the order, in one transaction.</summary>
    public static void Hard_delete_of_a_root_with_children(Db db)
    {
        var service = Service(db);
        var id = Create(service, HardOrder, new { title = "Three", notes = new[] { new { text = "a" }, new { text = "b" } } });
        var other = Create(service, HardOrder, new { title = "Four", notes = new[] { new { text = "c" } } });
        Assert.Equal(3, Count(db, "SELECT COUNT(*) FROM h_notes"));
        Assert.True(service.Delete(HardOrder, id).IsDeleted);
        Assert.Equal(0, Count(db, $"SELECT COUNT(*) FROM h_orders WHERE h_order_id = {id}"));
        Assert.Equal(0, Count(db, $"SELECT COUNT(*) FROM h_notes WHERE h_order_id = {id}"));
        Assert.Equal(1, Count(db, $"SELECT COUNT(*) FROM h_notes WHERE h_order_id = {other}"));
    }

    /// <summary>A soft cascade stamps each child by its own column and leaves other roots' children alone.</summary>
    public static void Soft_cascade_by_each_childs_own_column(Db db)
    {
        var service = Service(db);
        var id = Create(service, Order, new { number = "O-1", lines = new[] { new { note = "a" }, new { note = "b" } } });
        Create(service, Order, new { number = "O-2", lines = new[] { new { note = "c" } } });
        Assert.True(service.Delete(Order, id).IsDeleted);
        Assert.Equal(1, Count(db, $"""SELECT COUNT(*) FROM "Orders" WHERE "OrderID" = {id} AND "CancelledAt" IS NOT NULL"""));
        Assert.Equal(2, Count(db, $"""SELECT COUNT(*) FROM "OrderLines" WHERE "OrderID" = {id} AND "VoidedAt" IS NOT NULL"""));
        Assert.Equal(1, Count(db, """SELECT COUNT(*) FROM "OrderLines" WHERE "VoidedAt" IS NULL"""));
        Assert.Equal(3, Count(db, """SELECT COUNT(*) FROM "OrderLines" """));
    }

    /// <summary>A child removal on a delete-disabled aggregate is refused with 422 <c>deleteDisabled</c> on the collection;
    /// the whole entity cannot be deleted either.</summary>
    public static void Child_removal_on_a_delete_disabled_aggregate(Db db)
    {
        var service = Service(db);
        var id = Create(service, FixedOrder, new { title = "Fixed", rows = new[] { new { text = "a" }, new { text = "b" } } });
        var rows = ((ChildRecords)service.Get(FixedOrder, id)!["rows"]!).Items.Select(r => Convert.ToInt64(r["id"], Inv)).ToList();

        var removal = service.Update(FixedOrder, id, Json(new { title = "Fixed", rows = new[] { new { id = rows[0], text = "a" } } }));
        Assert.False(removal.IsValid);
        var error = Assert.Single(removal.Errors);
        Assert.Equal(("rows", "deleteDisabled"), (error.Field, error.Code));
        Assert.Equal($"{FixedRow.Label.Text} rows cannot be removed.", error.Message);
        Assert.Equal(2, Count(db, "SELECT COUNT(*) FROM d_rows"));

        var kept = service.Update(FixedOrder, id, Json(new { title = "Renamed", rows = rows.Select(r => new { id = r, text = "x" }).ToArray() }));
        Assert.True(kept.IsValid, string.Join("; ", kept.Errors.Select(e => $"{e.Field}:{e.Code}")));

        var delete = service.Delete(FixedOrder, id);
        Assert.Equal(DeleteStatus.Disabled, delete.Status);
        Assert.Equal(1, Count(db, "SELECT COUNT(*) FROM d_orders"));
    }
}
