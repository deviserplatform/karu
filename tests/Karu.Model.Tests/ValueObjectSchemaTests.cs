using Karu.Model.Diagnostics;
using Karu.Model.Schema;
using Karu.Model.Yaml;

namespace Karu.Model.Tests;

/// <summary>The value-object keywords of the application schema (add-children-and-value-objects design D2).</summary>
public class ValueObjectSchemaTests
{
    internal const string Valid = """
        valueObjects:
          Address:
            fields:
              line1:      { type: string, required: true, max: 120 }
              line2:      { type: string, max: 120 }
              kind:       { type: enum, values: [Home, Office], default: Home }
              weight:     { type: decimal, precision: 8, scale: 3, min: 0 }
              postalCode: { type: string, required: true, max: 20, renamedFrom: zip }
        entities:
          Customer:
            fields:
              billing:  { value: Address, required: true, renamedFrom: invoice }
              shipping: { value: Customers.Address }
        """;

    internal static IReadOnlyList<Diagnostic> Check(string yaml)
    {
        var diagnostics = new List<Diagnostic>();
        var file = YamlTreeLoader.LoadText(yaml, "customers.app.yaml", diagnostics);
        diagnostics.AddRange(new SchemaCheck().Validate(file, SchemaCheck.App));
        return diagnostics;
    }

    const string PartKeys = "Allowed keys: type, required, min, max, values, precision, scale, default, renamedFrom";

    [Fact]
    public void Value_objects_and_value_fields_load() => Assert.Empty(Check(Valid));

    [Fact]
    public void Reference_inside_a_value_object_is_a_positioned_error_listing_the_allowed_keys()
    {
        var errors = Check(Valid.Replace("line2:      { type: string, max: 120 }", "owner: { ref: Customer }"));
        Assert.Equal(2, errors.Count);
        var d = Assert.Single(errors, e => e.Code == Codes.UnknownKey);
        Assert.Equal((5, 16), (d.Line, d.Col));
        Assert.Equal($"unknown key 'ref' in field 'owner' of value object 'Address'. {PartKeys}", d.Message);
        // A part has a type, so the field at 'owner' also reports the missing key.
        var missing = Assert.Single(errors, e => e.Code == Codes.MissingRequired);
        Assert.Equal((5, 7), (missing.Line, missing.Col));
        Assert.Equal("missing required key 'type' in field 'owner' of value object 'Address'", missing.Message);
    }

    [Theory]
    [InlineData("value: Address")]
    [InlineData("computed: Total")]
    [InlineData("stored: true")]
    [InlineData("unique: true")]
    public void Parts_are_scalar_fields_only(string key)
    {
        var d = Assert.Single(Check(Valid.Replace("{ type: string, max: 120 }", "{ type: string, " + key + " }")));
        Assert.Equal(Codes.UnknownKey, d.Code);
        Assert.EndsWith(PartKeys, d.Message);
        Assert.StartsWith($"unknown key '{key[..key.IndexOf(':')]}' in field 'line2' of value object 'Address'.", d.Message);
    }

    [Fact]
    public void Value_object_needs_fields_and_a_part_needs_a_type()
    {
        Assert.Contains(Check("valueObjects: { Address: {} }"), d => d.Code == Codes.MissingRequired);
        Assert.Contains(Check("valueObjects: { Address: { fields: {} } }"), d => d.Code == Codes.OutOfRange);
        Assert.Contains(Check("valueObjects: { Address: { fields: { city: { required: true } } } }"), d => d.Code == Codes.MissingRequired);
        Assert.Contains(Check("valueObjects: { Address: { fields: { city: { type: text } } } }"), d => d.Code == Codes.NotAllowedValue);
        Assert.Contains(Check("valueObjects: { Address: { fields: { city: { type: string } }, label: Address } }"), d => d.Code == Codes.UnknownKey);
    }

    [Theory]
    [InlineData("billing: { value: address }")]
    [InlineData("billing: { value: Customers.Address.City }")]
    [InlineData("billing: { value: 3 }")]
    public void A_value_names_a_value_object(string field) =>
        Assert.NotEmpty(Check($"entities: {{ Customer: {{ fields: {{ {field} }} }} }}"));
}
