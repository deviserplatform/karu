using Karu.Extensions.Sdk;
using static Karu.Extensions.Tests.TestSchemas;

namespace Karu.Extensions.Tests;

public class EntityRecordTests
{
    const string Tv = """
        {"id":7,"sku":"TV-55","name":"OLED","price":1299.00,"warrantyMonths":24,"active":true,
         "releasedOn":"2026-03-01","updatedAt":"2026-11-02T09:30:15.250Z","status":"Active",
         "brand":{"id":3,"display":"Lumina"},"premium":true}
        """;

    [Fact]
    public void ReadTypedValues()
    {
        var r = Record(Tv);
        Assert.Equal(1299.00m, r.Get<decimal>("price"));
        Assert.Equal("1299.00", r.Get<decimal>("price").ToString(System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(24, r.Get<int>("warrantyMonths"));
        Assert.Equal(24, r.Get<int?>("warrantyMonths"));
        Assert.Equal("TV-55", r.Get<string>("sku"));
        Assert.True(r.Get<bool>("active"));
        Assert.Equal(new DateOnly(2026, 3, 1), r.Get<DateOnly>("releasedOn"));
        var at = r.Get<DateTime>("updatedAt");
        Assert.Equal(new DateTime(2026, 11, 2, 9, 30, 15, 250, DateTimeKind.Utc), at);
        Assert.Equal(DateTimeKind.Utc, at.Kind);
        Assert.Equal("Active", r.Get<string>("status"));
        Assert.Equal(7L, r.Id);
        Assert.Equal(7L, r.Get<long>("id"));
        Assert.Equal("Catalogue.Product", r.Entity);
        Assert.False(r.IsNull("price"));
        Assert.True(r.Get<bool>("premium")); // a rule's record holds computed fields
    }

    [Fact]
    public void ReadAReference()
    {
        var brand = Record(Tv).Ref("brand");
        Assert.Equal(new RecordRef(3, "Lumina"), brand);
        Assert.Equal(3, brand!.Id);
        Assert.Equal("Lumina", brand.Display);
        Assert.Null(Record("""{"brand":null}""").Ref("brand"));
        Assert.Equal(brand, Record(Tv).Get<RecordRef>("brand"));
    }

    [Fact]
    public void MisspeltField()
    {
        var r = Record(Tv);
        var e = Assert.Throws<UnknownFieldException>(() => r.Get<decimal>("prise"));
        Assert.Equal($"Entity 'Catalogue.Product' has no field 'prise'. Did you mean 'price'? Known fields: {KnownFields}.", e.Message);
        Assert.Equal("price", e.Suggestion);
        Assert.Equal("Catalogue.Product", e.Entity);
        Assert.Equal("prise", e.Field);
        Assert.Equal(KnownFields.Split(", "), e.KnownFields);
        Assert.Throws<UnknownFieldException>(() => r.IsNull("prise"));
        Assert.Throws<UnknownFieldException>(() => r.Ref("brnd"));
    }

    [Fact]
    public void FarMisspellingHasNoSuggestion()
    {
        var e = Assert.Throws<UnknownFieldException>(() => Record(Tv).Get<string>("colour"));
        Assert.Equal($"Entity 'Catalogue.Product' has no field 'colour'. Known fields: {KnownFields}.", e.Message);
        Assert.Null(e.Suggestion);
    }

    [Fact]
    public void NullReadAsAValueType()
    {
        var r = Record("""{"id":null,"price":null}""");
        var e = Assert.Throws<FieldTypeException>(() => r.Get<decimal>("price"));
        Assert.Equal("Catalogue.Product.price is null; read it as Decimal? instead.", e.Message);
        Assert.Equal("price", e.Field);
        Assert.Null(r.Get<decimal?>("price"));
        Assert.True(r.IsNull("price"));
        Assert.Null(r.Id);
        Assert.True(r.IsNull("sku")); // a missing property is null
        Assert.Null(r.Get<string?>("sku"));
    }

    [Fact]
    public void WrongTypeNamesFieldTypeAndRequestedType()
    {
        var r = Record(Tv);
        Assert.Equal("Catalogue.Product.price is decimal; read it as Decimal, not as Int32.",
            Assert.Throws<FieldTypeException>(() => r.Get<int>("price")).Message);
        Assert.Equal("Catalogue.Product.warrantyMonths is int; read it as Int32, not as Decimal?.",
            Assert.Throws<FieldTypeException>(() => r.Get<decimal?>("warrantyMonths")).Message);
        Assert.Equal("Catalogue.Product.brand is ref; read it with Ref(\"brand\"), not as String.",
            Assert.Throws<FieldTypeException>(() => r.Get<string>("brand")).Message);
        Assert.Equal("Catalogue.Product.price is decimal; Ref() reads ref fields only, read it as Decimal.",
            Assert.Throws<FieldTypeException>(() => r.Ref("price")).Message);
    }

    [Fact]
    public void CalculationReadsAComputedField()
    {
        var r = Record("""{"id":7,"price":1299.00}""", forCalculation: true);
        Assert.True(r.ForCalculation);
        Assert.Equal(1299.00m, r.Get<decimal>("price"));
        var e = Assert.Throws<ComputedFieldException>(() => r.Get<bool?>("premium"));
        Assert.Equal("Catalogue.Product.premium is calculated; calculations cannot read it.", e.Message);
        Assert.Throws<ComputedFieldException>(() => r.IsNull("premium"));
        Assert.DoesNotContain("premium", r.ToJson().GetRawText());
        Record("""{"premium":null}""", forCalculation: true); // null is accepted and dropped
    }

    [Fact]
    public void CalculationInputMayNotHoldAComputedValue()
    {
        Assert.Equal("Catalogue.Product.premium is calculated; a calculation's input cannot hold it.",
            Assert.Throws<ComputedFieldException>(() => Record("""{"premium":true}""", forCalculation: true)).Message);
        Assert.Throws<ComputedFieldException>(() =>
            EntityRecord.Create(Product, new Dictionary<string, object?> { ["premium"] = true }, forCalculation: true));
    }

    [Fact]
    public void UnknownInputProperty()
    {
        var e = Assert.Throws<UnknownFieldException>(() => Record("""{"sku":"TV-55","colour":"red"}"""));
        Assert.StartsWith("Entity 'Catalogue.Product' has no field 'colour'.", e.Message);
    }

    [Fact]
    public void InputMustBeAnObjectWithoutDuplicates()
    {
        Assert.Equal("the input for 'Catalogue.Product' must be a JSON object, not Array",
            Assert.Throws<WireFormatException>(() => Record("[]")).Message);
        Assert.Equal("the input for 'Catalogue.Product' has property 'sku' twice",
            Assert.Throws<WireFormatException>(() => Record("""{"sku":"a","sku":"b"}""")).Message);
    }

    [Fact]
    public void WrongJsonKindNamesTheField()
    {
        Assert.Equal("Catalogue.Product.price: a decimal value must be a JSON number, not String \"1299.00\"",
            Assert.Throws<WireFormatException>(() => Record("""{"price":"1299.00"}""")).Message);
        Assert.Equal("Catalogue.Product.warrantyMonths: an int value must be a JSON integer, not Number 1.5",
            Assert.Throws<WireFormatException>(() => Record("""{"warrantyMonths":1.5}""")).Message);
    }

    [Fact]
    public void CreateToJsonFromJsonGivesEqualValues()
    {
        var values = new Dictionary<string, object?>
        {
            ["id"] = 7L, ["sku"] = "TV-55", ["name"] = "OLED", ["price"] = 3703703670370390.32m, ["warrantyMonths"] = 24,
            ["active"] = false, ["releasedOn"] = new DateOnly(2026, 3, 1),
            ["updatedAt"] = new DateTime(2026, 11, 2, 9, 30, 15, 250, DateTimeKind.Utc), ["status"] = "Draft",
            ["brand"] = new RecordRef(3, "Lumina"), ["premium"] = true,
        };
        var created = EntityRecord.Create(Product, values);
        var json = created.ToJson();
        Assert.Equal(
            """{"id":7,"sku":"TV-55","name":"OLED","price":3703703670370390.32,"warrantyMonths":24,"active":false,"releasedOn":"2026-03-01","updatedAt":"2026-11-02T09:30:15.250Z","status":"Draft","brand":{"id":3,"display":"Lumina"},"premium":true}""",
            json.GetRawText());
        var back = EntityRecord.FromJson(Product, json);
        Assert.Equal(7L, back.Id);
        Assert.Equal(values["sku"], back.Get<string>("sku"));
        Assert.Equal(values["price"], back.Get<decimal>("price"));
        Assert.Equal(values["warrantyMonths"], back.Get<int>("warrantyMonths"));
        Assert.Equal(values["active"], back.Get<bool>("active"));
        Assert.Equal(values["releasedOn"], back.Get<DateOnly>("releasedOn"));
        Assert.Equal(values["updatedAt"], back.Get<DateTime>("updatedAt"));
        Assert.Equal(values["status"], back.Get<string>("status"));
        Assert.Equal(values["brand"], back.Ref("brand"));
        Assert.Equal(values["premium"], back.Get<bool>("premium"));
        Assert.Equal(json.GetRawText(), back.ToJson().GetRawText());
    }

    [Fact]
    public void CreateLeavesUnsetFieldsNullAndConvertsWidening()
    {
        var r = EntityRecord.Create(Product, new Dictionary<string, object?> { ["price"] = 1500, ["id"] = 4 });
        Assert.Equal(1500m, r.Get<decimal>("price"));
        Assert.Equal(4L, r.Id);
        Assert.True(r.IsNull("name"));
        Assert.Equal("""{"id":4,"sku":null,"name":null,"price":1500,"warrantyMonths":null,"active":null,"releasedOn":null,"updatedAt":null,"status":null,"brand":null,"premium":null}""",
            r.ToJson().GetRawText());
    }

    [Fact]
    public void CreateRejectsUnknownFieldsAndWrongTypes()
    {
        var unknown = Assert.Throws<UnknownFieldException>(() =>
            EntityRecord.Create(Product, new Dictionary<string, object?> { ["prise"] = 1m }));
        Assert.Equal($"Entity 'Catalogue.Product' has no field 'prise'. Did you mean 'price'? Known fields: {KnownFields}.", unknown.Message);
        Assert.Equal("Catalogue.Product.price is decimal; a String value cannot be stored in it.",
            Assert.Throws<FieldTypeException>(() => EntityRecord.Create(Product, new Dictionary<string, object?> { ["price"] = "1" })).Message);
    }

    [Fact]
    public void SchemaGuards()
    {
        Assert.Throws<ArgumentException>(() => new EntitySchema("X.Y", [new("a", FieldKind.Int), new("a", FieldKind.Int)]));
        Assert.Throws<ArgumentException>(() => new EntitySchema("X.Y", [new("a", FieldKind.Id), new("b", FieldKind.Id)]));
        Assert.Throws<ArgumentException>(() => new ContractSchema("X.C", ContractKind.Calculation, Product, null));
        Assert.Throws<ArgumentException>(() => new ContractSchema("X.R", ContractKind.Rule, Product, FieldKind.Bool));
        Assert.Throws<ArgumentException>(() => new ContractSchema("X.C", ContractKind.Calculation, Product, FieldKind.Ref));
        Assert.Null(new EntitySchema("X.Y", [new("a", FieldKind.Int)]).IdField);
        Assert.Null(EntityRecord.Create(new EntitySchema("X.Y", [new("a", FieldKind.Int)]), new Dictionary<string, object?>()).Id);
    }
}
