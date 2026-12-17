// The shared ValueFieldWriteBuilderTests asserts SQLite/PostgreSQL behaviour that SQL Server differs in and has no seam for it, so it is left out of
// this project (see the Compile Remove list in the csproj); this class runs every one of its tests with the SQL Server expectation.
using Karu.Metamodel;

namespace Karu.Data.SqlServer.Tests;

/// <summary>Write builders take value-field parts keyed by storage name (billing.city), add-children-and-value-objects
/// design D6: the pipeline expands a value field, and the builders see only scalar columns.</summary>
public class ValueFieldWriteBuilderTestsSpecific
{
    static EntityDef Customer()
    {
        static FieldDef Part(string n, bool required = false) =>
            new(n, FieldType.String, Naming.Column(n), Label.ForField("customers", "Address", n), required: required);
        var address = new ValueObjectDef("customers", "Address", [Part("line1", true), Part("city", true)]);
        var name = new FieldDef("name", FieldType.String, "name", Label.ForField("customers", "Customer", "name"));
        return new EntityDef("customers", "Customer",
            [name, FieldDef.ForValue("billing", Label.ForField("customers", "Customer", "billing"), address, required: true)]);
    }

    [Fact]
    public void Insert_and_update_write_part_columns()
    {
        var builder = Karu.Tests.Dialect.OfflineProvider().Writes;
        var insert = builder.Insert(Customer(), new Dictionary<string, object?>
        {
            ["name"] = "Acme", ["billing.line1"] = "1 Main", ["billing.city"] = "Berlin",
        });
        Assert.Equal("DECLARE @k TABLE (\"id\" bigint); INSERT INTO \"customers_customer\" (\"name\", \"billing_line1\", \"billing_city\") OUTPUT INSERTED.\"id\" INTO @k VALUES (@p0, @p1, @p2); SELECT \"id\" FROM @k;",
            insert.Sql);
        Assert.Equal("Berlin", insert.Parameters["p2"]);
        var update = builder.Update(Customer(), 4, new Dictionary<string, object?> { ["billing.city"] = "Hamburg" });
        Assert.StartsWith("UPDATE \"customers_customer\" SET \"billing_city\" = @p0", update.Sql);
        Assert.Throws<ArgumentException>(() => builder.Insert(Customer(), new Dictionary<string, object?> { ["billing.street"] = "x" }));
    }
}
