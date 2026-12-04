using Karu.Data.Schema;
using Karu.Metamodel;
using static Karu.Data.Sqlite.Tests.TestSupport;

namespace Karu.Data.Sqlite.Tests;

/// <summary>add-storage-mapping D9: DDL of mapped entities (scenario fixtures) and of references to mapped tables.</summary>
public class MappedDdlTests
{

    private static FieldDef Col(string name, string column, FieldType type, bool required = true, string? physical = null,
        int precision = 12, int scale = 2, ReferenceTarget? target = null) =>
        new(name, type, column, new Label(name, name), required: required, precision: precision, scale: scale,
            target: target, physicalType: physical, mapped: true);

    private static EntityStorage Storage(string? schema, KeyGeneration key, SoftDeleteDef soft, string? sequence = null) =>
        new(StorageMode.Mapped, schema, key, sequence, soft, soft.IsSoft ? DeleteMode.Soft : DeleteMode.Hard, false, [], null);

    /// <summary>A smallint identity key and no soft delete.</summary>
    private static EntityDef Category(string? schema) => new("sales", "Category",
        [Col("name", "name", FieldType.String)],
        storage: Storage(schema, KeyGeneration.Identity, SoftDeleteDef.None), table: "categories",
        id: FieldDef.ForMappedId("category_id", "smallint"));

    /// <summary>A bigint key, a flag soft delete and a smallint reference to Category.</summary>
    private static EntityDef Product(string? schema) => new("sales", "Product",
    [
        Col("name", "product_name", FieldType.String),
        Col("category", "category_id", FieldType.Ref, required: false, physical: "smallint",
            target: new ReferenceTarget("Sales.Category", "categories", schema, "category_id", Mapped: true)),
        Col("unitPrice", "unit_price", FieldType.Decimal, precision: 10, scale: 2),
        Col("discontinued", "discontinued", FieldType.Bool),
    ], storage: Storage(schema, KeyGeneration.Identity, new SoftDeleteDef(SoftDeleteKind.Flag, "is_deleted")),
        table: "products", id: FieldDef.ForMappedId("product_id"));

    /// <summary>A timestamp soft delete of declared type <c>timestamp</c>.</summary>
    private static EntityDef Order(string? schema) => new("sales", "Order",
    [
        Col("orderDate", "OrderDate", FieldType.DateTime, physical: "timestamp"),
        Col("shipCity", "ShipCity", FieldType.String, required: false),
    ], storage: Storage(schema, KeyGeneration.Identity, new SoftDeleteDef(SoftDeleteKind.Timestamp, "CancelledAt", "timestamp")),
        table: "Orders", id: FieldDef.ForMappedId("OrderID"));

    /// <summary>A managed entity whose reference points at the mapped Order table.</summary>
    private static EntityDef Note(string? schema) => new("sales", "Note",
    [
        new FieldDef("order", FieldType.Ref, Naming.ReferenceColumn("order"), Label.ForField("sales", "Note", "order"),
            required: true, target: new ReferenceTarget("Sales.Order", "Orders", schema, "OrderID", Mapped: true)),
        new FieldDef("text", FieldType.String, "text", Label.ForField("sales", "Note", "text")),
    ]);

    private static string Render(SqliteProvider p, EntityDef entity) =>
        string.Join("\n\n", SchemaOperation.ForNewEntity(entity).Select(p.Ddl.Render)) + "\n";

    private static void Golden(string file, string actual)
    {
        var path = Path.Combine(GoldenDir, file);
        if (Environment.GetEnvironmentVariable("KARU_UPDATE_GOLDEN") == "1") File.WriteAllText(path, actual, new System.Text.UTF8Encoding(false));
        Assert.True(File.Exists(path), $"Missing golden {path}");
        Assert.Equal(File.ReadAllBytes(path), System.Text.Encoding.UTF8.GetBytes(actual));
    }

    [Fact]
    public void Smallint_identity_key_is_integer_primary_key()
    {
        using var db = new TempDb();
        var actual = Render(db.Provider, Category(null));
        Golden("mapped_create_category.sqlite.sql", actual);
        Assert.Contains("\"category_id\" INTEGER PRIMARY KEY", actual);
        Assert.DoesNotContain("deleted_at", actual);
        Assert.DoesNotContain("INDEX", actual);
    }

    [Fact]
    public void Flag_soft_delete_and_smallint_reference()
    {
        using var db = new TempDb();
        var actual = Render(db.Provider, Product(null));
        Golden("mapped_create_product.sqlite.sql", actual);
        Assert.Contains("\"is_deleted\" INTEGER NOT NULL DEFAULT 0", actual);
        Assert.Contains("REFERENCES \"categories\" (\"category_id\")", actual);
        Assert.DoesNotContain("deleted_at", actual);
        Assert.DoesNotContain("INDEX", actual);
    }

    [Fact]
    public void Timestamp_soft_delete_is_nullable()
    {
        using var db = new TempDb();
        var actual = Render(db.Provider, Order(null));
        Golden("mapped_create_order.sqlite.sql", actual);
        Assert.Contains("\"CancelledAt\" TEXT\n", actual);
    }

    [Fact]
    public void Managed_note_references_a_mapped_order()
    {
        using var db = new TempDb();
        var actual = Render(db.Provider, Note(null));
        Golden("mapped_create_note.sqlite.sql", actual);
        Assert.Contains("\"order_id\" INTEGER NOT NULL REFERENCES \"Orders\" (\"OrderID\")", actual);
        Assert.Contains("\"deleted_at\" TEXT", actual);
    }

    [Fact]
    public void Every_golden_executes_and_key_and_soft_delete_behave()
    {
        using var db = new TempDb();
        using var c = db.Open();
        Exec(c, "PRAGMA foreign_keys = ON");
        foreach (var e in new[] { Category(null), Product(null), Order(null), Note(null) }) Exec(c, Render(db.Provider, e));
        Exec(c, "INSERT INTO categories (name) VALUES ('Books')");
        Exec(c, "INSERT INTO products (product_name, category_id, unit_price, discontinued) VALUES ('Pen', 1, 1.5, 0)");
        Assert.Equal(0L, Scalar(c, "SELECT is_deleted FROM products"));
        Exec(c, "INSERT INTO Orders (OrderDate) VALUES ('2026-01-01 00:00:00')");
        Assert.Equal(1L, Scalar(c, "SELECT COUNT(*) FROM Orders WHERE CancelledAt IS NULL"));
        Exec(c, "INSERT INTO sales_note (order_id, text) VALUES (1, 'ok')");
        Assert.ThrowsAny<System.Data.Common.DbException>(() => Exec(c, "INSERT INTO sales_note (order_id, text) VALUES (99, 'x')"));
        Assert.Equal(0L, Scalar(c, "SELECT COUNT(*) FROM pragma_table_info('categories') WHERE name = 'deleted_at'"));
    }
}
