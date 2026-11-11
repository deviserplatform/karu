using System.Text.Json;
using System.Text.Json.Nodes;
using Karu.Metamodel;
using Karu.Model;
using Karu.Ui;

namespace Karu.Metamodel.Tests;

/// <summary>The explicit JSON form: it parses to the same <see cref="ConditionDef"/> as the YAML forms, accepts what
/// <see cref="ViewWhere"/> emits, types values per field and reports errors without throwing.</summary>
public sealed class ConditionJsonTests : IDisposable
{
    private readonly List<string> _dirs = [];

    public void Dispose()
    {
        foreach (var d in _dirs) if (Directory.Exists(d)) Directory.Delete(d, recursive: true);
    }

    private static ConditionParseResult Parse(string json) => ConditionJson.Parse(json, SharedConditionCases.FieldOf);

    private static ConditionDef Ok(string json)
    {
        var r = Parse(json);
        Assert.True(r.Ok, string.Join("; ", r.Errors));
        return r.Condition!;
    }

    private static List<ConditionJsonError> Errors(string json)
    {
        var r = Parse(json);
        Assert.False(r.Ok);
        Assert.Null(r.Condition);
        Assert.NotEmpty(r.Errors);
        return [.. r.Errors];
    }

    /// <summary>Structural equality: lists compare by element, leaves by Equals (decimal 10.5 equals 10.50).</summary>
    internal static bool Same(ConditionDef a, ConditionDef b) => (a, b) switch
    {
        (CondCompare x, CondCompare y) => x.Path == y.Path && x.Op == y.Op && SameValue(x.Value, y.Value),
        (CondAll x, CondAll y) => SameItems(x.Items, y.Items),
        (CondAny x, CondAny y) => SameItems(x.Items, y.Items),
        (CondNot x, CondNot y) => Same(x.Inner, y.Inner),
        _ => false,
    };

    private static bool SameItems(IReadOnlyList<ConditionDef> x, IReadOnlyList<ConditionDef> y) =>
        x.Count == y.Count && x.Zip(y).All(p => Same(p.First, p.Second));

    private static bool SameValue(object? x, object? y)
    {
        if (x is null || y is null) return x is null && y is null;
        if (x is System.Collections.IEnumerable lx && x is not string)
        {
            var ly = y as System.Collections.IEnumerable;
            if (ly is null || y is string) return false;
            var a = lx.Cast<object?>().ToList();
            var b = ly.Cast<object?>().ToList();
            return a.Count == b.Count && a.Zip(b).All(p => SameValue(p.First, p.Second));
        }
        return x.GetType() == y.GetType() && x.Equals(y);
    }

    // ---- typed values per field type

    [Fact]
    public void Values_are_typed_by_the_field()
    {
        Assert.Equal(new CondCompare("name", CondOp.Eq, "a"), Ok("""{"field":"name","op":"eq","value":"a"}"""));
        Assert.Equal(new CondCompare("qty", CondOp.Ge, 5L), Ok("""{"field":"qty","op":"ge","value":5}"""));
        Assert.Equal(new CondCompare("brand", CondOp.Eq, 7L), Ok("""{"field":"brand","op":"eq","value":7}"""));
        Assert.Equal(new CondCompare("active", CondOp.Eq, true), Ok("""{"field":"active","op":"eq","value":true}"""));
        Assert.Equal(new CondCompare("status", CondOp.Ne, "Draft"), Ok("""{"field":"status","op":"ne","value":"Draft"}"""));
        Assert.Equal(new CondCompare("day", CondOp.Lt, new DateOnly(2026, 1, 31)), Ok("""{"field":"day","op":"lt","value":"2026-01-31"}"""));
        Assert.Equal(new CondCompare("at", CondOp.Lt, new DateTime(2026, 1, 31, 9, 30, 0, DateTimeKind.Utc)),
            Ok("""{"field":"at","op":"lt","value":"2026-01-31T09:30:00Z"}"""));
        Assert.Equal(new CondCompare("name", CondOp.IsNull, null), Ok("""{"field":"name","op":"isNull"}"""));
    }

