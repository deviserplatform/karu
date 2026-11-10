using System.Text.Json;
using Karu.Data.Query;
using Karu.Data.Records;
using Karu.Metamodel;

namespace Karu.Data.Tests.Records;

/// <summary>Value fields in field rules, record JSON and the by-id select (add-children-and-value-objects D5, D6).</summary>
public class ValueFieldTests
{
    private static FieldDef Part(string vo, string n, FieldType type = FieldType.String, bool required = false, decimal? max = null,
        string[]? values = null, int precision = 12, int scale = 2) =>
        new(n, type, Naming.Column(n), Label.ForField("customers", vo, n), required: required, max: max, enumValues: values,
            precision: precision, scale: scale);

    private static EntityDef Customer(bool billingRequired = true)
    {
        var address = new ValueObjectDef("customers", "Address",
            [Part("Address", "line1", required: true, max: 5), Part("Address", "city", required: true), Part("Address", "line2")]);
        var delivery = new ValueObjectDef("customers", "Delivery",
            [Part("Delivery", "window", FieldType.Enum, values: ["Morning", "Afternoon"]), Part("Delivery", "fee", FieldType.Decimal, precision: 8, scale: 2),
             Part("Delivery", "since", FieldType.Date)]);
        var name = new FieldDef("name", FieldType.String, "name", Label.ForField("customers", "Customer", "name"), required: true);
        return new EntityDef("customers", "Customer",
        [
            name,
            FieldDef.ForValue("billing", Label.ForField("customers", "Customer", "billing"), address, required: billingRequired),
            FieldDef.ForValue("shipping", Label.ForField("customers", "Customer", "shipping"), delivery),
        ]);
    }

    private static ValidationResult Run(string json, EntityDef? entity = null) =>
        FieldRules.Validate(entity ?? Customer(), JsonDocument.Parse(json).RootElement);

    private const string Ok = """{"name":"A","billing":{"line1":"Main","city":"Berlin"}}""";

    private static (string?, string)[] Codes(ValidationResult r) => r.Errors.Select(e => (e.Field, e.Code)).ToArray();

    [Fact]
    public void Valid_object_yields_a_typed_value_record_with_every_part_in_declaration_order()
    {
        var r = Run("""{"name":"A","billing":{"city":"Berlin","line1":"Main"},"shipping":{"window":"Morning","fee":"3.5","since":"2026-03-01"}}""");
        Assert.True(r.IsValid);
        var billing = Assert.IsType<ValueRecord>(r.Values["billing"]);
        Assert.Equal(["line1", "city", "line2"], billing.Keys);
        Assert.Equal("Main", billing["line1"]);
        Assert.Null(billing["line2"]);
        var shipping = Assert.IsType<ValueRecord>(r.Values["shipping"]);
        Assert.Equal(3.5m, shipping["fee"]);
        Assert.Equal(new DateOnly(2026, 3, 1), shipping["since"]);
    }

    [Fact]
    public void Optional_value_field_absent_null_or_all_null_is_null()
    {
        foreach (var body in new[] { Ok, """{"name":"A","billing":{"line1":"Main","city":"B"},"shipping":null}""",
                     """{"name":"A","billing":{"line1":"Main","city":"B"},"shipping":{"window":null,"fee":null}}""" })
        {
            var r = Run(body);
            Assert.True(r.IsValid);
            Assert.Null(r.Values["shipping"]);
        }
    }

    [Fact]
    public void Missing_part_is_required_at_field_dot_part()
    {
        var r = Run("""{"name":"A","billing":{"line1":"Main"}}""");
        Assert.Equal([("billing.city", "required")], Codes(r));
        Assert.Equal("City is required.", r.Errors[0].Message);
    }

    [Fact]
    public void Required_value_field_missing_or_null_is_required_at_the_field()
    {
        Assert.Equal([("billing", "required")], Codes(Run("""{"name":"A"}""")));
        Assert.Equal([("billing", "required")], Codes(Run("""{"name":"A","billing":null}""")));
    }

    [Fact]
    public void Part_of_an_optional_value_field_is_not_required_when_the_field_is_optional()
    {
        var r = Run("""{"name":"A","billing":{"line1":"Main"}}""", Customer(billingRequired: false));
        Assert.True(r.IsValid);
    }

    [Fact]
    public void Non_object_is_a_type_error_at_the_field()
    {
        foreach (var body in new[] { """{"name":"A","billing":"Main"}""", """{"name":"A","billing":[1]}""", """{"name":"A","billing":5}""" })
        {
            var r = Run(body);
            Assert.Equal([("billing", "type")], Codes(r));
            Assert.Equal("Billing must be an object of Address fields.", r.Errors[0].Message);
        }
    }

    [Fact]
    public void Unknown_part_key_is_unknownField_at_field_dot_key()
    {
        var r = Run("""{"name":"A","billing":{"line1":"Main","city":"B","zip":"1"}}""");
        Assert.Equal([("billing.zip", "unknownField")], Codes(r));
        Assert.Equal("Address has no field 'zip'.", r.Errors[0].Message);
    }

    [Fact]
    public void Part_rules_apply_and_name_the_path()
    {
        var r = Run("""{"name":"A","billing":{"line1":"Too long","city":"B"},"shipping":{"window":"Night","fee":"1.234","since":"01.03.2026"}}""");
        Assert.Equal([("billing.line1", "maxLength"), ("shipping.window", "enum"), ("shipping.fee", "scale"), ("shipping.since", "type")], Codes(r));
        Assert.Equal("Line1 must be at most 5 characters.", r.Errors[0].Message);
    }

    [Fact]
    public void Record_json_writes_nested_objects_in_part_format_and_null_for_an_empty_field()
    {
        var entity = Customer();
        var record = new Karu.Data.Records.Record
        {
            ["id"] = 1L, ["name"] = "A",
            ["billing"] = new ValueRecord([new("line1", "Main"), new("city", "Berlin"), new("line2", null)]),
            ["shipping"] = null,
        };
        var json = RecordJson.ToJson(entity, record);
        Assert.Equal(["id", "name", "billing", "shipping"], json.Keys);
        Assert.Equal("""{"line1":"Main","city":"Berlin","line2":null}""", JsonSerializer.Serialize(json["billing"]));
        Assert.Null(json["shipping"]);

        record["shipping"] = new ValueRecord([new("window", "Morning"), new("fee", 3.5m), new("since", new DateOnly(2026, 3, 1))]);
        Assert.Equal("""{"window":"Morning","fee":"3.50","since":"2026-03-01"}""", JsonSerializer.Serialize(RecordJson.ToJson(entity, record)["shipping"]));
    }

    [Fact]
    public void By_id_select_has_one_aliased_column_per_part_and_none_for_the_value_field()
    {
        var entity = Customer();
        var paths = QueryResolver.ById(entity, 1).Select.Select(s => s.Path).ToList();
        Assert.Equal(["id", "name", "billing.line1", "billing.city", "billing.line2", "shipping.window", "shipping.fee", "shipping.since"], paths);
    }

    [Fact]
    public void Entity_without_value_fields_keeps_its_select_and_json_keys()
    {
        var product = FieldRulesTests.Product();
        Assert.DoesNotContain(QueryResolver.ById(product, 1).Select, s => s.Path.Contains('.'));
    }
}
