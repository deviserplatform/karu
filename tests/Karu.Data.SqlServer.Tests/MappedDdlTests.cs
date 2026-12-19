using Karu.Data.Schema;
using Karu.Metamodel;
using static Karu.Data.SqlServer.Tests.TestSupport;

namespace Karu.Data.SqlServer.Tests;

/// <summary>add-sqlserver-existing-databases D8: DDL of mapped entities (test fixtures) and of references to mapped tables. Replaces
/// the S2 test that refused a mapped entity. Mirrors the PostgreSQL <c>MappedDdlTests</c>; no mapped column carries a
/// <c>COLLATE</c> (ADR-0048).</summary>
public class MappedDdlTests
{
    private static FieldDef Col(string name, string column, FieldType type, bool required = true, string? physical = null,
        int precision = 12, int scale = 2, ReferenceTarget? target = null, decimal? max = null) =>
        new(name, type, column, new Label(name, name), required: required, precision: precision, scale: scale,
            target: target, physicalType: physical, max: max, mapped: true);

    private static EntityStorage Storage(string? schema, KeyGeneration key, SoftDeleteDef soft, string? sequence = null) =>
        new(StorageMode.Mapped, schema, key, sequence, soft, soft.IsSoft ? DeleteMode.Soft : DeleteMode.Hard, false, [], null);

    /// <summary>A smallint identity key and no soft delete.</summary>
    private static EntityDef Category(string? schema) => new("sales", "Category",
        [Col("name", "name", FieldType.String, max: 50)],
        storage: Storage(schema, KeyGeneration.Identity, SoftDeleteDef.None), table: "categories",
        id: FieldDef.ForMappedId("category_id", "smallint"));

    /// <summary>A bigint key, a flag soft delete and a smallint reference to Category.</summary>
    private static EntityDef Product(string? schema) => new("sales", "Product",
    [
        Col("name", "product_name", FieldType.String, max: 100),
        Col("category", "category_id", FieldType.Ref, required: false, physical: "smallint",
            target: new ReferenceTarget("Sales.Category", "categories", schema, "category_id", Mapped: true)),
        Col("unitPrice", "unit_price", FieldType.Decimal, precision: 10, scale: 2),
        Col("discontinued", "discontinued", FieldType.Bool),
    ], storage: Storage(schema, KeyGeneration.Identity, new SoftDeleteDef(SoftDeleteKind.Flag, "is_deleted")),
        table: "products", id: FieldDef.ForMappedId("product_id"));

    /// <summary>A timestamp soft delete of declared type <c>datetime2(3)</c>.</summary>
    private static EntityDef Order(string? schema) => new("sales", "Order",
    [
        Col("orderDate", "OrderDate", FieldType.DateTime, physical: "datetime2(3)"),
        Col("shipCity", "ShipCity", FieldType.String, required: false, max: 30),
    ], storage: Storage(schema, KeyGeneration.Identity, new SoftDeleteDef(SoftDeleteKind.Timestamp, "CancelledAt", "datetime2(3)")),
        table: "Orders", id: FieldDef.ForMappedId("OrderID"));

    /// <summary>A managed entity whose reference points at the mapped Order table.</summary>
    private static EntityDef Note(string? schema) => new("sales", "Note",
    [
        new FieldDef("order", FieldType.Ref, Naming.ReferenceColumn("order"), Label.ForField("sales", "Note", "order"),
            required: true, target: new ReferenceTarget("Sales.Order", "Orders", schema, "OrderID", Mapped: true)),
        new FieldDef("text", FieldType.String, "text", Label.ForField("sales", "Note", "text"), max: 100),
    ]);

    private static string Render(SqlServerProvider p, EntityDef entity) =>
        string.Join("\n\n", SchemaOperation.ForNewEntity(entity).Select(p.Ddl.Render)) + "\n";

    private static readonly SqlServerProvider NoServer = new(null);

    [Fact]
    public void Smallint_identity_key_with_schema()
    {
        var actual = Render(NoServer, Category("shop"));
        AssertGolden("mapped_create_category.sqlserver.sql", actual);
        Assert.StartsWith("IF SCHEMA_ID(N'shop') IS NULL EXEC(N'CREATE SCHEMA [shop]');", actual);
        Assert.Contains("\"category_id\" smallint IDENTITY(1,1) PRIMARY KEY", actual);
        Assert.DoesNotContain("deleted_at", actual);
        Assert.DoesNotContain("INDEX", actual);
    }