    [Theory]
    [InlineData("\"10.50\"", "10.50")]
    [InlineData("10.5", "10.5")]
    [InlineData("10", "10")]
    [InlineData("\"-0.01\"", "-0.01")]
    [InlineData("1e2", "100")]
    public void Decimals_accept_text_and_numbers(string json, string expected)
    {
        var c = (CondCompare)Ok($$"""{"field":"price","op":"eq","value":{{json}}}""");
        Assert.Equal(decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), Assert.IsType<decimal>(c.Value));
    }

    [Fact]
    public void Datetimes_with_an_offset_are_converted_to_UTC()
    {
        var c = (CondCompare)Ok("""{"field":"at","op":"eq","value":"2026-01-31T10:30:00+01:00"}""");
        var v = Assert.IsType<DateTime>(c.Value);
        Assert.Equal(DateTimeKind.Utc, v.Kind);
        Assert.Equal(new DateTime(2026, 1, 31, 9, 30, 0, DateTimeKind.Utc), v);
        var frac = (CondCompare)Ok("""{"field":"at","op":"eq","value":"2026-01-31T09:30:00.250Z"}""");
        Assert.Equal(new DateTime(2026, 1, 31, 9, 30, 0, 250, DateTimeKind.Utc), frac.Value);
    }

    [Fact]
    public void In_parses_a_typed_list()
    {
        var c = (CondCompare)Ok("""{"field":"price","op":"in","value":["1.0", 2.5]}""");
        Assert.Equal(CondOp.In, c.Op);
        Assert.Equal([1.0m, 2.5m], ((IReadOnlyList<object>)c.Value!).Cast<decimal>());
        var d = (CondCompare)Ok("""{"field":"day","op":"in","value":["2026-01-30","2026-01-31"]}""");
        Assert.Equal([new DateOnly(2026, 1, 30), new DateOnly(2026, 1, 31)], ((IReadOnlyList<object>)d.Value!).Cast<DateOnly>());
    }

    [Fact]
    public void Combinators_parse_recursively()
    {
        var c = Ok("""{"all":[{"not":{"field":"name","op":"isNull"}},{"any":[{"field":"qty","op":"lt","value":1},{"field":"qty","op":"gt","value":9}]}]}""");
        var expected = new CondAll([new CondNot(new CondCompare("name", CondOp.IsNull, null)),
            new CondAny([new CondCompare("qty", CondOp.Lt, 1L), new CondCompare("qty", CondOp.Gt, 9L)])]);
        Assert.True(Same(expected, c));
    }

    [Fact]
    public void Every_shared_case_condition_parses()
    {
        foreach (var c in SharedConditionCases.All)
        {
            var r = ConditionJson.Parse(c.Condition, SharedConditionCases.FieldOf);
            Assert.True(r.Ok, $"{c.Name}: {string.Join("; ", r.Errors)}");
        }
    }

    [Fact]
    public void JsonNode_and_JsonElement_overloads_agree_with_text()
    {
        const string text = """{"field":"qty","op":"in","value":[1,2]}""";
        var fromText = Ok(text);
        using var doc = JsonDocument.Parse(text);
        Assert.True(Same(fromText, ConditionJson.Parse(doc.RootElement, SharedConditionCases.FieldOf).Condition!));
        Assert.True(Same(fromText, ConditionJson.Parse(JsonNode.Parse(text), SharedConditionCases.FieldOf).Condition!));
    }

    // ---- ViewWhere round trip: the parser accepts exactly what ViewWhere emits

    [Fact]
    public void Parses_what_ViewWhere_emits()
    {
        ConditionDef[] conditions =
        [
            new CondCompare("name", CondOp.Contains, "a%_\\b"),
            new CondCompare("name", CondOp.StartsWith, "Ä"),
            new CondCompare("qty", CondOp.In, new List<object> { 1L, 2L }),
            new CondCompare("price", CondOp.Ge, 10.50m),
            new CondCompare("price", CondOp.Eq, 1000.00m),
            new CondCompare("active", CondOp.Ne, false),
            new CondCompare("day", CondOp.Gt, new DateOnly(2026, 1, 31)),
            new CondCompare("at", CondOp.Le, new DateTime(2026, 1, 31, 9, 30, 0, 125, DateTimeKind.Utc)),
            new CondCompare("status", CondOp.In, new List<object> { "Draft", "Active" }),
            new CondCompare("brand", CondOp.IsNull, null),
            new CondNot(new CondCompare("qty", CondOp.IsNull, null)),
            new CondAll([new CondCompare("qty", CondOp.Lt, 3L), new CondAny([new CondCompare("name", CondOp.Eq, "x"), new CondNot(new CondCompare("status", CondOp.Eq, "Draft"))])]),
        ];
        foreach (var c in conditions)
        {
            var json = ViewWhere.From(c).ToJsonString();
            var parsed = Ok(json);
            Assert.True(Same(c, parsed), $"{json} parsed to {parsed}");
            Assert.Equal(json, ViewWhere.From(parsed).ToJsonString());
        }
    }

    // ---- YAML parity

    private const string AppYaml = """
        schemaVersion: 1
        name: shop
        label: Shop
        features: [shop]
        roles: [Manager]
        """;

    private const string DataSources = "default: { dialect: sqlite, file: data/app.db }\n";
    private const string Identity = "devIdentity:\n  users:\n    - { name: m.dev, roles: [Manager] }\n";

    private static string FeatureYaml(IEnumerable<(string Name, string Where)> queries) => """
        entities:
          Brand:
            fields:
              name: { type: string, required: true, max: 100 }
          Item:
            fields:
              name:   { type: string, max: 100 }
              qty:    { type: int }
              price:  { type: decimal, precision: 12, scale: 2 }
              active: { type: bool }
              day:    { type: date }
              at:     { type: datetime }
              status: { type: enum, values: [Draft, Active, Discontinued] }
              brand:  { ref: Brand }
        queries:

        """ + string.Concat(queries.Select(q => $"  {q.Name}:\n    from: Item\n    select: [name]\n    where: {q.Where}\n"))
        + "permissions:\n  Item: { read: [Manager] }\n  Brand: { read: [Manager] }\n";

    /// <summary>YAML condition, the explicit JSON of the same condition.</summary>
    private static readonly (string Name, string Yaml, string Json)[] YamlCases =
    [
        ("Shorthand", "{ status: Active }", """{"field":"status","op":"eq","value":"Active"}"""),
        ("ShorthandList", "{ status: [Draft, Active] }", """{"field":"status","op":"in","value":["Draft","Active"]}"""),
        ("ShorthandSeveral", "{ status: Active, qty: 5 }",
            """{"all":[{"field":"status","op":"eq","value":"Active"},{"field":"qty","op":"eq","value":5}]}"""),
        ("ShorthandDecimal", "{ price: 10.5 }", """{"field":"price","op":"eq","value":"10.5"}"""),
        ("ShorthandBool", "{ active: true }", """{"field":"active","op":"eq","value":true}"""),
        ("ShorthandDate", "{ day: \"2026-01-31\" }", """{"field":"day","op":"eq","value":"2026-01-31"}"""),
        ("ExplicitContains", "{ field: name, op: contains, value: Wid }", """{"field":"name","op":"contains","value":"Wid"}"""),
        ("ExplicitStartsWith", "{ field: name, op: startsWith, value: W }", """{"field":"name","op":"startsWith","value":"W"}"""),
        ("ExplicitIsNull", "{ field: qty, op: isNull }", """{"field":"qty","op":"isNull"}"""),
        ("ExplicitRefIsNull", "{ field: brand, op: isNull }", """{"field":"brand","op":"isNull"}"""),
        ("ExplicitDecimalRange", "{ field: price, op: ge, value: 10.5 }", """{"field":"price","op":"ge","value":10.5}"""),
        ("ExplicitIn", "{ field: qty, op: in, value: [1, 2, 3] }", """{"field":"qty","op":"in","value":[1,2,3]}"""),
        ("ExplicitDatetime", "{ field: at, op: lt, value: \"2026-01-31T09:30:00Z\" }", """{"field":"at","op":"lt","value":"2026-01-31T09:30:00Z"}"""),
        ("ExplicitDate", "{ field: day, op: ge, value: \"2026-01-31\" }", """{"field":"day","op":"ge","value":"2026-01-31"}"""),
        ("ReferencePath", "{ field: brand.name, op: eq, value: Acme }", """{"field":"brand.name","op":"eq","value":"Acme"}"""),
        ("AllAnyNot", "{ all: [ { status: Active }, { any: [ { field: qty, op: lt, value: 3 }, { not: { field: name, op: isNull } } ] } ] }",
            """{"all":[{"field":"status","op":"eq","value":"Active"},{"any":[{"field":"qty","op":"lt","value":3},{"not":{"field":"name","op":"isNull"}}]}]}"""),
    ];

    [Fact]
    public void Explicit_forms_equal_the_conditions_the_YAML_builder_makes()
    {
        var dir = Path.Combine(Path.GetTempPath(), "karu-condjson-" + Guid.NewGuid().ToString("N"));
        _dirs.Add(dir);
        Directory.CreateDirectory(Path.Combine(dir, "features", "shop"));
        Directory.CreateDirectory(Path.Combine(dir, "infra"));
        File.WriteAllText(Path.Combine(dir, "app.yaml"), AppYaml);
        File.WriteAllText(Path.Combine(dir, "infra", "datasources.yaml"), DataSources);
        File.WriteAllText(Path.Combine(dir, "infra", "identity.yaml"), Identity);
        File.WriteAllText(Path.Combine(dir, "features", "shop", "shop.app.yaml"), FeatureYaml(YamlCases.Select(c => (c.Name, c.Yaml))));

        var build = MetamodelBuilder.Build(dir);
        Assert.True(build.Diagnostics.Count == 0, string.Join("\n", build.Diagnostics));
        var model = build.Model!;
        var item = model.FindEntity("Shop.Item")!;
        var brand = model.FindEntity("Shop.Brand")!;

        FieldDef? FieldOf(string path)
        {
            var parts = path.Split('.');
            return parts.Length == 1 ? item.Field(parts[0]) : parts is ["brand", var f] ? brand.Field(f) : null;
        }

        foreach (var (name, _, json) in YamlCases)
        {
            var fromYaml = model.Queries.Single(q => q.Name == name).Where!;
            var parsed = ConditionJson.Parse(json, FieldOf);
            Assert.True(parsed.Ok, $"{name}: {string.Join("; ", parsed.Errors)}");
            Assert.True(Same(fromYaml, parsed.Condition!), $"{name}: YAML gave {fromYaml}, JSON gave {parsed.Condition}");
        }
    }

    // ---- errors, never exceptions

    [Fact]
    public void Unknown_field_is_an_error_at_the_field()
    {
        var e = Errors("""{"field":"nope","op":"eq","value":1}""");
        Assert.Equal("$.field", e[0].Where);
        Assert.Contains("Unknown field 'nope'", e[0].Message);
    }

    [Fact]
    public void Unknown_operator_is_an_error_naming_the_operators()
    {
        var e = Errors("""{"field":"qty","op":"between","value":1}""");
        Assert.Equal("$.op", e[0].Where);
        Assert.Contains("Unknown operator 'between'", e[0].Message);
        Assert.Contains("startsWith", e[0].Message);
        Assert.Equal("$.op", Errors("""{"field":"qty","op":"EQ","value":1}""")[0].Where); // case-sensitive
    }

    [Fact]
    public void In_needs_a_non_empty_list()
    {
        Assert.Equal("$.value", Errors("""{"field":"qty","op":"in","value":5}""")[0].Where);
        Assert.Contains("list", Errors("""{"field":"qty","op":"in","value":5}""")[0].Message);
        Assert.Contains("at least one", Errors("""{"field":"qty","op":"in","value":[]}""")[0].Message);
        Assert.Equal("$.value", Errors("""{"field":"qty","op":"in"}""")[0].Where);
        var e = Errors("""{"field":"qty","op":"in","value":[1,"x",2,null]}""");
        Assert.Equal(["$.value[1]", "$.value[3]"], e.Select(x => x.Where));
    }

    [Fact]
    public void A_list_is_not_a_value_of_a_plain_operator()
    {
        Assert.Contains("not a valid value", Errors("""{"field":"qty","op":"eq","value":[1]}""")[0].Message);
    }

    [Fact]
    public void IsNull_takes_no_value()
    {
        var e = Errors("""{"field":"qty","op":"isNull","value":null}""");
        Assert.Equal("$.value", e[0].Where);
        Assert.Contains("takes no value", e[0].Message);
        Errors("""{"field":"qty","op":"isNull","value":1}""");
    }

    [Fact]
    public void A_missing_value_is_an_error()
    {
        var e = Errors("""{"field":"qty","op":"eq"}""");
        Assert.Equal("$.value", e[0].Where);
        Assert.Contains("needs a 'value'", e[0].Message);
    }

    [Theory]
    [InlineData("name", "eq", "5")]
    [InlineData("name", "eq", "true")]
    [InlineData("name", "eq", "null")]
    [InlineData("qty", "eq", "\"5\"")]
    [InlineData("qty", "eq", "5.5")]
    [InlineData("qty", "eq", "1e3")]
    [InlineData("qty", "eq", "null")]
    [InlineData("brand", "eq", "\"7\"")]
    [InlineData("brand", "eq", "7.5")]
    [InlineData("price", "eq", "\"abc\"")]
    [InlineData("price", "eq", "\" 1\"")]
    [InlineData("price", "eq", "true")]
    [InlineData("active", "eq", "\"true\"")]
    [InlineData("active", "eq", "1")]
    [InlineData("day", "eq", "\"2026-1-31\"")]
    [InlineData("day", "eq", "\"2026-02-30\"")]
    [InlineData("day", "eq", "20260131")]
    [InlineData("day", "eq", "\"2026-01-31T00:00:00Z\"")]
    [InlineData("at", "eq", "\"2026-01-31\"")]
    [InlineData("at", "eq", "\"2026-01-31T09:30:00\"")]
    [InlineData("at", "eq", "\"2026-01-31 09:30:00Z\"")]
    [InlineData("at", "eq", "1700000000")]
    [InlineData("status", "eq", "\"Pending\"")]
    [InlineData("status", "eq", "\"active\"")]
    [InlineData("status", "eq", "1")]
    public void Wrong_value_type_is_an_error_at_the_value(string field, string op, string value)
    {
        var e = Errors($$"""{"field":"{{field}}","op":"{{op}}","value":{{value}}}""");
        Assert.Equal("$.value", e[0].Where);
    }

    [Fact]
    public void An_enum_error_lists_the_declared_values()
    {
        Assert.Contains("Draft, Active, Discontinued", Errors("""{"field":"status","op":"eq","value":"Pending"}""")[0].Message);
    }

    [Theory]
    [InlineData("qty", "contains")]
    [InlineData("qty", "startsWith")]
    [InlineData("price", "contains")]
    [InlineData("day", "startsWith")]
    [InlineData("status", "contains")]
    [InlineData("status", "lt")]
    [InlineData("status", "ge")]
    [InlineData("active", "lt")]
    [InlineData("active", "in")]
    [InlineData("active", "contains")]
    [InlineData("brand", "lt")]
    [InlineData("brand", "contains")]
    public void An_operator_that_does_not_fit_the_type_is_an_error_at_the_operator(string field, string op)
    {
        var value = op == "in" ? "[true]" : "\"x\"";
        var e = Errors($$"""{"field":"{{field}}","op":"{{op}}","value":{{value}}}""");
        Assert.Equal("$.op", e[0].Where);
        Assert.Contains("does not apply", e[0].Message);
    }

    [Theory]
    [InlineData("name", "lt")]
    [InlineData("name", "ge")]
    [InlineData("name", "in")]
    [InlineData("name", "contains")]
    [InlineData("qty", "in")]
    [InlineData("status", "in")]
    [InlineData("brand", "in")]
    [InlineData("active", "ne")]
    public void Operators_that_fit_the_type_are_accepted(string field, string op)
    {
        var value = field switch { "qty" or "brand" => "1", "status" => "\"Draft\"", "active" => "true", _ => "\"x\"" };
        if (op == "in") value = $"[{value}]";
        Ok($$"""{"field":"{{field}}","op":"{{op}}","value":{{value}}}""");
    }

    [Fact]
    public void Fields_that_have_no_value_to_compare_are_refused()
    {
        FieldDef? FieldOf(string path) => path switch
        {
            "deletedAt" => FieldDef.PlatformDeletedAt,
            "billing" => new FieldDef("billing", FieldType.Value, "billing", Label.ForField("s", "E", "billing"), valueObject: "S.Address",
                parts: [new FieldDef("city", FieldType.String, "billing_city", Label.ForField("s", "E", "city"))]),
            "billing.city" => new FieldDef("city", FieldType.String, "billing_city", Label.ForField("s", "E", "city")),
            "premium" => new FieldDef("premium", FieldType.Bool, "premium", Label.ForField("s", "E", "premium"), computed: "S.IsPremium"),
            "premiumStored" => new FieldDef("premiumStored", FieldType.Bool, "premium_stored", Label.ForField("s", "E", "premiumStored"), computed: "S.IsPremium", stored: true),
            _ => null,
        };
        var deleted = ConditionJson.Parse("""{"field":"deletedAt","op":"isNull"}""", FieldOf);
        Assert.False(deleted.Ok);
        Assert.Contains("soft-delete", deleted.Errors[0].Message);
        Assert.Contains("value field", ConditionJson.Parse("""{"field":"billing","op":"isNull"}""", FieldOf).Errors[0].Message);
        Assert.True(ConditionJson.Parse("""{"field":"billing.city","op":"eq","value":"Oslo"}""", FieldOf).Ok);
        Assert.Contains("computed and not stored", ConditionJson.Parse("""{"field":"premium","op":"eq","value":true}""", FieldOf).Errors[0].Message);
        Assert.True(ConditionJson.Parse("""{"field":"premiumStored","op":"eq","value":true}""", FieldOf).Ok);
    }

    [Theory]
    [InlineData("""{"status":"Active"}""")]
    [InlineData("""{"qty":[1,2]}""")]
    [InlineData("""{}""")]
    [InlineData("""{"all":[]}""")]
    [InlineData("""{"any":[]}""")]
    [InlineData("""{"all":{"field":"qty","op":"eq","value":1}}""")]
    [InlineData("""{"not":[{"field":"qty","op":"eq","value":1}]}""")]
    [InlineData("""{"not":{"field":"qty","op":"eq","value":1},"all":[{"field":"qty","op":"eq","value":1}]}""")]
    [InlineData("""{"field":"qty","op":"eq","value":1,"extra":true}""")]
    [InlineData("""{"field":"qty","value":1}""")]
    [InlineData("""{"op":"eq","value":1}""")]
    [InlineData("""{"field":5,"op":"eq","value":1}""")]
    [InlineData("""{"field":"","op":"eq","value":1}""")]
    [InlineData("""{"field":"qty","op":5,"value":1}""")]
    [InlineData("""[1]""")]
    [InlineData("""5""")]
    [InlineData("""null""")]
    [InlineData("\"text\"")]
    [InlineData("""{"all":[{"field":"qty","op":"eq","value":1},{"field":"nope","op":"eq","value":1}]}""")]
    [InlineData("not json")]
    [InlineData("")]
    [InlineData("""{"field":"qty","op":"eq","value":1""")]
    public void Malformed_conditions_return_errors_without_throwing(string json)
    {
        var r = Parse(json);
        Assert.False(r.Ok);
        Assert.Null(r.Condition);
        Assert.NotEmpty(r.Errors);
    }

    [Fact]
    public void Errors_carry_the_path_into_the_tree_and_all_are_reported()
    {
        var e = Errors("""{"all":[{"field":"qty","op":"eq","value":1},{"any":[{"field":"nope","op":"eq","value":1},{"field":"qty","op":"eq","value":"x"}]}]}""");
        Assert.Equal(["$.all[1].any[0].field", "$.all[1].any[1].value"], e.Select(x => x.Where));
    }

    [Fact]
    public void A_null_node_and_a_deep_condition_are_errors_not_exceptions()
    {
        Assert.False(ConditionJson.Parse((JsonNode?)null, SharedConditionCases.FieldOf).Ok);
        var deep = string.Concat(Enumerable.Repeat("""{"not":""", 40)) + """{"field":"qty","op":"isNull"}""" + new string('}', 40);
        var r = Parse(deep);
        Assert.False(r.Ok);
        Assert.Contains("nested deeper", r.Errors[0].Message);
        var tooDeep = string.Concat(Enumerable.Repeat("""{"not":""", 100)) + """{"field":"qty","op":"isNull"}""" + new string('}', 100);
        Assert.False(Parse(tooDeep).Ok);
    }

    [Fact]
    public void Duplicate_keys_are_refused()
    {
        Assert.False(Parse("""{"field":"qty","field":"name","op":"eq","value":"x"}""").Ok);
    }
}
