using Karu.Data.Schema;
using Karu.Data.Sqlite;
using static Karu.Data.Sqlite.Tests.TestSupport;

namespace Karu.Data.Sqlite.Tests;

public class DdlTests
{
    private static string RenderProduct(SqliteProvider p) =>
        string.Join("\n\n", SchemaOperation.ForNewEntity(Product()).Select(p.Ddl.Render)) + "\n";

    [Fact]
    public void Create_product_matches_golden_byte_for_byte()
    {
        using var db = new TempDb();
        var actual = RenderProduct(db.Provider);
        var path = Path.Combine(GoldenDir, "create_product.sqlite.sql");
        if (Environment.GetEnvironmentVariable("KARU_UPDATE_GOLDEN") == "1") File.WriteAllText(path, actual, new System.Text.UTF8Encoding(false));
        Assert.Equal(File.ReadAllBytes(path), System.Text.Encoding.UTF8.GetBytes(actual));
    }

    [Fact]
    public void Ddl_executes_on_a_temp_database_and_unique_index_is_enforced()
    {
        using var db = new TempDb();
        using var c = db.Open();
        Exec(c, RenderProduct(db.Provider));
        Assert.Equal(1L, Scalar(c, "SELECT COUNT(*) FROM sqlite_master WHERE type='index' AND name='ux_catalogue_product_sku'"));
        const string insert = "INSERT INTO catalogue_product (sku,name,brand,category,price,warranty_months) VALUES ('A','n','b','Audio',1.5,12)";
        Exec(c, insert);
        Assert.ThrowsAny<System.Data.Common.DbException>(() => Exec(c, insert));
    }

    [Fact]
    public void Optional_fields_are_nullable()
    {
        var f = Field("note", Karu.Metamodel.FieldType.String, required: false);
        Assert.Equal("TEXT", new SqliteTypeMapper().ColumnType(f));
    }
}