    [Fact]
    public void Bigint_key_flag_soft_delete_and_smallint_reference()
    {
        var actual = Render(NoServer, Product("shop"));
        AssertGolden("mapped_create_product.sqlserver.sql", actual);
        Assert.Contains("\"product_id\" bigint IDENTITY(1,1) PRIMARY KEY", actual);
        Assert.Contains("\"category_id\" smallint REFERENCES \"shop\".\"categories\" (\"category_id\")", actual);
        Assert.Contains("\"is_deleted\" bit NOT NULL DEFAULT 0", actual);
        Assert.DoesNotContain("deleted_at", actual);
        Assert.DoesNotContain("INDEX", actual);
    }

    [Fact]
    public void Timestamp_soft_delete_without_schema()
    {
        var actual = Render(NoServer, Order(null));
        AssertGolden("mapped_create_order.sqlserver.sql", actual);
        Assert.DoesNotContain("SCHEMA", actual);
        Assert.Contains("\"OrderDate\" datetime2(3) NOT NULL", actual);
        Assert.Contains("\"CancelledAt\" datetime2(3) NULL\n", actual);
    }

    [Fact]
    public void Sequence_key_defaults_to_next_value_for()
    {
        var entity = new EntityDef("sales", "Tag", [Col("name", "name", FieldType.String, max: 50)],
            storage: Storage("shop", KeyGeneration.Sequence, SoftDeleteDef.None, "tag_seq"), table: "tags",
            id: FieldDef.ForMappedId("tag_id"));
        var actual = Render(NoServer, entity);
        AssertGolden("mapped_create_tag.sqlserver.sql", actual);
        Assert.Contains("DEFAULT (NEXT VALUE FOR [shop].[tag_seq])", actual);
    }

    [Fact]
    public void Uuid_key_with_a_database_default_and_a_string_key()
    {
        var uuid = new EntityDef("sales", "Shipper", [Col("name", "company_name", FieldType.String, max: 40)],
            storage: Storage(null, KeyGeneration.Default, SoftDeleteDef.None), table: "shippers",
            id: FieldDef.ForMappedId("shipper_id", "uniqueidentifier", KeyType.Uuid));
        var text = new EntityDef("sales", "Territory", [Col("name", "name", FieldType.String, max: 40)],
            storage: Storage(null, KeyGeneration.None, SoftDeleteDef.None), table: "territories",
            id: FieldDef.ForMappedId("TerritoryCode", "varchar(20)", KeyType.String));
        var uuidSql = Render(NoServer, uuid);
        Assert.Contains("\"shipper_id\" uniqueidentifier PRIMARY KEY DEFAULT NEWID()", uuidSql);
        var textSql = Render(NoServer, text);
        Assert.Contains("\"TerritoryCode\" varchar(20) PRIMARY KEY", textSql);
        Assert.DoesNotContain("COLLATE", textSql);
    }

    [Fact]
    public void Managed_note_references_a_schema_qualified_mapped_order()
    {
        var actual = Render(NoServer, Note("shop"));
        AssertGolden("mapped_create_note.sqlserver.sql", actual);
        Assert.Contains("\"order_id\" bigint NOT NULL CONSTRAINT \"fk_sales_note_order_id\" REFERENCES \"shop\".\"Orders\" (\"OrderID\")", actual);
        Assert.Contains("REFERENCES \"Orders\" (\"OrderID\")", Render(NoServer, Note(null)));
    }

    /// <summary>Scenario "Mapped test table without collation".</summary>
    [Fact]
    public void Mapped_test_table_without_collation()
    {
        foreach (var entity in new[] { Category("shop"), Product("shop"), Order(null), Note("shop") })
            if (entity.IsMapped) Assert.DoesNotContain("COLLATE", Render(NoServer, entity));
        var text = Render(NoServer, Category(null));
        Assert.Contains("\"name\" nvarchar(50) NOT NULL", text);
        // Karu's own tables keep their collation, so their DDL does not change.
        Assert.Contains("COLLATE Latin1_General_100_BIN2", Render(NoServer, Note("shop")));
    }

