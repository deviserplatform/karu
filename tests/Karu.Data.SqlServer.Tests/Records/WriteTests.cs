using System.Data.Common;
using Dapper;
using Karu.Data.Records;
using Karu.Metamodel;
using static Karu.Data.SqlServer.Tests.TestSupport;

namespace Karu.Data.SqlServer.Tests.Records;

/// <summary>sqlserver-dialect "SQL Server insert returns the key" and "identifiers quoted, values parameterised", through the record
/// service on a real database (design D8).</summary>
public class WriteTests
{
    private static readonly EntityDef Brand = G5Models.Brand();
    private static readonly EntityDef Product = G5Models.Product();

    private static RecordService Setup(TestDb db)
    {
        using (var c = db.Open()) G5Models.CreateTables(db.Provider, c, Brand, Product);
        return new RecordService(db.Provider, G5Models.Model(Brand, Product));
    }

    private static long NewBrand(RecordService service, string name)
    {
        var created = service.Create(Brand, G5Models.Body(("name", name)));
        Assert.True(created.IsValid, string.Join("; ", created.Errors));
        return Assert.IsType<long>(created.Record!["id"]);
    }

    private static CreateResult NewProduct(RecordService service, long brand, string sku, string name = "TV") =>
        service.Create(Product, G5Models.Body(("sku", sku), ("name", name), ("brand", brand), ("price", "10.50")));

    [DbFact]
    public void Two_inserts_give_distinct_increasing_ids()
    {
        using var db = new TestDb();
        var service = Setup(db);
        var brand = NewBrand(service, "Acme");
        var first = NewProduct(service, brand, "A-1");
        var second = NewProduct(service, brand, "A-2");
        Assert.True(first.IsValid && second.IsValid);
        var a = Assert.IsType<long>(first.Record!["id"]);
        var b = Assert.IsType<long>(second.Record!["id"]);
        Assert.True(b > a, $"{b} should be greater than {a}");
        Assert.Equal("A-1", service.Get(Product, a)!["sku"]);
        Assert.Equal("A-2", service.Get(Product, b)!["sku"]);
    }

    [DbFact]
    public void A_table_with_an_enabled_trigger_still_returns_the_new_key()
    {
        using var db = new TestDb();
        var service = Setup(db);
        using (var c = db.Open())
        {
            Exec(c, "CREATE TABLE brand_log (id bigint IDENTITY(1,1) PRIMARY KEY, brand_name nvarchar(100) NOT NULL)");
            Exec(c, "CREATE TRIGGER trg_brand_log ON catalogue_brand AFTER INSERT AS INSERT INTO brand_log (brand_name) SELECT name FROM inserted");
            // The reason the insert goes through a table variable: plain OUTPUT is refused on a table with a trigger (error 334).
            var plain = Assert.ThrowsAny<DbException>(() => Exec(c, "INSERT INTO catalogue_brand (name) OUTPUT INSERTED.id VALUES (N'Plain')"));
            Assert.Contains("OUTPUT", plain.Message);
            Assert.Equal(0, Scalar(c, "SELECT COUNT(*) FROM catalogue_brand"));
        }

        var id = NewBrand(service, "Acme");
        Assert.True(id > 0);
        Assert.Equal("Acme", service.Get(Brand, id)!["name"]);
        using var check = db.Open();
        Assert.Equal("Acme", Scalar(check, "SELECT brand_name FROM brand_log"));
        Assert.Equal(1, Scalar(check, "SELECT COUNT(*) FROM brand_log"));
    }

    [DbFact]
    public void A_hostile_value_is_stored_as_text_and_the_table_survives()
    {
        using var db = new TestDb();
        var service = Setup(db);
        const string hostile = "x'); DROP TABLE catalogue_product; --";
        var brand = NewBrand(service, "Acme");
        var created = NewProduct(service, brand, "A-1", hostile);
        Assert.True(created.IsValid, string.Join("; ", created.Errors));
        var id = (long)created.Record!["id"]!;
        Assert.Equal(hostile, service.Get(Product, id)!["name"]);
        using var c = db.Open();
        Assert.Equal(hostile, Scalar(c, "SELECT name FROM catalogue_product"));
        Assert.Equal(1, Scalar(c, "SELECT COUNT(*) FROM sys.tables WHERE name = 'catalogue_product'"));
    }

    [DbFact]
    public void Update_and_soft_delete_report_the_row_count()
    {
        using var db = new TestDb();
        var service = Setup(db);
        var brand = NewBrand(service, "Acme");
        var id = (long)NewProduct(service, brand, "A-1").Record!["id"]!;
        var updated = service.Update(Product, id, G5Models.Body(("sku", "A-1"), ("name", "Renamed"), ("brand", brand), ("price", "11.00")));
        Assert.True(updated.IsValid, string.Join("; ", updated.Errors));
        Assert.Equal("Renamed", service.Get(Product, id)!["name"]);
        Assert.True(service.Delete(Product, id).IsDeleted);
        Assert.Null(service.Get(Product, id));
        Assert.Equal(DeleteStatus.Missing, service.Delete(Product, id).Status);
        Assert.True(service.Update(Product, id, G5Models.Body(("sku", "A-1"), ("name", "Gone"), ("brand", brand), ("price", "1"))).NotFound);
        using var c = db.Open();
        Assert.NotNull(Scalar(c, "SELECT deleted_at FROM catalogue_product WHERE id = " + id));
    }

    [DbFact]
    public void Insert_without_columns_uses_default_values_and_returns_the_key()
    {
        using var db = new TestDb();
        using var c = db.Open();
        var entity = new EntityDef("catalogue", "Marker", []);
        G5Models.CreateTables(db.Provider, c, entity);
        var sql = db.Provider.Writes.Insert(entity, new Dictionary<string, object?>());
        var first = c.ExecuteScalar<long>(sql.Sql);
        var second = c.ExecuteScalar<long>(sql.Sql);
        Assert.True(second > first);
    }
}
