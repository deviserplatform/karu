using System.Text.Json;
using Karu.Metamodel;

namespace Karu.Metamodel.Tests;

/// <summary>add-db-import design D11: <see cref="FieldDef.FixedLength"/> comes from the declared physical type.</summary>
public class FixedLengthTests
{
    static FieldDef Text(string? type) =>
        new("code", FieldType.String, "code", new Label("code", "Code"), mapped: true, physicalType: type);

    [Theory]
    [InlineData("char(8)")]
    [InlineData("CHARACTER(8)")]
    [InlineData(" character ( 8 ) ")]
    [InlineData("Char(10)")]
    [InlineData("nchar(4)")]
    [InlineData(" NCHAR ( 4 ) ")]
    public void Fixed_length_types_are_detected(string type) => Assert.True(Text(type).FixedLength);

    [Theory]
    [InlineData("character varying(8)")]
    [InlineData("varchar(8)")]
    [InlineData("nvarchar(8)")]
    [InlineData("nchar")]
    [InlineData("char")]
    [InlineData("bpchar")]
    [InlineData("text")]
    [InlineData("char(8")]
    [InlineData("char(x)")]
    [InlineData(null)]
    public void Other_types_are_not_fixed_length(string? type) => Assert.False(Text(type).FixedLength);

    [Fact]
    public void A_managed_field_is_not_fixed_length() =>
        Assert.False(new FieldDef("code", FieldType.String, "code", new Label("code", "Code")).FixedLength);

    [Fact]
    public void The_flag_is_not_part_of_the_field_JSON()
    {
        var json = JsonSerializer.Serialize(Text("char(8)"));
        Assert.DoesNotContain("FixedLength", json, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("PhysicalType", json);
    }
}
