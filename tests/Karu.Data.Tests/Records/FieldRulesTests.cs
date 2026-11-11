using System.Text.Json;
using Karu.Data.Records;
using Karu.Metamodel;

namespace Karu.Data.Tests.Records;

public class FieldRulesTests
{
    private static FieldDef F(string name, FieldType type, bool required = true, bool unique = false, decimal? min = null,
        decimal? max = null, string[]? values = null, int precision = 12, int scale = 2) =>
        new(name, type, Naming.Column(name), Label.ForField("catalogue", "Product", name), required: required, unique: unique,
            min: min, max: max, enumValues: values, precision: precision, scale: scale);

    internal static EntityDef Product() => new("catalogue", "Product",
    [
        F("sku", FieldType.String, unique: true, max: 8),
        F("name", FieldType.String, min: 2),
        F("category", FieldType.Enum, values: ["Phones", "Audio"]),
        F("price", FieldType.Decimal, min: 0, max: 100000),
        F("warrantyMonths", FieldType.Int, required: false, min: 0, max: 120),
        F("active", FieldType.Bool, required: false),
        F("released", FieldType.Date, required: false),
        F("updated", FieldType.DateTime, required: false),
    ]);

    private static ValidationResult Run(string json) => FieldRules.Validate(Product(), JsonDocument.Parse(json).RootElement);

    private const string Valid = """{"sku":"A-1","name":"Phone","category":"Audio","price":"10.50"}""";

    private static string With(string extra) => Valid.TrimEnd('}') + "," + extra + "}";

    private static FieldError Single(ValidationResult r, string field)
    {
        Assert.False(r.IsValid);
        return Assert.Single(r.Errors, e => e.Field == field);
    }

    private static EntityDef WithBrand(bool required) => new("catalogue", "Product",
    [
        F("name", FieldType.String),
        new("brand", FieldType.Ref, Naming.ReferenceColumn("brand"), Label.ForField("catalogue", "Product", "brand"),
            required: required, target: new ReferenceTarget("Catalogue.Brand", "catalogue_brand")),
    ]);

    private static ValidationResult RunRef(string json, bool required = true) =>
        FieldRules.Validate(WithBrand(required), JsonDocument.Parse(json).RootElement);

    [Fact]
    public void Reference_accepts_a_json_integer_as_a_long()
    {
        var r = RunRef("""{"name":"Phone","brand":3}""");
        Assert.True(r.IsValid);
        Assert.Equal(3L, r.Values["brand"]);
    }

    [Theory]
    [InlineData("\"Lumina\"")]
    [InlineData("\"3\"")]
    [InlineData("3.5")]
    [InlineData("true")]
    [InlineData("{\"id\":3}")]
    public void Reference_that_is_not_an_integer_is_a_type_error(string value)
    {
        var e = Single(RunRef($$"""{"name":"Phone","brand":{{value}}}"""), "brand");
        Assert.Equal(new FieldError("brand", "type", "Brand must be the id of a record (a whole number)."), e);
    }

    [Fact]
    public void Reference_null_is_required_error_or_null_value()
    {
        Assert.Equal("required", Single(RunRef("""{"name":"Phone","brand":null}"""), "brand").Code);
        var optional = RunRef("""{"name":"Phone"}""", required: false);
        Assert.True(optional.IsValid);
        Assert.Null(optional.Values["brand"]);
    }

    [Fact]
    public void RecordJson_writes_a_reference_as_id_and_display_or_null()
    {
        var entity = WithBrand(false);
        var json = RecordJson.ToJson(entity, new Dictionary<string, object?> { ["id"] = 1L, ["name"] = "P", ["brand"] = new RefValue(3, "Lumina") });
        Assert.Equal("""{"id":1,"name":"P","brand":{"id":3,"display":"Lumina"}}""", JsonSerializer.Serialize(json));
        var none = RecordJson.ToJson(entity, new Dictionary<string, object?> { ["id"] = 2L, ["name"] = "Q", ["brand"] = null });
        Assert.Equal("""{"id":2,"name":"Q","brand":null}""", JsonSerializer.Serialize(none));
    }

