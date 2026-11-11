using System.Text.Json;
using Karu.Extensions.Sdk;
using Karu.Metamodel;
using ContractKind = Karu.Extensions.Sdk.ContractKind;

namespace Karu.Extensions.Tests;

/// <summary>Condition serialisation, the row filter input and result on the wire (add-conditions-audit-row-filter D7).</summary>
public sealed class RowFilterWireTests
{
    static readonly DateTime Noon = new(2026, 1, 31, 12, 0, 0, DateTimeKind.Utc);

    // 5.1 every factory serializes to the explicit form

    [Fact]
    public void Comparison_factories_write_field_op_value()
    {
        Assert.Equal("""{"field":"status","op":"ne","value":"Draft"}""", Condition.Ne("status", "Draft").ToJson());
        Assert.Equal("""{"field":"status","op":"eq","value":"Active"}""", Condition.Eq("status", "Active").ToJson());
        Assert.Equal("""{"field":"qty","op":"lt","value":3}""", Condition.Lt("qty", 3).ToJson());
        Assert.Equal("""{"field":"qty","op":"le","value":3}""", Condition.Le("qty", 3).ToJson());
        Assert.Equal("""{"field":"qty","op":"gt","value":-3}""", Condition.Gt("qty", -3).ToJson());
        Assert.Equal("""{"field":"qty","op":"ge","value":9000000000}""", Condition.Ge("qty", 9_000_000_000L).ToJson());
        Assert.Equal("""{"field":"name","op":"contains","value":"lamp"}""", Condition.Contains("name", "lamp").ToJson());
        Assert.Equal("""{"field":"name","op":"startsWith","value":"TV-"}""", Condition.StartsWith("name", "TV-").ToJson());
        Assert.Equal("""{"field":"brand","op":"isNull"}""", Condition.IsNull("brand").ToJson());
        Assert.Equal("""{"field":"active","op":"eq","value":true}""", Condition.Eq("active", true).ToJson());
        Assert.Equal("""{"field":"active","op":"ne","value":false}""", Condition.Ne("active", false).ToJson());
    }

    [Theory]
    [InlineData("10.5", """{"field":"price","op":"ge","value":"10.5"}""")]
    [InlineData("10.50", """{"field":"price","op":"ge","value":"10.50"}""")]
    [InlineData("0", """{"field":"price","op":"ge","value":"0"}""")]
    [InlineData("-1234567.891", """{"field":"price","op":"ge","value":"-1234567.891"}""")]
    public void Decimals_are_invariant_strings_even_under_another_culture(string text, string json)
    {
        var before = System.Globalization.CultureInfo.CurrentCulture;
        System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("de-DE");
        try { Assert.Equal(json, Condition.Ge("price", decimal.Parse(text, System.Globalization.CultureInfo.InvariantCulture)).ToJson()); }
        finally { System.Globalization.CultureInfo.CurrentCulture = before; }
    }

    [Fact]
    public void Dates_and_datetimes_use_the_wire_forms()
    {
        Assert.Equal("""{"field":"day","op":"lt","value":"2026-01-05"}""", Condition.Lt("day", new DateOnly(2026, 1, 5)).ToJson());
        Assert.Equal("""{"field":"at","op":"ge","value":"2026-01-31T12:00:00Z"}""", Condition.Ge("at", Noon).ToJson());
        Assert.Equal("""{"field":"at","op":"ge","value":"2026-01-31T12:00:00.25Z"}""", Condition.Ge("at", Noon.AddMilliseconds(250)).ToJson());
        // An unspecified kind is taken as UTC, as in the record wire format.
        Assert.Equal("""{"field":"at","op":"ge","value":"2026-01-31T12:00:00Z"}""",
            Condition.Ge("at", DateTime.SpecifyKind(Noon, DateTimeKind.Unspecified)).ToJson());
        // A local time is converted to UTC.
        var local = Noon.ToLocalTime();
        Assert.Equal("""{"field":"at","op":"ge","value":"2026-01-31T12:00:00Z"}""", Condition.Ge("at", local).ToJson());
    }

