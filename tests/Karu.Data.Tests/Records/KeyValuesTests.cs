using System.Text.Json;
using Karu.Data.Records;
using Karu.Extensions.Sdk;
using Karu.Metamodel;

namespace Karu.Data.Tests.Records;

/// <summary>add-record-keys 6.1: <see cref="KeyValues"/> (design D8), the JSON form of ids and references in
/// <see cref="RecordJson"/>, and reference values in <see cref="FieldRules"/>.</summary>
public class KeyValuesTests
{
    private const string Uuid = "3f2a9c1e-8d4b-4e6a-9b1c-5d7e0a2f4c68";

    private static KeyDef Key(KeyType type) =>
        new([FieldDef.ForDeclaredId(type, false, null)], KeySource.Declared, type, false, KeyGeneration.Default, null);

    private static JsonElement Json(string text) => JsonDocument.Parse(text).RootElement;

    private static FieldDef Ref(KeyType type) =>
        new("shipper", FieldType.Ref, "shipper_id", Label.ForField("sales", "Territory", "shipper"),
            target: new ReferenceTarget("Sales.Shipper", "shippers", KeyType: type));

    [Theory]
    [InlineData(KeyType.Int, RecordKeyPartType.Integer)]
    [InlineData(KeyType.Uuid, RecordKeyPartType.Uuid)]
    [InlineData(KeyType.String, RecordKeyPartType.String)]
    public void Key_types_map_to_key_part_types(KeyType type, RecordKeyPartType expected) =>
        Assert.Equal(expected, KeyValues.PartType(type));

    [Fact]
    public void KeyOf_builds_a_key_from_the_raw_value_of_each_type()
    {
        Assert.Equal(RecordKey.Of(7L), KeyValues.KeyOf(Key(KeyType.Int), 7L));
        Assert.Equal(RecordKey.Of(7L), KeyValues.KeyOf(Key(KeyType.Int), 7));
        Assert.Equal(RecordKey.Of(Guid.Parse(Uuid)), KeyValues.KeyOf(Key(KeyType.Uuid), Uuid));
        Assert.Equal(RecordKey.Of(Guid.Parse(Uuid)), KeyValues.KeyOf(Key(KeyType.Uuid), Guid.Parse(Uuid)));
        Assert.Equal(RecordKey.Of("EU/WEST,2"), KeyValues.KeyOf(Key(KeyType.String), "EU/WEST,2"));
    }

    [Fact]
    public void KeyOf_refuses_a_raw_value_of_another_type()
    {
        Assert.Throws<ArgumentException>(() => KeyValues.KeyOf(Key(KeyType.Int), Uuid));
        Assert.Throws<ArgumentException>(() => KeyValues.KeyOf(Key(KeyType.Uuid), 7L));
        Assert.Throws<ArgumentException>(() => KeyValues.KeyOf(Key(KeyType.Uuid), Uuid.ToUpperInvariant()));
        Assert.Throws<ArgumentException>(() => KeyValues.KeyOf(Key(KeyType.String), ""));
        Assert.Throws<ArgumentException>(() => KeyValues.KeyOf(Key(KeyType.String), 7L));
        Assert.Throws<ArgumentOutOfRangeException>(() => KeyValues.KeyOf(Key(KeyType.Int), 0L));
    }

    [Fact]
    public void Raw_gives_a_long_for_an_int_key_and_the_text_otherwise()
    {
        Assert.Equal(7L, KeyValues.Raw(Key(KeyType.Int), RecordKey.Of(7L)));
        Assert.Equal(Uuid, KeyValues.Raw(Key(KeyType.Uuid), RecordKey.Of(Guid.Parse(Uuid))));
        Assert.Equal("EU/WEST", KeyValues.Raw(Key(KeyType.String), RecordKey.Of("EU/WEST")));
    }

    [Fact]
    public void Raw_refuses_a_key_of_another_type()
    {
        var e = Assert.Throws<InvalidCastException>(() => KeyValues.Raw(Key(KeyType.Int), RecordKey.Of(Guid.Parse(Uuid))));
        Assert.Contains(Uuid, e.Message);
        Assert.Throws<InvalidCastException>(() => KeyValues.Raw(Key(KeyType.Uuid), RecordKey.Of("x")));
    }

    [Theory]
    [InlineData("7", KeyType.Int, true)]
    [InlineData("9223372036854775807", KeyType.Int, true)]
    [InlineData("0", KeyType.Int, false)]
    [InlineData("-1", KeyType.Int, false)]
    [InlineData("1.5", KeyType.Int, false)]
    [InlineData("1.0", KeyType.Int, false)]
    [InlineData("1e2", KeyType.Int, false)]
    [InlineData("\"7\"", KeyType.Int, false)]
    [InlineData("\"3f2a9c1e-8d4b-4e6a-9b1c-5d7e0a2f4c68\"", KeyType.Uuid, true)]
    [InlineData("\"3F2A9C1E-8D4B-4E6A-9B1C-5D7E0A2F4C68\"", KeyType.Uuid, false)]
    [InlineData("\"3f2a9c1e8d4b4e6a9b1c5d7e0a2f4c68\"", KeyType.Uuid, false)]
    [InlineData("5", KeyType.Uuid, false)]
    [InlineData("\"EU/WEST\"", KeyType.String, true)]
    [InlineData("\" EU\"", KeyType.String, true)]
    [InlineData("\"\"", KeyType.String, false)]
    [InlineData("5", KeyType.String, false)]
    [InlineData("null", KeyType.String, false)]
    [InlineData("true", KeyType.Int, false)]
    [InlineData("{}", KeyType.Uuid, false)]
    public void TryRead_applies_the_json_rule(string json, KeyType type, bool ok)
    {
        Assert.Equal(ok, KeyValues.TryRead(Json(json), Key(type), out var key));
        Assert.Equal(ok, key is not null);
        if (ok) Assert.Equal(json.Trim('"'), key!.Text);
    }