    [Fact]
    public void Client_sent_deletedAt_is_readOnly()
    {
        var e = Single(Run(With("\"deletedAt\":\"2026-10-29T10:00:00Z\"")), "deletedAt");
        Assert.Equal("readOnly", e.Code);
    }

    [Fact]
    public void RecordJson_skips_deletedAt()
    {
        var record = new Dictionary<string, object?> { ["id"] = 1L, ["deletedAt"] = null, ["sku"] = "A-1" };
        var json = RecordJson.ToJson(Product(), record);
        Assert.DoesNotContain("deletedAt", json.Keys);
        Assert.Equal("id", json.Keys.First());
    }

    [Fact]
    public void Valid_input_gives_typed_values()
    {
        var r = Run(With("""
            "warrantyMonths":24,"active":true,"released":"2026-03-01","updated":"2026-03-01T10:00:00Z"
            """));
        Assert.True(r.IsValid);
        Assert.Equal(10.50m, r.Values["price"]);
        Assert.Equal(24, r.Values["warrantyMonths"]);
        Assert.Equal(new DateOnly(2026, 3, 1), r.Values["released"]);
        Assert.Equal(new DateTime(2026, 3, 1, 10, 0, 0, DateTimeKind.Utc), r.Values["updated"]);
        Assert.Equal(true, r.Values["active"]);
    }

    [Fact]
    public void Decimal_accepted_as_json_number_or_string()
    {
        Assert.Equal(12.5m, Run("""{"sku":"a","name":"nn","category":"Audio","price":12.5}""").Values["price"]);
        Assert.Equal(12.5m, Run("""{"sku":"a","name":"nn","category":"Audio","price":"12.5"}""").Values["price"]);
    }

    [Fact]
    public void Missing_required_field_has_label_message()
    {
        var r = Run("""{"sku":"a","category":"Audio","price":"1"}""");
        Assert.Equal(new FieldError("name", "required", "Name is required."), Single(r, "name"));
    }

    [Fact]
    public void Several_invalid_fields_report_one_error_each()
    {
        var r = Run("""{"price":"-1","category":"Toys","name":"nn"}""");
        Assert.Equal(3, r.Errors.Count);
        Assert.Equal("required", Single(r, "sku").Code);
        Assert.Equal("min", Single(r, "price").Code);
        Assert.Equal("enum", Single(r, "category").Code);
    }

    [Fact]
    public void Too_many_decimal_places_is_rejected_not_rounded()
    {
        var r = Run("""{"sku":"a","name":"nn","category":"Audio","price":"9.999"}""");
        var e = Single(r, "price");
        Assert.Equal("scale", e.Code);
        Assert.Contains("at most 2 decimal places", e.Message);
    }

    [Fact]
    public void Trailing_zeros_do_not_count_as_scale()
    {
        Assert.True(Run("""{"sku":"a","name":"nn","category":"Audio","price":"9.990"}""").IsValid);
    }

    [Fact]
    public void Too_many_integer_digits_is_a_precision_error()
    {
        var r = Run("""{"sku":"a","name":"nn","category":"Audio","price":"12345678901.00"}""");
        Assert.Equal("precision", Single(r, "price").Code);
    }

    [Fact]
    public void Decimal_above_max_is_max_error()
    {
        Assert.Equal("max", Single(Run("""{"sku":"a","name":"nn","category":"Audio","price":"100000.01"}"""), "price").Code);
    }

    [Fact]
    public void Unknown_field_is_rejected()
    {
        var e = Single(Run(With("\"colour\":\"red\"")), "colour");
        Assert.Equal("unknownField", e.Code);
        Assert.Contains("no field", e.Message);
    }

    [Fact]
    public void Client_sent_id_is_rejected()
    {
        Assert.Equal("readOnly", Single(Run(With("\"id\":5")), "id").Code);
    }

    [Fact]
    public void String_length_rules()
    {
        Assert.Equal("maxLength", Single(Run("""{"sku":"123456789","name":"nn","category":"Audio","price":"1"}"""), "sku").Code);
        Assert.Equal("minLength", Single(Run("""{"sku":"a","name":"n","category":"Audio","price":"1"}"""), "name").Code);
    }

