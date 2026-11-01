using System.Text.Json;
using Karu.Data.Records;
using Karu.Metamodel;

namespace Karu.Data.Tests.Records;

/// <summary>FieldRules.ValidateFields, the field-list core used for command input (design D7, D9).</summary>
public class ValidateFieldsTests
{
    private static FieldDef Input(string name, FieldType type, bool required = true, decimal? max = null) =>
        new(name, type, Naming.Column(name), Label.ForField("sales", "CancelOrder", name), required: required, max: max);

    private static readonly IReadOnlyList<FieldDef> Fields =
        [Input("reason", FieldType.String, max: 10), Input("note", FieldType.String, required: false)];

    private static ValidationResult Run(string json) =>
        FieldRules.ValidateFields(Fields, JsonDocument.Parse(json).RootElement, "Cancel order");

    [Fact]
    public void Valid_input_returns_typed_values_and_null_for_absent_optional_fields()
    {
        var r = Run("""{"reason":"Late"}""");
        Assert.True(r.IsValid, string.Join("; ", r.Errors));
        Assert.Equal("Late", r.Values["reason"]);
        Assert.True(r.Values.ContainsKey("note"));
        Assert.Null(r.Values["note"]);
    }

    [Fact]
    public void Required_input()
    {
        var r = Run("{}");
        var e = Assert.Single(r.Errors);
        Assert.Equal(new FieldError("reason", "required", $"{Fields[0].Label.Text} is required."), e);
    }

    [Fact]
    public void MaxLength_input()
    {
        var e = Assert.Single(Run("""{"reason":"Far too late"}""").Errors);
        Assert.Equal(("reason", "maxLength"), (e.Field, e.Code));
        Assert.Equal($"{Fields[0].Label.Text} must be at most 10 characters.", e.Message);
    }

    [Fact]
    public void Unknown_field_names_the_owner()
    {
        var e = Assert.Single(Run("""{"reason":"Late","id":3}""").Errors);
        Assert.Equal(new FieldError("id", "unknownField", "Cancel order has no field 'id'."), e);
    }

    [Fact]
    public void A_body_that_is_not_an_object_is_a_type_error()
    {
        var e = Assert.Single(Run("[]").Errors);
        Assert.Equal((null, "type"), (e.Field, e.Code));
    }

    [Fact]
    public void Validate_is_ValidateFields_over_the_entity_fields_and_label()
    {
        var product = FieldRulesTests.Product();
        foreach (var json in new[]
                 {
                     """{"sku":"A-1","name":"Phone","category":"Audio","price":"10.50"}""",
                     """{"id":1,"deletedAt":null,"sku":"TOO-LONG-SKU","nope":1}""",
                     "{}",
                 })
        {
            var body = JsonDocument.Parse(json).RootElement;
            var a = FieldRules.Validate(product, body);
            var b = FieldRules.ValidateFields(product.Fields, body, product.Label.Text);
            Assert.Equal(a.Errors, b.Errors);
            Assert.Equal(a.Values.OrderBy(kv => kv.Key), b.Values.OrderBy(kv => kv.Key));
        }
    }
}
