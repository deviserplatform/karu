using Karu.Data.Schema;
using Karu.Data.Sqlite;
using Karu.Metamodel;
using static Karu.Data.Sqlite.Tests.TestSupport;

namespace Karu.Data.Sqlite.Tests;

public class DdlTests
{
    /// <summary>sqlite-dialect "Create-table DDL for Product": Product with a <c>brand</c> reference to Catalogue.Brand.</summary>
    internal static EntityDef ReferencingProduct() => new("catalogue", "Product",
    [
        Field("sku", FieldType.String, unique: true),
        Field("name", FieldType.String),
        new FieldDef("brand", FieldType.Ref, Naming.ReferenceColumn("brand"), Label.ForField("catalogue", "Product", "brand"),
            required: true, target: new ReferenceTarget("Catalogue.Brand", "catalogue_brand")),
        Field("price", FieldType.Decimal, precision: 12, scale: 2),
    ]);

    internal static EntityDef Brand() => new("catalogue", "Brand", [Field("name", FieldType.String)]);

    private static string Render(SqliteProvider p, EntityDef entity) =>
        string.Join("\n\n", SchemaOperation.ForNewEntity(entity).Select(p.Ddl.Render)) + "\n";

    [Fact]
    public void Create_product_matches_golden_byte_for_byte()
    {
        using var db = new TempDb();
        var actual = Render(db.Provider, ReferencingProduct());
        var path = Path.Combine(GoldenDir, "create_product.sqlite.sql");
        if (Environment.GetEnvironmentVariable("KARU_UPDATE_GOLDEN") == "1") File.WriteAllText(path, actual, new System.Text.UTF8Encoding(false));
        Assert.Equal(File.ReadAllBytes(path), System.Text.Encoding.UTF8.GetBytes(actual));
        Assert.Contains("\"brand_id\" INTEGER NOT NULL REFERENCES \"catalogue_brand\" (\"id\")", actual);
        Assert.Contains("CREATE INDEX \"ix_catalogue_product_brand_id\" ON \"catalogue_product\" (\"brand_id\");", actual);
        Assert.Contains("WHERE \"deleted_at\" IS NULL;", actual);
    }

    [Fact]
    public void Ddl_executes_on_a_temp_database_and_unique_index_is_enforced()
    {
        using var db = new TempDb();
        using var c = db.Open();
        Exec(c, Render(db.Provider, Product()));
        Assert.Equal(1L, Scalar(c, "SELECT COUNT(*) FROM sqlite_master WHERE type='index' AND name='ux_catalogue_product_sku'"));
        const string insert = "INSERT INTO catalogue_product (sku,name,brand,category,price,warranty_months) VALUES ('A','n','b','Audio',1.5,12)";
        Exec(c, insert);
        Assert.ThrowsAny<System.Data.Common.DbException>(() => Exec(c, insert));
    }

    [Fact]
    public void Deleted_sku_can_be_reused_because_the_unique_index_is_partial()
    {
        using var db = new TempDb();
        using var c = db.Open();
        Exec(c, Render(db.Provider, Product()));
        const string insert = "INSERT INTO catalogue_product (sku,name,brand,category,price,warranty_months) VALUES ('TV-55-OLED','n','b','Audio',1.5,12)";
        Exec(c, insert);
        Exec(c, "UPDATE catalogue_product SET deleted_at = '2026-10-29 10:00:00.000' WHERE sku = 'TV-55-OLED'");
        Exec(c, insert);
        Assert.Equal(2L, Scalar(c, "SELECT COUNT(*) FROM catalogue_product WHERE sku = 'TV-55-OLED'"));
        Assert.ThrowsAny<System.Data.Common.DbException>(() => Exec(c, insert)); // still unique among live rows
    }

    [Fact]
    public void Reference_ddl_executes_and_index_exists()
    {
        using var db = new TempDb();
        using var c = db.Open();
        Exec(c, Render(db.Provider, Brand()));
        Exec(c, Render(db.Provider, ReferencingProduct()));
        Assert.Equal(1L, Scalar(c, "SELECT COUNT(*) FROM sqlite_master WHERE type='index' AND name='ix_catalogue_product_brand_id'"));
        Assert.Equal("catalogue_brand", Scalar(c, "SELECT \"table\" FROM pragma_foreign_key_list('catalogue_product')"));
    }

    /// <summary>add-composite-keys (fix): a managed composite-keyed entity (OrderLine, key: [order, product]); the
    /// generated CREATE TABLE must carry a composite PRIMARY KEY so duplicate keys are rejected at the database, not
    /// only by the save pipeline.</summary>
    internal static EntityDef ManagedOrderLine()
    {
        var order = new FieldDef("order", FieldType.Ref, Naming.ReferenceColumn("order"), Label.ForField("sales", "OrderLine", "order"),
            required: true, target: new ReferenceTarget("Catalogue.Brand", "catalogue_brand"));
        var product = Field("product", FieldType.Int);
        var quantity = Field("quantity", FieldType.Int);
        return new("sales", "OrderLine", [order, product, quantity], key: KeyDef.Composite([order, product]));
    }

    [Fact]
    public void Composite_key_create_table_has_a_primary_key_on_both_columns()
    {
        var actual = Render(new TempDb().Provider, ManagedOrderLine());
        Assert.Contains("PRIMARY KEY (\"order_id\", \"product\")", actual);
    }

    [Fact]
    public void Composite_key_primary_key_is_enforced_on_a_real_database()
    {
        using var db = new TempDb();
        using var c = db.Open();
        Exec(c, Render(db.Provider, DdlTests.Brand()));
        Exec(c, "INSERT INTO catalogue_brand (name) VALUES ('Acme')");
        Exec(c, Render(db.Provider, ManagedOrderLine()));
        const string insert = "INSERT INTO sales_order_line (order_id, product, quantity) VALUES (1, 1, 1)";
        Exec(c, insert);
        Assert.ThrowsAny<System.Data.Common.DbException>(() => Exec(c, insert));
    }

    [Fact]
    public void Optional_fields_are_nullable()
    {
        var f = Field("note", FieldType.String, required: false);
        Assert.Equal("TEXT", new SqliteTypeMapper().ColumnType(f));
    }

    [Fact]
    public void Platform_deletedAt_is_nullable_text_and_optional_reference_has_no_not_null()
    {
        var types = new SqliteTypeMapper();
        Assert.Equal("TEXT", types.ColumnType(FieldDef.PlatformDeletedAt));
        var parent = new FieldDef("parent", FieldType.Ref, "parent_id", new Label("p", "Parent"),
            target: new ReferenceTarget("Catalogue.Category", "catalogue_category"));
        Assert.Equal("INTEGER REFERENCES \"catalogue_category\" (\"id\")", types.ColumnType(parent));
    }
}