    [Fact]
    public void Empty_required_string_is_required()
    {
        Assert.Equal("required", Single(Run("""{"sku":"","name":"nn","category":"Audio","price":"1"}"""), "sku").Code);
    }

    [Fact]
    public void Wrong_json_types_are_type_errors()
    {
        Assert.Equal("type", Single(Run("""{"sku":5,"name":"nn","category":"Audio","price":"1"}"""), "sku").Code);
        Assert.Equal("type", Single(Run(With("\"warrantyMonths\":1.5")), "warrantyMonths").Code);
        Assert.Equal("type", Single(Run(With("\"active\":\"yes\"")), "active").Code);
        Assert.Equal("type", Single(Run(With("\"released\":\"01/03/2026\"")), "released").Code);
        Assert.Equal("type", Single(Run("""{"sku":"a","name":"nn","category":"Audio","price":"abc"}"""), "price").Code);
        Assert.Equal("type", Single(Run("""{"sku":"a","name":"nn","category":"Audio","price":true}"""), "price").Code);
    }

    [Fact]
    public void Int_range_rules()
    {
        Assert.Equal("max", Single(Run(With("\"warrantyMonths\":121")), "warrantyMonths").Code);
        Assert.Equal("min", Single(Run(With("\"warrantyMonths\":-1")), "warrantyMonths").Code);
    }

    [Fact]
    public void Optional_null_is_allowed()
    {
        var r = Run(With("\"warrantyMonths\":null"));
        Assert.True(r.IsValid);
        Assert.Null(r.Values["warrantyMonths"]);
    }

    [Fact]
    public void Non_object_body_is_an_error_without_field()
    {
        var r = Run("[1]");
        Assert.Null(Assert.Single(r.Errors).Field);
    }

    [Fact]
    public void Json_formats()
    {
        var p = Product();
        Assert.Equal("1299.00", RecordJson.Format(p.Field("price")!, 1299m));
        Assert.Equal("2026-03-01", RecordJson.Format(p.Field("released")!, new DateOnly(2026, 3, 1)));
        Assert.Equal("2026-03-01T10:00:00.000Z", RecordJson.Format(p.Field("updated")!, new DateTime(2026, 3, 1, 10, 0, 0, DateTimeKind.Utc)));
        Assert.Equal(7L, RecordJson.Format(p.Id, 7L));
    }

    // ---- add-conditions-audit-row-filter D6: the keep set ------------------------------------------------------------

    private static ValidationResult RunKeeping(string json, params string[] keep) =>
        FieldRules.Validate(Product(), JsonDocument.Parse(json).RootElement, keep.ToHashSet(StringComparer.Ordinal));

    [Fact]
    public void Kept_field_left_out_gives_no_required_error_and_no_value()
    {
        var r = RunKeeping("""{"sku":"A-1","name":"Phone","category":"Audio"}""", "price");
        Assert.True(r.IsValid);
        Assert.DoesNotContain("price", r.Values.Keys);
    }

    [Fact]
    public void Kept_field_is_skipped_even_when_sent_invalid()
    {
        var r = RunKeeping("""{"sku":"A-1","name":"Phone","category":"Audio","price":"abc"}""", "price");
        Assert.True(r.IsValid);
        Assert.DoesNotContain("price", r.Values.Keys);
    }

    [Fact]
    public void Other_fields_are_still_validated_when_a_field_is_kept()
    {
        var r = RunKeeping("""{"sku":"A-1","name":"P","category":"Audio"}""", "price");
        Assert.Equal(["name"], r.Errors.Select(e => e.Field));
        Assert.Equal("A-1", r.Values["sku"]);
    }

    [Fact]
    public void Null_or_empty_keep_set_validates_every_field()
    {
        var body = JsonDocument.Parse("""{"sku":"A-1","name":"Phone","category":"Audio"}""").RootElement;
        Assert.Equal("price", Assert.Single(FieldRules.Validate(Product(), body).Errors).Field);
        Assert.Equal("price", Assert.Single(FieldRules.Validate(Product(), body, new HashSet<string>()).Errors).Field);
    }
}