    [Fact]
    public void In_writes_a_list_of_each_value_type()
    {
        Assert.Equal("""{"field":"status","op":"in","value":["Draft","Active"]}""", Condition.In("status", "Draft", "Active").ToJson());
        Assert.Equal("""{"field":"status","op":"in","value":["Draft"]}""", Condition.In("status", new[] { "Draft" }.AsEnumerable()).ToJson());
        Assert.Equal("""{"field":"qty","op":"in","value":[1,2,3]}""", Condition.In("qty", 1, 2, 3).ToJson());
        Assert.Equal("""{"field":"qty","op":"in","value":[1,2]}""", Condition.In("qty", new List<int> { 1, 2 }).ToJson());
        Assert.Equal("""{"field":"brand","op":"in","value":[7,9000000000]}""", Condition.In("brand", new List<long> { 7, 9_000_000_000L }).ToJson());
        Assert.Equal("""{"field":"price","op":"in","value":["1.5","2"]}""", Condition.In("price", new List<decimal> { 1.5m, 2m }).ToJson());
        Assert.Equal("""{"field":"day","op":"in","value":["2026-01-05"]}""", Condition.In("day", new List<DateOnly> { new(2026, 1, 5) }).ToJson());
        Assert.Equal("""{"field":"at","op":"in","value":["2026-01-31T12:00:00Z"]}""", Condition.In("at", new List<DateTime> { Noon }).ToJson());
    }

    [Fact]
    public void All_any_and_not_nest()
    {
        var condition = Condition.All(
            Condition.Ne("status", "Draft"),
            Condition.Any(Condition.Ge("price", 10.5m), Condition.Not(Condition.IsNull("brand"))));
        const string expected = """{"all":[{"field":"status","op":"ne","value":"Draft"},{"any":[{"field":"price","op":"ge","value":"10.5"},{"not":{"field":"brand","op":"isNull"}}]}]}""";
        Assert.Equal(expected, condition.ToJson());
        Assert.Equal(expected, condition.ToString());
        Assert.Equal(expected, condition.ToJsonNode().ToJsonString());
        Assert.Equal("""{"all":[{"field":"a","op":"eq","value":1}]}""", Condition.All(new List<Condition> { Condition.Eq("a", 1) }).ToJson());
        Assert.Equal("""{"any":[{"field":"a","op":"eq","value":1}]}""", Condition.Any(new List<Condition> { Condition.Eq("a", 1) }).ToJson());
    }

    [Fact]
    public void Strings_are_escaped_and_keep_their_text()
    {
        var text = "a\"b\\c\n%_é😀";
        using var doc = JsonDocument.Parse(Condition.Eq("name", text).ToJson());
        Assert.Equal(text, doc.RootElement.GetProperty("value").GetString());
    }

    [Fact]
    public void Misuse_throws_instead_of_writing_a_bad_condition()
    {
        Assert.Throws<ArgumentException>(() => Condition.Eq("", "x"));
        Assert.Throws<ArgumentException>(() => Condition.IsNull(null!));
        Assert.Throws<ArgumentNullException>(() => Condition.Eq("name", (string)null!));
        Assert.Throws<ArgumentException>(() => Condition.In("status"));
        Assert.Throws<ArgumentException>(() => Condition.In("status", Array.Empty<string>().AsEnumerable()));
        Assert.Throws<ArgumentNullException>(() => Condition.In("status", (ConditionValue[])null!));
        Assert.Throws<ArgumentException>(() => Condition.All());
        Assert.Throws<ArgumentException>(() => Condition.Any());
        Assert.Throws<ArgumentNullException>(() => Condition.All(Condition.IsNull("a"), null!));
        Assert.Throws<ArgumentNullException>(() => Condition.Not(null!));
    }

    [Fact]
    public void The_explicit_form_parses_with_the_platform_parser()
    {
        var (_, model) = Fixture.Build(Path.Combine(Fixture.Root, "rowfilters"));
        var product = model.FindEntity("Catalogue.Product")!;
        var condition = Condition.All(Condition.Ne("status", "Draft"), Condition.Any(Condition.Contains("title", "lamp"), Condition.IsNull("title")),
            Condition.Not(Condition.In("status", "Active")));
        var parsed = ConditionJson.Parse(condition.ToJson(), path => product.Field(path));
        Assert.True(parsed.Ok, string.Join("; ", parsed.Errors.Select(e => e.Where + " " + e.Message)));
        var bad = ConditionJson.Parse(Condition.Eq("tenant", "A").ToJson(), path => product.Field(path));
        Assert.False(bad.Ok);
    }

    // The row filter input