    [Fact]
    public void A_sequence_name_with_a_bracket_is_escaped_as_a_literal_and_an_identifier()
    {
        var entity = new EntityDef("sales", "Tag", [Col("name", "name", FieldType.String, max: 50)],
            storage: Storage("shop", KeyGeneration.Sequence, SoftDeleteDef.None, "a]b'c"), table: "tags",
            id: FieldDef.ForMappedId("tag_id"));
        var actual = Render(NoServer, entity);
        Assert.Contains("IF OBJECT_ID(N'[shop].[a]]b''c]', N'SO') IS NULL CREATE SEQUENCE [shop].[a]]b'c] AS bigint START WITH 1;", actual);
        Assert.Contains("DEFAULT (NEXT VALUE FOR [shop].[a]]b'c])", actual);
    }

    [SqlServerFact]
    public void Every_golden_executes_and_behaves()
    {
        using var db = new TestDb();
        {
            using var c = db.Open();
            foreach (var e in new[] { Category(null), Product(null), Order(null), Note(null) })
                foreach (var operation in SchemaOperation.ForNewEntity(e)) Exec(c, db.Provider.Ddl.Render(operation));
            Exec(c, "INSERT INTO categories (name) VALUES (N'Books')");
            Exec(c, "INSERT INTO products (product_name, category_id, unit_price, discontinued) VALUES (N'Pen', 1, 1.5, 0)");
            Assert.Equal(false, Scalar(c, "SELECT is_deleted FROM products"));
            Exec(c, "INSERT INTO Orders (OrderDate) VALUES ('2026-01-01')");
            Exec(c, "INSERT INTO sales_note (order_id, text) VALUES (1, N'ok')");
            Assert.ThrowsAny<System.Data.Common.DbException>(() => Exec(c, "INSERT INTO sales_note (order_id, text) VALUES (99, N'x')"));
            Assert.Equal("smallint", Scalar(c, "SELECT DATA_TYPE FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_NAME = 'categories' AND COLUMN_NAME = 'category_id'"));
            // The mapped string column took the database's collation, not BIN2.
            Assert.NotEqual(SqlServerTypeMapper.Collation, Scalar(c, "SELECT COLLATION_NAME FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_NAME = 'categories' AND COLUMN_NAME = 'name'"));
            Assert.Equal(SqlServerTypeMapper.Collation, Scalar(c, "SELECT COLLATION_NAME FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_NAME = 'sales_note' AND COLUMN_NAME = 'text'"));
        }
    }

    [SqlServerFact]
    public void A_schema_qualified_table_is_created_with_its_schema()
    {
        var schema = "mt_" + Guid.NewGuid().ToString("N");
        try
        {
            TestDb.Admin(c =>
            {
                foreach (var e in new[] { Category(schema), Product(schema) })
                    foreach (var operation in SchemaOperation.ForNewEntity(e)) Exec(c, NoServer.Ddl.Render(operation));
                Exec(c, $"INSERT INTO [{schema}].[categories] (name) VALUES (N'Books')");
                Exec(c, $"INSERT INTO [{schema}].[products] (product_name, category_id, unit_price, discontinued) VALUES (N'Pen', 1, 1.5, 0)");
                Assert.Equal(1, Scalar(c, $"SELECT COUNT(*) FROM [{schema}].[products] WHERE category_id = 1"));
                // A second create finds the schema in place.
                Exec(c, NoServer.Ddl.Render(new CreateTable(Category(schema))).Split("\n\n")[0]);
            });
        }
        finally
        {
            TestDb.Admin(c =>
            {
                Exec(c, $"IF OBJECT_ID(N'[{schema}].[products]') IS NOT NULL DROP TABLE [{schema}].[products]");
                Exec(c, $"IF OBJECT_ID(N'[{schema}].[categories]') IS NOT NULL DROP TABLE [{schema}].[categories]");
                Exec(c, $"IF SCHEMA_ID(N'{schema}') IS NOT NULL DROP SCHEMA [{schema}]");
            });
        }
    }
}
