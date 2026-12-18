using Karu.Data.Migrations;
using Karu.Data.Schema;
using Karu.Metamodel;
using static Karu.Data.SqlServer.Tests.TestSupport;

namespace Karu.Data.SqlServer.Tests;

/// <summary>add-extension-sdk 5.1 and 5.2 on SQL Server (design D9 of that change): a stored computed field is a nullable
/// column, a computed field that is not stored has none.</summary>
public class ComputedDdlTests
{
    private static FieldDef Computed(string name, FieldType type, string contract, bool stored) =>
        new(name, type, Naming.Column(name), Label.ForField("catalogue", "Product", name),
            readOnly: true, computed: contract, stored: stored);

    private static readonly FieldDef[] Plain =
    [
        new("sku", FieldType.String, "sku", Label.ForField("catalogue", "Product", "sku"), required: true, unique: true, max: 32),
        new("name", FieldType.String, "name", Label.ForField("catalogue", "Product", "name"), required: true, max: 200),
        Field("price", FieldType.Decimal, precision: 12, scale: 2),
    ];

    /// <summary>Product with <c>label</c> (not stored) first and a stored <c>premium</c> last.</summary>
    internal static EntityDef ComputedProduct() => new("catalogue", "Product",
    [
        Computed("label", FieldType.String, "Catalogue.ProductLabel", stored: false),
        .. Plain,
        Computed("premium", FieldType.Bool, "Catalogue.IsPremium", stored: true),
    ]);

    [Fact]
    public void Field_that_is_not_stored_has_no_column_and_stored_premium_is_nullable()
    {
        var actual = DdlTests.Render(new SqlServerProvider(null), ComputedProduct());
        AssertGolden("computed_product.sqlserver.sql", actual);
        Assert.Equal(
            "CREATE TABLE \"catalogue_product\" (\n" +
            "  \"id\" bigint IDENTITY(1,1) CONSTRAINT \"pk_catalogue_product\" PRIMARY KEY,\n" +
            "  \"deleted_at\" datetimeoffset(3),\n" +
            "  \"sku\" nvarchar(32) COLLATE Latin1_General_100_BIN2 NOT NULL,\n" +
            "  \"name\" nvarchar(200) COLLATE Latin1_General_100_BIN2 NOT NULL,\n" +
            "  \"price\" decimal(12,2) NOT NULL,\n" +
            "  \"premium\" bit\n" +
            ");\n\n" +
            "CREATE UNIQUE INDEX \"ux_catalogue_product_sku\" ON \"catalogue_product\" (\"sku\") WHERE \"deleted_at\" IS NULL;\n",
            actual);
    }

    [DbFact]
    public void The_stored_computed_column_is_nullable_on_a_real_database()
    {
        using var db = new TestDb();
        using var c = db.Open();
        Exec(c, DdlTests.Render(db.Provider, ComputedProduct()));
        Assert.Equal(true, Scalar(c, "SELECT is_nullable FROM sys.columns WHERE object_id = OBJECT_ID('catalogue_product') AND name = 'premium'"));
        Assert.Equal(0, Scalar(c, "SELECT COUNT(*) FROM sys.columns WHERE object_id = OBJECT_ID('catalogue_product') AND name = 'label'"));
    }

    [Fact]
    public void Adding_stored_premium_adds_a_nullable_column_and_fills_no_value()
    {
        var before = new EntityDef("catalogue", "Product", Plain);
        var old = ModelSnapshot.From([before]);
        var r = AlterDiff.Compare(old.Tables[0], ComputedProduct(), old);
        var alter = Assert.IsType<AlterTable>(r.Alter);
        Assert.Empty(r.Review);
        Assert.Equal(
            "-- Catalogue.Product: add premium\n" +
            "ALTER TABLE \"catalogue_product\" ADD \"premium\" bit NULL;\n" +
            "GO",
            new SqlServerProvider(null).Ddl.Render(alter));
    }
}
