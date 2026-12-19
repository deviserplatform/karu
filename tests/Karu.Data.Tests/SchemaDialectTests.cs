using Karu.Data.Schema;

namespace Karu.Data.Tests;

public class SchemaDialectTests
{
    [Fact]
    public void For_finds_each_dialect_by_name_ignoring_case()
    {
        Assert.Same(SchemaDialect.Sqlite, SchemaDialect.For("sqlite"));
        Assert.Same(SchemaDialect.PostgreSql, SchemaDialect.For("postgresql"));
        Assert.Same(SchemaDialect.SqlServer, SchemaDialect.For("SqlServer"));
    }

    [Theory]
    [InlineData("oracle")]
    [InlineData("")]
    public void For_throws_for_an_unknown_name(string name)
    {
        var e = Assert.Throws<ArgumentException>(() => SchemaDialect.For(name));
        Assert.StartsWith($"Unknown dialect '{name}'.", e.Message);
    }

    [Fact]
    public void Sqlite_row_is_todays_values()
    {
        var d = SchemaDialect.For("sqlite");
        Assert.Equal("sqlite", d.Name);
        Assert.Same(StringComparer.OrdinalIgnoreCase, d.Names);
        Assert.False(d.HasSchemas);
        Assert.False(d.StrictFamilies);
        Assert.Equal("text", d.UuidColumn);
        Assert.Empty(d.NoZoneTypes);
        Assert.False(d.DeclaresKeyTypes);
        Assert.Equal(["char", "character"], d.FixedText);
        Assert.Empty(d.Aliases);
        Assert.False(d.Sequences);
    }

    [Fact]
    public void Postgresql_row_is_todays_values()
    {
        var d = SchemaDialect.For("postgresql");
        Assert.Equal("postgresql", d.Name);
        Assert.Same(StringComparer.Ordinal, d.Names);
        Assert.True(d.HasSchemas);
        Assert.True(d.StrictFamilies);
        Assert.Equal("uuid", d.UuidColumn);
        Assert.Equal(new Dictionary<string, string> { ["timestamp without time zone"] = "timestamp" }, d.NoZoneTypes);
        Assert.True(d.DeclaresKeyTypes);
        Assert.Equal(["char", "character"], d.FixedText);
        // The map of MappedSchemaCheck.Aliases, entry for entry.
        Assert.Equal(new Dictionary<string, string>
        {
            ["int"] = "integer", ["int4"] = "integer", ["int8"] = "bigint", ["int2"] = "smallint",
            ["varchar"] = "charactervarying", ["char"] = "character", ["bpchar"] = "character",
            ["timestamp"] = "timestampwithouttimezone", ["timestamptz"] = "timestampwithtimezone",
            ["time"] = "timewithouttimezone", ["timetz"] = "timewithtimezone",
            ["bool"] = "boolean", ["decimal"] = "numeric", ["float8"] = "doubleprecision", ["float4"] = "real",
        }, d.Aliases);
        Assert.True(d.Sequences);
    }

    [Fact]
    public void Sqlserver_row_has_the_design_values()
    {
        var d = SchemaDialect.For("sqlserver");
        Assert.Equal("sqlserver", d.Name);
        Assert.Same(StringComparer.OrdinalIgnoreCase, d.Names);
        Assert.True(d.HasSchemas);
        Assert.True(d.StrictFamilies);
        Assert.Equal("uniqueidentifier", d.UuidColumn);
        Assert.Equal(new Dictionary<string, string> { ["datetime"] = "datetime", ["datetime2"] = "datetime2", ["smalldatetime"] = "smalldatetime" }, d.NoZoneTypes);
        Assert.True(d.DeclaresKeyTypes);
        Assert.Equal(["char", "nchar"], d.FixedText);
        Assert.Equal(new Dictionary<string, string> { ["integer"] = "int", ["numeric"] = "decimal", ["timestamp"] = "rowversion", ["doubleprecision"] = "float" }, d.Aliases);
        Assert.True(d.Sequences);
    }
}
