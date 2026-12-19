using System.Text.Json;
using Karu.Data.Records;
using Karu.Metamodel;

namespace Karu.Data.Tests;

/// <summary>add-sqlserver-existing-databases 1.4: <see cref="FieldRules"/> checks integer and reference values against
/// <see cref="FieldDef.IntegerRange"/> (spec storage-mapping "Tinyint reference out of range").</summary>
public class IntegerRangeRuleTests
{
    static FieldDef Int(string? type) =>
        new("count", FieldType.Int, "count", Label.ForField("sales", "Order", "count"), mapped: true, physicalType: type);

    static FieldDef Region(string? type) =>
        new("region", FieldType.Ref, "region_id", Label.ForField("sales", "Order", "region"), mapped: true, physicalType: type,
            target: new ReferenceTarget("Sales.Region", "regions"));

    static ValidationResult Run(FieldDef field, long value) =>
        FieldRules.ValidateFields([field], JsonDocument.Parse($"{{\"{field.Name}\":{value}}}").RootElement, "Order");

    [Theory]
    [InlineData(256)]
    [InlineData(-1)]
    public void A_tinyint_reference_refuses_values_outside_0_to_255(long value)
    {
        var error = Assert.Single(Run(Region("tinyint"), value).Errors);
        Assert.Equal(("region", "outOfRange", "Region must be between 0 and 255."), (error.Field, error.Code, error.Message));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(255)]
    public void A_tinyint_reference_accepts_0_and_255(long value)
    {
        var result = Run(Region("tinyint"), value);
        Assert.Empty(result.Errors);
        Assert.Equal(value, result.Values["region"]);
    }

    [Theory]
    [InlineData(256, false)]
    [InlineData(-1, false)]
    [InlineData(0, true)]
    [InlineData(255, true)]
    public void A_tinyint_integer_field_follows_the_same_range(long value, bool accepted)
    {
        var errors = Run(Int("tinyint"), value).Errors;
        if (accepted) Assert.Empty(errors);
        else Assert.Equal(("count", "outOfRange"), (Assert.Single(errors).Field, errors[0].Code));
    }

    [Theory]
    [InlineData("smallint", 32767, true)]
    [InlineData("smallint", -32768, true)]
    [InlineData("smallint", 32768, false)]
    [InlineData("smallint", -32769, false)]
    [InlineData("int2", 32768, false)]
    [InlineData("integer", int.MaxValue, true)]
    [InlineData("int", int.MinValue, true)]
    [InlineData("int4", int.MaxValue, true)]
    [InlineData(null, int.MaxValue, true)]
    public void The_smallint_and_integer_ranges_are_unchanged(string? type, long value, bool accepted)
    {
        var errors = Run(Int(type), value).Errors;
        if (accepted) Assert.Empty(errors);
        else
        {
            var error = Assert.Single(errors);
            Assert.Equal("outOfRange", error.Code);
            Assert.Equal("Count must be between -32768 and 32767.", error.Message);
        }
    }

    [Fact]
    public void A_smallint_reference_keeps_its_range()
    {
        Assert.Empty(Run(Region("smallint"), 32767).Errors);
        Assert.Equal("outOfRange", Assert.Single(Run(Region("smallint"), 32768).Errors).Code);
    }

    [Fact]
    public void A_reference_without_a_declared_type_is_never_refused_here() =>
        Assert.Empty(Run(Region(null), long.MaxValue).Errors);
}
