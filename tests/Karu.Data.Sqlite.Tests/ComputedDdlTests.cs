using Karu.Data.Migrations;
using Karu.Data.Schema;
using Karu.Data.Sqlite;
using Karu.Metamodel;
using static Karu.Data.Sqlite.Tests.TestSupport;

namespace Karu.Data.Sqlite.Tests;

/// <summary>add-extension-sdk 5.1 and 5.2 on SQLite (D9): a stored computed field is a nullable column, a computed field
/// that is not stored has none, in the create-table DDL and in the table rebuild of an alter.</summary>
public class ComputedDdlTests
{
    private static FieldDef Computed(string name, FieldType type, string contract, bool stored) =>
        new(name, type, Naming.Column(name), Label.ForField("catalogue", "Product", name),
            readOnly: true, computed: contract, stored: stored);

    private static readonly FieldDef[] Plain =
    [
        Field("sku", FieldType.String, unique: true),
        Field("name", FieldType.String),
        Field("price", FieldType.Decimal, precision: 12, scale: 2),
    ];

    /// <summary>Product with <c>label</c> (not stored) first and a stored <c>premium</c> last.</summary>
    internal static EntityDef ComputedProduct() => new("catalogue", "Product",
    [
        Computed("label", FieldType.String, "Catalogue.ProductLabel", stored: false),
        .. Plain,
        Computed("premium", FieldType.Bool, "Catalogue.IsPremium", stored: true),
    ]);

    private static string Render(SqliteProvider p, EntityDef entity) =>
        string.Join("\n\n", SchemaOperation.ForNewEntity(entity).Select(p.Ddl.Render)) + "\n";

    [Fact]
    public void Field_that_is_not_stored_has_no_column_and_stored_premium_is_nullable()
    {
        using var db = new TempDb();
        Assert.Equal(
            "CREATE TABLE \"catalogue_product\" (\n" +
            "  \"id\" INTEGER PRIMARY KEY,\n" +
            "  \"deleted_at\" TEXT,\n" +
            "  \"sku\" TEXT NOT NULL,\n" +
            "  \"name\" TEXT NOT NULL,\n" +
            "  \"price\" REAL NOT NULL,\n" +
            "  \"premium\" INTEGER\n" +
            ");\n\n" +
            "CREATE UNIQUE INDEX \"ux_catalogue_product_sku\" ON \"catalogue_product\" (\"sku\") WHERE \"deleted_at\" IS NULL;\n",
            Render(db.Provider, ComputedProduct()));
    }

    [Fact]
    public void Ddl_executes_and_the_table_has_a_nullable_premium_and_no_label()
    {
        using var db = new TempDb();
        using var c = db.Open();
        Exec(c, Render(db.Provider, ComputedProduct()));
        Assert.Equal(0L, Scalar(c, "SELECT COUNT(*) FROM pragma_table_info('catalogue_product') WHERE name = 'label'"));
        Assert.Equal(0L, Scalar(c, "SELECT \"notnull\" FROM pragma_table_info('catalogue_product') WHERE name = 'premium'"));
        Assert.Equal("INTEGER", Scalar(c, "SELECT type FROM pragma_table_info('catalogue_product') WHERE name = 'premium'"));
        Exec(c, "INSERT INTO catalogue_product (sku, name, price) VALUES ('TV-55', 'OLED', 1299.0)");
        Assert.Equal(DBNull.Value, Scalar(c, "SELECT premium FROM catalogue_product"));
    }

    [Fact]
    public void Adding_stored_premium_rebuilds_without_label_and_keeps_rows_with_null()
    {
        var before = new EntityDef("catalogue", "Product", Plain);
        var old = ModelSnapshot.From([before]);
        var after = ComputedProduct();
        var r = AlterDiff.Compare(old.Tables[0], after, old);
        var alter = Assert.IsType<AlterTable>(r.Alter);
        Assert.Empty(r.Review);

        using var db = new TempDb();
        var sql = db.Provider.Ddl.Render(alter);
        Assert.DoesNotContain("label", sql);
        Assert.DoesNotContain("karu_review", sql);
        Assert.Contains("\"premium\" INTEGER\n", sql);
        Assert.Contains("INSERT INTO \"karu_new_catalogue_product\" (\"id\", \"deleted_at\", \"sku\", \"name\", \"price\", \"premium\") " +
            "SELECT \"id\", \"deleted_at\", \"sku\", \"name\", \"price\", NULL FROM \"catalogue_product\";", sql);

        using var c = db.Open();
        Exec(c, Render(db.Provider, before));
        Exec(c, "INSERT INTO catalogue_product (sku, name, price) VALUES ('TV-55', 'OLED', 1299.0)");
        Exec(c, sql);
        Assert.Equal(DBNull.Value, Scalar(c, "SELECT premium FROM catalogue_product WHERE sku = 'TV-55'"));
        Assert.Equal(0L, Scalar(c, "SELECT COUNT(*) FROM pragma_table_info('catalogue_product') WHERE name = 'label'"));
    }
}