    [Fact]
    public void Input_round_trips_with_sorted_distinct_roles_and_a_null_user()
    {
        var input = new RowFilterInput("Catalogue.ProductsForRole", "Catalogue.Product", "sales.dev", ["Sales", "Manager", "Sales"]);
        const string json = """{"contract":"Catalogue.ProductsForRole","kind":"rowFilter","entity":"Catalogue.Product","user":"sales.dev","roles":["Manager","Sales"]}""";
        Assert.Equal(json, input.ToString());
        Assert.Equal(json, input.ToJson().GetRawText());
        Assert.Equal(json, RowFilterInput.FromJson(input.ToJson()).ToString());
        var none = new RowFilterInput("Catalogue.ProductsForRole", "Catalogue.Product", null, []);
        Assert.Equal("""{"contract":"Catalogue.ProductsForRole","kind":"rowFilter","entity":"Catalogue.Product","user":null,"roles":[]}""", none.ToString());
        Assert.Null(RowFilterInput.FromJson(none.ToJson()).User);
        var context = input.ToContext();
        Assert.Equal(("Catalogue.Product", "sales.dev"), (context.Entity, context.User));
        Assert.True(context.HasRole("Sales"));
        Assert.False(context.HasRole("sales"));
    }

    public static IEnumerable<object[]> MalformedInputs()
    {
        const string ok = "\"contract\":\"C.F\",\"kind\":\"rowFilter\",\"entity\":\"C.P\",\"user\":null,\"roles\":[]";
        yield return ["[]"];
        yield return ["{}"];
        yield return ["{" + ok + ",\"extra\":1}"];
        yield return ["{" + ok + ",\"user\":null}"];
        yield return ["{\"kind\":\"rowFilter\",\"entity\":\"C.P\",\"user\":null,\"roles\":[]}"];
        yield return ["{\"contract\":\"C.F\",\"entity\":\"C.P\",\"user\":null,\"roles\":[]}"];
        yield return ["{\"contract\":\"C.F\",\"kind\":\"rule\",\"entity\":\"C.P\",\"user\":null,\"roles\":[]}"];
        yield return ["{\"contract\":\"C.F\",\"kind\":\"rowFilter\",\"user\":null,\"roles\":[]}"];
        yield return ["{\"contract\":\"C.F\",\"kind\":\"rowFilter\",\"entity\":\"C.P\",\"roles\":[]}"];
        yield return ["{\"contract\":\"C.F\",\"kind\":\"rowFilter\",\"entity\":\"C.P\",\"user\":null}"];
        yield return ["{\"contract\":\"C.F\",\"kind\":\"rowFilter\",\"entity\":\"C.P\",\"user\":3,\"roles\":[]}"];
        yield return ["{\"contract\":\"C.F\",\"kind\":\"rowFilter\",\"entity\":\"C.P\",\"user\":null,\"roles\":\"Sales\"}"];
        yield return ["{\"contract\":\"C.F\",\"kind\":\"rowFilter\",\"entity\":\"C.P\",\"user\":null,\"roles\":[1]}"];
        yield return ["{\"contract\":\"C.F\",\"kind\":\"rowFilter\",\"entity\":\"C.P\",\"user\":null,\"roles\":[\"\"]}"];
        yield return ["{\"contract\":\"\",\"kind\":\"rowFilter\",\"entity\":\"C.P\",\"user\":null,\"roles\":[]}"];
    }

    [Theory]
    [MemberData(nameof(MalformedInputs))]
    public void Malformed_inputs_are_wire_errors(string json)
    {
        using var doc = JsonDocument.Parse(json);
        Assert.Throws<WireFormatException>(() => RowFilterInput.FromJson(doc.RootElement));
    }

    // The result

    [Fact]
    public void Result_round_trips_with_a_condition_and_with_none()
    {
        var withCondition = InvocationResult.ForRowFilter("Catalogue.ProductsForRole", Parse(Condition.Ne("status", "Draft").ToJson()));
        const string json = """{"contract":"Catalogue.ProductsForRole","kind":"rowFilter","condition":{"field":"status","op":"ne","value":"Draft"}}""";
        Assert.Equal(json, withCondition.ToJson());
        var back = InvocationResult.FromJson(json);
        Assert.Equal(ContractKind.RowFilter, back.Kind);
        Assert.Equal("""{"field":"status","op":"ne","value":"Draft"}""", back.Condition!.Value.GetRawText());
        Assert.Equal(json, back.ToJson());
        Assert.Null(back.Failure);

        var none = InvocationResult.ForRowFilter("Catalogue.ProductsForRole", null);
        const string noneJson = """{"contract":"Catalogue.ProductsForRole","kind":"rowFilter","condition":null}""";
        Assert.Equal(noneJson, none.ToJson());
        var noneBack = InvocationResult.FromJson(noneJson);
        Assert.Null(noneBack.Condition);
        Assert.Null(noneBack.Failure);
        Assert.Equal(ContractKind.RowFilter, noneBack.Kind);
        Assert.Equal(noneJson, noneBack.ToJson());
        // A JSON null element is the same as no condition.
        Assert.Equal(noneJson, InvocationResult.ForRowFilter("Catalogue.ProductsForRole", Parse("null")).ToJson());
    }

