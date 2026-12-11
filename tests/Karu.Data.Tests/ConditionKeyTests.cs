using System.Text.Json;
using Karu.Data.Query;
using Karu.Metamodel;

namespace Karu.Data.Tests;

/// <summary>add-record-keys 6.2 and 6.3: a condition, a <c>p.</c> parameter and a user filter on an id or a reference of
/// a uuid or string key take a canonical string and refuse a number (and the reverse for an integer key).</summary>
public class ConditionKeyTests
{
    private const string Uuid = "3f2a9c1e-8d4b-4e6a-9b1c-5d7e0a2f4c68";

    private static readonly FieldDef UuidRef = RefTo(KeyType.Uuid, "shipper");
    private static readonly FieldDef StringRef = RefTo(KeyType.String, "territory");
    private static readonly FieldDef IntRef = RefTo(KeyType.Int, "brand");
    private static readonly FieldDef UuidId = FieldDef.ForDeclaredId(KeyType.Uuid, false, null);
    private static readonly FieldDef StringId = FieldDef.ForDeclaredId(KeyType.String, true, 20);

    private static FieldDef RefTo(KeyType type, string name) =>
        new(name, FieldType.Ref, Naming.ReferenceColumn(name), Label.ForField("sales", "Territory", name),
            target: new ReferenceTarget("Sales." + Naming.PascalCase(name), Naming.Table("sales", Naming.PascalCase(name)), KeyType: type));

    private static FieldDef? FieldOf(string path) => path switch
    {
        "shipper" => UuidRef,
        "territory" => StringRef,
        "brand" => IntRef,
        "uuidId" => UuidId,
        "stringId" => StringId,
        "id" => FieldDef.PlatformId,
        _ => null,
    };

    private static ConditionParseResult Parse(string json) => ConditionJson.Parse(json, FieldOf);

    private static string Json(string field, string op, string value) => $$"""{"field":"{{field}}","op":"{{op}}","value":{{value}}}""";

    [Theory]
    [InlineData("shipper")]
    [InlineData("uuidId")]
    public void A_uuid_id_or_reference_accepts_its_canonical_string(string field)
    {
        var parsed = Parse(Json(field, "eq", $"\"{Uuid}\""));
        Assert.True(parsed.Ok, string.Join("; ", parsed.Errors));
        var c = Assert.IsType<CondCompare>(parsed.Condition);
        Assert.Equal(Uuid, c.Value);
    }

