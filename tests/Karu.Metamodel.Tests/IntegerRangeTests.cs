using System.Text.Json;
using Karu.Metamodel;

namespace Karu.Metamodel.Tests;

/// <summary>add-sqlserver-existing-databases design D10: <see cref="FieldDef.IntegerRange"/> comes from the declared physical type.</summary>
public class IntegerRangeTests
{
    static FieldDef Number(string? type) =>
        new("count", FieldType.Int, "count", new Label("count", "Count"), mapped: true, physicalType: type);

    [Theory]
    [InlineData("tinyint", 0, 255)]
    [InlineData("TinyInt", 0, 255)]
    [InlineData(" tinyint ", 0, 255)]
    [InlineData("smallint", -32768, 32767)]
    [InlineData("int2", -32768, 32767)]
    [InlineData("integer", int.MinValue, int.MaxValue)]
    [InlineData("int", int.MinValue, int.MaxValue)]
    [InlineData("int4", int.MinValue, int.MaxValue)]
    [InlineData("bigint", long.MinValue, long.MaxValue)]
    [InlineData("numeric(10)", long.MinValue, long.MaxValue)]
    [InlineData(null, long.MinValue, long.MaxValue)]
    public void The_range_follows_the_physical_type(string? type, long min, long max) =>
        Assert.Equal((min, max), Number(type).IntegerRange);

    [Fact]
    public void A_managed_field_has_the_long_range() =>
        Assert.Equal((long.MinValue, long.MaxValue), new FieldDef("count", FieldType.Int, "count", new Label("count", "Count")).IntegerRange);

    [Fact]
    public void IntegerWidth_is_unchanged()
    {
        Assert.Equal(16, Number("smallint").IntegerWidth);
        Assert.Equal(32, Number("int").IntegerWidth);
        Assert.Equal(64, Number("tinyint").IntegerWidth);
        Assert.Equal(64, Number(null).IntegerWidth);
    }

    [Fact]
    public void The_range_is_not_part_of_the_field_JSON()
    {
        var json = JsonSerializer.Serialize(Number("tinyint"));
        Assert.DoesNotContain("IntegerRange", json, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("PhysicalType", json);
    }
}