    [Fact]
    public void TryRead_by_key_type_matches_the_key_definition()
    {
        Assert.True(KeyValues.TryRead(Json("12"), KeyType.Int, out var key));
        Assert.Equal(RecordKey.Of(12L), key);
        Assert.False(KeyValues.TryRead(Json("\"12\""), KeyType.Int, out _));
    }

    [Fact]
    public void KeyTypeOf_reads_ids_and_references()
    {
        Assert.Equal(KeyType.Uuid, KeyValues.KeyTypeOf(FieldDef.ForDeclaredId(KeyType.Uuid, false, null)));
        Assert.Equal(KeyType.String, KeyValues.KeyTypeOf(Ref(KeyType.String)));
        Assert.Equal(KeyType.Int, KeyValues.KeyTypeOf(FieldDef.PlatformId));
        Assert.Null(KeyValues.KeyTypeOf(new FieldDef("n", FieldType.Int, "n", Label.ForField("a", "B", "n"))));
    }

    // 6.1: "Integer id stays a number", "String id", "Uuid id as string".
    [Fact]
    public void RecordJson_writes_an_int_id_as_a_number_and_uuid_and_string_ids_as_strings()
    {
        Assert.Equal(7L, RecordJson.Format(FieldDef.PlatformId, 7L));
        Assert.Equal(Uuid, RecordJson.Format(FieldDef.ForDeclaredId(KeyType.Uuid, false, null), Uuid));
        Assert.Equal("EU/WEST", RecordJson.Format(FieldDef.ForMappedId("TerritoryCode", "varchar(20)", KeyType.String), "EU/WEST"));
        Assert.Equal("7", JsonSerializer.Serialize(RecordJson.Format(FieldDef.PlatformId, 7L)));
        Assert.Equal($"\"{Uuid}\"", JsonSerializer.Serialize(RecordJson.Format(FieldDef.ForDeclaredId(KeyType.Uuid, false, null), Uuid)));
    }

    [Fact]
    public void RecordJson_writes_a_reference_with_its_key_in_json_form()
    {
        Assert.Equal("""{"id":3,"display":"Lumina"}""", JsonSerializer.Serialize(RecordJson.ToJson(new RefValue(3L, "Lumina"))));
        Assert.Equal($$"""{"id":"{{Uuid}}","display":"Speedy Express"}""",
            JsonSerializer.Serialize(RecordJson.ToJson(new RefValue(RecordKey.Of(Guid.Parse(Uuid)), "Speedy Express"))));
        Assert.Equal("""{"id":"EU/WEST","display":"EU/WEST"}""",
            JsonSerializer.Serialize(RecordJson.ToJson(new RefValue(RecordKey.Of("EU/WEST"), "EU/WEST"))));
    }

    [Fact]
    public void RefValue_carries_the_key_and_converts_from_an_integer_id()
    {
        var r = new RefValue(5L, "Five");
        Assert.Equal(RecordKey.Of(5L), r.Id);
        Assert.Equal(5L, (long)r.Id);
        Assert.Equal(new RefValue(RecordKey.Of(5L), "Five"), r);
        Assert.NotEqual(new RefValue(RecordKey.Of("5"), "Five"), r);
    }

    private static ValidationResult Validate(FieldDef reference, string json) =>
        FieldRules.ValidateFields([reference], JsonDocument.Parse(json).RootElement, "Territory");

    [Fact]
    public void FieldRules_reads_a_uuid_reference_as_canonical_text()
    {
        var r = Validate(Ref(KeyType.Uuid), $$"""{"shipper":"{{Uuid}}"}""");
        Assert.True(r.IsValid, string.Join("; ", r.Errors));
        Assert.Equal(Uuid, r.Values["shipper"]);
    }

    [Theory]
    [InlineData("5")]
    [InlineData("\"3F2A9C1E-8D4B-4E6A-9B1C-5D7E0A2F4C68\"")]
    [InlineData("\"not-a-uuid\"")]
    [InlineData("\"\"")]
    public void FieldRules_refuses_a_uuid_reference_that_is_not_a_canonical_string(string value)
    {
        var e = Assert.Single(Validate(Ref(KeyType.Uuid), $$"""{"shipper":{{value}}}""").Errors);
        Assert.Equal(("shipper", "type"), (e.Field, e.Code));
    }

    [Fact]
    public void FieldRules_reads_a_string_reference_and_refuses_a_number_for_it()
    {
        Assert.Equal("EU/WEST,2", Validate(Ref(KeyType.String), """{"shipper":"EU/WEST,2"}""").Values["shipper"]);
        var e = Assert.Single(Validate(Ref(KeyType.String), """{"shipper":5}""").Errors);
        Assert.Equal(("shipper", "type"), (e.Field, e.Code));
    }

    [Fact]
    public void FieldRules_keeps_an_integer_reference_a_number_and_refuses_a_string_for_it()
    {
        Assert.Equal(5L, Validate(Ref(KeyType.Int), """{"shipper":5}""").Values["shipper"]);
        var e = Assert.Single(Validate(Ref(KeyType.Int), """{"shipper":"5"}""").Errors);
        Assert.Equal(("shipper", "type", "Shipper must be the id of a record (a whole number)."), (e.Field, e.Code, e.Message));
    }
}