    [Theory]
    [InlineData("shipper", "5")]
    [InlineData("uuidId", "5")]
    [InlineData("shipper", "\"3F2A9C1E-8D4B-4E6A-9B1C-5D7E0A2F4C68\"")]
    [InlineData("shipper", "\"5\"")]
    [InlineData("shipper", "\"\"")]
    [InlineData("uuidId", "true")]
    public void A_uuid_id_or_reference_refuses_a_number_and_a_non_canonical_text(string field, string value)
    {
        var parsed = Parse(Json(field, "eq", value));
        Assert.False(parsed.Ok);
        var e = Assert.Single(parsed.Errors);
        Assert.Equal("$.value", e.Where);
        Assert.Contains("uuid", e.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("territory")]
    [InlineData("stringId")]
    public void A_string_id_or_reference_accepts_text_and_refuses_a_number(string field)
    {
        var ok = Parse(Json(field, "eq", "\"EU/WEST,2\""));
        Assert.True(ok.Ok, string.Join("; ", ok.Errors));
        Assert.Equal("EU/WEST,2", Assert.IsType<CondCompare>(ok.Condition).Value);

        var bad = Parse(Json(field, "eq", "5"));
        Assert.False(bad.Ok);
        Assert.Equal("$.value", Assert.Single(bad.Errors).Where);
        Assert.False(Parse(Json(field, "eq", "\"\"")).Ok);
    }

    [Fact]
    public void An_in_list_of_uuid_references_takes_strings_only()
    {
        var ok = Parse(Json("shipper", "in", $"[\"{Uuid}\",\"{Guid.Empty}\"]"));
        Assert.True(ok.Ok, string.Join("; ", ok.Errors));
        Assert.Equal(new object[] { Uuid, Guid.Empty.ToString() }, Assert.IsType<List<object>>(Assert.IsType<CondCompare>(ok.Condition).Value));

        var bad = Parse(Json("shipper", "in", $"[\"{Uuid}\",7]"));
        Assert.False(bad.Ok);
        Assert.Equal("$.value[1]", Assert.Single(bad.Errors).Where);
    }

    [Fact]
    public void An_integer_id_or_reference_keeps_numbers_and_refuses_strings()
    {
        Assert.Equal(5L, Assert.IsType<CondCompare>(Parse(Json("brand", "eq", "5")).Condition).Value);
        Assert.Equal(5L, Assert.IsType<CondCompare>(Parse(Json("id", "eq", "5")).Condition).Value);
        Assert.False(Parse(Json("brand", "eq", "\"5\"")).Ok);
        Assert.False(Parse(Json("id", "eq", $"\"{Uuid}\"")).Ok);
    }

    [Fact]
    public void Uuid_and_string_keys_take_equality_operators_only()
    {
        Assert.True(Parse(Json("shipper", "ne", $"\"{Uuid}\"")).Ok);
        Assert.False(Parse(Json("shipper", "lt", $"\"{Uuid}\"")).Ok);
        Assert.False(Parse(Json("territory", "contains", "\"EU\"")).Ok);
        Assert.True(Parse("""{"field":"shipper","op":"isNull"}""").Ok);
    }

    // add-record-keys D9: p.<name> reference parameters.
    private static QueryParamDef Param(FieldDef reference) => new(reference.Name, reference, true);

    private static IReadOnlyDictionary<string, IReadOnlyList<string>> Raw(string name, string value) =>
        new Dictionary<string, IReadOnlyList<string>> { [name] = [value] };

    [Fact]
    public void A_uuid_reference_parameter_parses_the_canonical_text()
    {
        var (values, errors) = QueryParams.Parse("Q", [Param(UuidRef)], Raw("shipper", Uuid));
        Assert.Empty(errors);
        Assert.Equal(Uuid, values["shipper"]);
    }

    [Theory]
    [InlineData("5")]
    [InlineData("3F2A9C1E-8D4B-4E6A-9B1C-5D7E0A2F4C68")]
    [InlineData("3f2a9c1e8d4b4e6a9b1c5d7e0a2f4c68")]
    [InlineData(" 3f2a9c1e-8d4b-4e6a-9b1c-5d7e0a2f4c68")]
    public void A_uuid_reference_parameter_refuses_anything_else_with_the_existing_message(string text)
    {
        var (values, errors) = QueryParams.Parse("Q", [Param(UuidRef)], Raw("shipper", text));
        Assert.Empty(values);
        var e = Assert.Single(errors);
        Assert.Equal(("p.shipper", "paramInvalid", "Shipper needs the id of a shipper."), (e.Parameter, e.Code, e.Message));
    }

    [Fact]
    public void A_string_reference_parameter_takes_the_text_as_it_is()
    {
        var (values, errors) = QueryParams.Parse("Q", [Param(StringRef)], Raw("territory", "EU/WEST,2"));
        Assert.Empty(errors);
        Assert.Equal("EU/WEST,2", values["territory"]);
    }

    [Fact]
    public void An_integer_reference_parameter_is_still_a_long_and_refuses_a_uuid()
    {
        var (values, _) = QueryParams.Parse("Q", [Param(IntRef)], Raw("brand", "5"));
        Assert.Equal(5L, values["brand"]);
        var (none, errors) = QueryParams.Parse("Q", [Param(IntRef)], Raw("brand", Uuid));
        Assert.Empty(none);
        Assert.Equal("paramInvalid", Assert.Single(errors).Code);
    }

    // add-record-keys D9: user filters on a reference.
    private static EntityDef Territory() => new("sales", "Territory",
        [new("name", FieldType.String, "name", Label.ForField("sales", "Territory", "name"), required: true), UuidRef, StringRef, IntRef]);

    private static AppModel Model() => new("sales", "Sales", [new FeatureDef("sales", "Sales", [Territory()], [])], new DataSourceDef("default", "sqlite", null));

    [Fact]
    public void A_user_filter_on_a_uuid_reference_takes_the_canonical_text_as_a_string()
    {
        var model = Model();
        var result = UserFilters.Parse(model, model.FindEntity("Sales.Territory")!, [$"shipper:eq:{Uuid}"], ["shipper"]);
        Assert.True(result.IsValid, string.Join("; ", result.Errors.Select(e => e.Message)));
        Assert.Equal(Uuid, Assert.Single(result.Conditions).Value);
    }

    [Theory]
    [InlineData("shipper:eq:5")]
    [InlineData("shipper:eq:3F2A9C1E-8D4B-4E6A-9B1C-5D7E0A2F4C68")]
    [InlineData("shipper:eq:")]
    [InlineData("brand:eq:" + Uuid)]
    public void A_user_filter_with_a_value_that_is_not_a_key_of_the_reference_is_a_filterValue_error(string filter)
    {
        var model = Model();
        var result = UserFilters.Parse(model, model.FindEntity("Sales.Territory")!, [filter], ["shipper", "brand"]);
        var e = Assert.Single(result.Errors);
        Assert.Equal(("f", UserFilters.ValueCode), (e.Parameter, e.Code));
    }

    [Fact]
    public void A_user_filter_on_a_string_reference_keeps_colons_in_the_key()
    {
        var model = Model();
        var result = UserFilters.Parse(model, model.FindEntity("Sales.Territory")!, ["territory:eq:A:B/C"], ["territory"]);
        Assert.True(result.IsValid);
        Assert.Equal("A:B/C", Assert.Single(result.Conditions).Value);
    }
}