    [Fact]
    public void A_row_filter_failure_has_the_kind_and_no_condition()
    {
        var failure = InvocationResult.ForFailure("Catalogue.ProductsForRole", ContractKind.RowFilter, "Contract 'Catalogue.ProductsForRole' failed: boom");
        const string json = """{"contract":"Catalogue.ProductsForRole","kind":"rowFilter","failure":"Contract 'Catalogue.ProductsForRole' failed: boom"}""";
        Assert.Equal(json, failure.ToJson());
        var back = InvocationResult.FromJson(json);
        Assert.Equal(ContractKind.RowFilter, back.Kind);
        Assert.Null(back.Condition);
        Assert.Equal("Contract 'Catalogue.ProductsForRole' failed: boom", back.Failure);
    }

    public static IEnumerable<object[]> MalformedResults()
    {
        const string prefix = "{\"contract\":\"C.F\",\"kind\":\"rowFilter\"";
        yield return [prefix + "}"];
        foreach (var condition in new[] { "[]", "\"x\"", "1", "true" })
            yield return [prefix + ",\"condition\":" + condition + "}"];
        foreach (var other in new[] { "\"value\":null", "\"valid\":true,\"errors\":[]", "\"errors\":[]", "\"changes\":{}", "\"writes\":[]", "\"approvers\":[]", "\"failure\":\"boom\"" })
            yield return [prefix + ",\"condition\":null," + other + "}"];
        foreach (var kind in new[] { "calculation", "rule", "commandHandler", "eventHandler", "approverResolver" })
            yield return ["{\"contract\":\"C.F\",\"kind\":\"" + kind + "\",\"condition\":null}"];
        yield return ["{\"contract\":\"C.F\",\"condition\":null}"];
        yield return [prefix + ",\"valid\":true,\"errors\":[]}"];
    }

    [Theory]
    [MemberData(nameof(MalformedResults))]
    public void Malformed_results_are_wire_errors(string json) =>
        Assert.Throws<WireFormatException>(() => InvocationResult.FromJson(json));

    [Fact]
    public void A_condition_that_is_not_an_object_is_refused_by_the_factory()
    {
        Assert.Throws<ArgumentException>(() => InvocationResult.ForRowFilter("C.F", Parse("[]")));
        Assert.Throws<ArgumentException>(() => InvocationResult.ForRowFilter("", null));
    }

    [Fact]
    public void Kind_names_and_schema_rules()
    {
        Assert.Equal("rowFilter", InvocationResult.KindName(ContractKind.RowFilter));
        var schema = new ContractSchema("Catalogue.ProductsForRole", ContractKind.RowFilter, TestSchemas.Product, null);
        Assert.Equal(ContractKind.RowFilter, schema.Kind);
        Assert.Empty(schema.Commands);
        Assert.Null(schema.Targets);
        Assert.Throws<ArgumentException>(() => new ContractSchema("Catalogue.ProductsForRole", ContractKind.RowFilter, TestSchemas.Product, FieldKind.Bool));
        Assert.Throws<ArgumentException>(() => new ContractSchema("Catalogue.ProductsForRole", ContractKind.RowFilter, TestSchemas.Product, null,
            commands: new Dictionary<string, EntitySchema>()));
        Assert.Equal(ContractKind.RowFilter, SchemaMap.Kind(Karu.Metamodel.ContractKind.RowFilter));
    }

    [Fact]
    public void Context_validates_and_copies_its_roles()
    {
        var roles = new HashSet<string> { "Sales" };
        var context = new RowFilterContext("Catalogue.Product", null, roles);
        roles.Add("Manager");
        Assert.False(context.HasRole("Manager"));
        Assert.True(context.HasRole("Sales"));
        Assert.Throws<ArgumentException>(() => new RowFilterContext("", null, roles));
        Assert.Throws<ArgumentNullException>(() => new RowFilterContext("Catalogue.Product", null, null!));
        Assert.Throws<ArgumentException>(() => new RowFilterContext("Catalogue.Product", null, new HashSet<string> { "" }));
    }

    static JsonElement Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.Clone();
    }
}
