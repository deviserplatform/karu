using Karu.Data.Query;
using Karu.Metamodel;

namespace Karu.Data.Tests;

/// <summary>add-sql-queries design D9: <see cref="QueryParams.Parse"/>, its accepted and refused forms and messages.</summary>
public class QueryParamsTests
{
    internal static QueryParamDef Def(string name, FieldType type, bool required = false, string? target = null, string query = "Q")
    {
        var label = new Label($"catalogue.queries.{query}.params.{name}", Naming.LabelText(name));
        var field = target is null
            ? new FieldDef(name, type, Naming.Column(name), label)
            : new FieldDef(name, FieldType.Ref, Naming.ReferenceColumn(name), label,
                target: new ReferenceTarget("Catalogue." + target, Naming.Table("catalogue", target)));
        return new QueryParamDef(name, field, required);
    }

    internal static IReadOnlyDictionary<string, IReadOnlyList<string>> Raw(params (string Name, string Value)[] values) =>
        values.GroupBy(v => v.Name).ToDictionary(g => g.Key, g => (IReadOnlyList<string>)g.Select(v => v.Value).ToList());

    private static (IReadOnlyDictionary<string, object> Values, IReadOnlyList<QueryError> Errors) Parse(
        QueryParamDef def, string text) => QueryParams.Parse("Q", [def], Raw((def.Name, text)));

    private static object Value(QueryParamDef def, string text)
    {
        var (values, errors) = Parse(def, text);
        Assert.Empty(errors);
        return values[def.Name];
    }

    private static string Invalid(QueryParamDef def, string text)
    {
        var (values, errors) = Parse(def, text);
        Assert.Empty(values);
        var e = Assert.Single(errors);
        Assert.Equal(("p." + def.Name, "paramInvalid"), (e.Parameter, e.Code));
        return e.Message;
    }

    [Fact]
    public void String_is_taken_as_it_is()
    {
        var d = Def("text", FieldType.String);
        Assert.Equal(" 0%_\\ ", Value(d, " 0%_\\ "));
    }

    [Theory]
    [InlineData("12", 12L)]
    [InlineData("-3", -3L)]
    [InlineData("0", 0L)]
    [InlineData("007", 7L)]
    public void Int_accepts_whole_numbers(string text, long expected) => Assert.Equal(expected, Value(Def("n", FieldType.Int), text));

    [Theory]
    [InlineData("1.5")]
    [InlineData("12a")]
    [InlineData("+1")]
    [InlineData(" 1")]
    [InlineData("99999999999999999999")]
    public void Int_refuses_anything_else(string text) =>
        Assert.Equal("N needs a whole number.", Invalid(Def("n", FieldType.Int), text));

    [Theory]
    [InlineData("12.50", 12.50)]
    [InlineData("250", 250)]
    [InlineData("-0.5", -0.5)]
    [InlineData("10.505", 10.505)]
    public void Decimal_accepts_invariant_numbers(string text, double expected) =>
        Assert.Equal((decimal)expected, Value(Def("maxPrice", FieldType.Decimal), text));

    [Theory]
    [InlineData("cheap")]
    [InlineData("12,50")]
    [InlineData("1.")]
    [InlineData(".5")]
    [InlineData("1e3")]
    [InlineData("+1")]
    public void Decimal_refuses_anything_else(string text) =>
        Assert.Equal("Max price needs a number such as 12.50.", Invalid(Def("maxPrice", FieldType.Decimal), text));

    [Fact]
    public void Bool_accepts_true_and_false_only()
    {
        var d = Def("live", FieldType.Bool);
        Assert.Equal(true, Value(d, "true"));
        Assert.Equal(false, Value(d, "false"));
        foreach (var bad in new[] { "True", "1", "yes", "TRUE" })
            Assert.Equal("Live needs true or false.", Invalid(d, bad));
    }

    [Fact]
    public void Date_accepts_yyyy_MM_dd_only()
    {
        var d = Def("since", FieldType.Date);
        Assert.Equal(new DateOnly(2026, 1, 31), Value(d, "2026-01-31"));
        foreach (var bad in new[] { "2026-1-31", "31.01.2026", "2026-02-30", "2026-01-31T00:00:00Z", "tomorrow" })
            Assert.Equal("Since needs a date such as 2026-01-31.", Invalid(d, bad));
    }

    [Fact]
    public void Datetime_needs_Z_or_an_offset_and_becomes_UTC()
    {
        var d = Def("after", FieldType.DateTime);
        var utc = Assert.IsType<DateTime>(Value(d, "2026-01-31T09:30:00Z"));
        Assert.Equal((new DateTime(2026, 1, 31, 9, 30, 0), DateTimeKind.Utc), (utc, utc.Kind));
        var offset = Assert.IsType<DateTime>(Value(d, "2026-01-31T10:30:00+01:00"));
        Assert.Equal((new DateTime(2026, 1, 31, 9, 30, 0), DateTimeKind.Utc), (offset, offset.Kind));
        Assert.Equal(new DateTime(2026, 1, 31, 14, 30, 0, DateTimeKind.Utc), Value(d, "2026-01-31T09:30:00-05:00"));
        Assert.Equal(new DateTime(2026, 1, 31, 9, 30, 0, DateTimeKind.Utc), Value(d, "2026-01-31T09:30Z"));
        Assert.Equal(new DateTime(2026, 1, 31, 9, 30, 0, 500, DateTimeKind.Utc), Value(d, "2026-01-31T09:30:00.5Z"));
        foreach (var bad in new[] { "2026-01-31T09:30:00", "2026-01-31", "2026-01-31 09:30:00Z", "2026-01-31T25:00:00Z", "2026-01-31T09:30:00+25:00" })
            Assert.Equal("After needs a date and time such as 2026-01-31T09:30:00Z.", Invalid(d, bad));
    }

    [Fact]
    public void Datetime_beyond_a_millisecond_is_refused_after_converting_to_UTC()
    {
        var d = Def("after", FieldType.DateTime);
        var expected = new DateTime(2026, 3, 1, 0, 0, 0, 1, DateTimeKind.Utc);
        foreach (var ok in new[] { "2026-03-01T00:00:00.001Z", "2026-03-01T00:00:00.0010000Z", "2026-03-01T01:00:00.0010000+01:00", "2026-02-28T19:00:00.001-05:00" })
            Assert.Equal(expected, Value(d, ok));
        foreach (var bad in new[] { "2026-03-01T00:00:00.0005Z", "2026-03-01T00:00:00.0000001Z", "2026-03-01T00:00:00.0010001Z", "2026-03-01T01:00:00.0010001+01:00" })
            Assert.Equal("After needs a date and time such as 2026-01-31T09:30:00Z.", Invalid(d, bad));
        // Outside 0001..9999 once converted to UTC: refused, never thrown.
        foreach (var bad in new[] { "0001-01-01T00:00:00+01:00", "9999-12-31T23:59:59-01:00", "0000-12-31T23:59:59Z" })
            Assert.Equal("After needs a date and time such as 2026-01-31T09:30:00Z.", Invalid(d, bad));
    }

    [Fact]
    public void Ref_accepts_a_positive_whole_number_and_names_the_target()
    {
        var d = Def("brand", FieldType.Ref, target: "Brand");
        Assert.Equal(3L, Value(d, "3"));
        foreach (var bad in new[] { "0", "-1", "1.5", "abc", "+1" })
            Assert.Equal("Brand needs the id of a brand.", Invalid(d, bad));
    }

    [Fact]
    public void Ref_message_uses_the_target_entity_label_lower_cased()
    {
        var entity = new EntityDef("catalogue", "ProductGroup", [new FieldDef("name", FieldType.String, "name", Label.ForField("catalogue", "ProductGroup", "name"))]);
        var model = new AppModel("t", "T", [new FeatureDef("catalogue", "Catalogue", [entity], [])], new DataSourceDef("default", "sqlite", null));
        var d = Def("group", FieldType.Ref, target: "ProductGroup");
        var (_, withModel) = QueryParams.Parse("Q", [d], Raw(("group", "x")), model);
        Assert.Equal("Group needs the id of a product group.", Assert.Single(withModel).Message);
        var (_, without) = QueryParams.Parse("Q", [d], Raw(("group", "x")));
        Assert.Equal("Group needs the id of a productgroup.", Assert.Single(without).Message); // no model: the entity name
    }

    [Fact]
    public void Empty_value_is_absent()
    {
        var optional = Def("maxPrice", FieldType.Decimal);
        var (values, errors) = Parse(optional, "");
        Assert.Empty(values);
        Assert.Empty(errors);
        var (none, absent) = QueryParams.Parse("Q", [optional], Raw());
        Assert.Empty(none);
        Assert.Empty(absent);
    }

    [Fact]
    public void Required_parameter_missing_or_empty_is_paramRequired()
    {
        var d = Def("brand", FieldType.Ref, required: true, target: "Brand");
        foreach (var raw in new[] { Raw(), Raw(("brand", "")) })
        {
            var (values, errors) = QueryParams.Parse("Q", [d], raw);
            Assert.Empty(values);
            var e = Assert.Single(errors);
            Assert.Equal(("p.brand", "paramRequired", "Brand is required."), (e.Parameter, e.Code, e.Message));
        }
    }

    [Fact]
    public void Value_errors_are_returned_all_at_once_in_declaration_order()
    {
        var defs = new[]
        {
            Def("a", FieldType.Int, required: true), Def("b", FieldType.Date), Def("c", FieldType.Bool), Def("d", FieldType.String),
        };
        var (values, errors) = QueryParams.Parse("Q", defs, Raw(("b", "x"), ("c", "true"), ("d", "ok")));
        Assert.Equal(true, values["c"]);
        Assert.Equal("ok", values["d"]);
        Assert.Equal([("p.a", "paramRequired"), ("p.b", "paramInvalid")], errors.Select(e => (e.Parameter, e.Code)));
    }

    [Fact]
    public void Unknown_parameter_lists_the_declared_names()
    {
        var defs = new[] { Def("maxPrice", FieldType.Decimal), Def("brand", FieldType.Ref, target: "Brand") };
        var (_, errors) = QueryParams.Parse("ProductList", defs, Raw(("minPrice", "1")));
        var e = Assert.Single(errors);
        Assert.Equal(("p.minPrice", "unknownParam", "Unknown parameter 'minPrice' of query ProductList. Parameters: maxPrice, brand."),
            (e.Parameter, e.Code, e.Message));
    }

    [Fact]
    public void Unknown_parameter_of_a_query_without_parameters()
    {
        var (_, errors) = QueryParams.Parse("AllProducts", [], Raw(("x", "1")));
        var e = Assert.Single(errors);
        Assert.Equal(("p.x", "unknownParam", "Unknown parameter 'x' of query AllProducts. The query has no parameters."),
            (e.Parameter, e.Code, e.Message));
    }

    [Fact]
    public void Repeated_parameter_is_paramRepeated_with_the_count()
    {
        var (_, errors) = QueryParams.Parse("Q", [Def("maxPrice", FieldType.Decimal)], Raw(("maxPrice", "1"), ("maxPrice", "2"), ("maxPrice", "3")));
        var e = Assert.Single(errors);
        Assert.Equal(("p.maxPrice", "paramRepeated", "Give p.maxPrice once; this request gives it 3 times."), (e.Parameter, e.Code, e.Message));
        // Even when every value is empty, giving a name twice is a request-shape error.
        var (_, empties) = QueryParams.Parse("Q", [Def("maxPrice", FieldType.Decimal)], Raw(("maxPrice", ""), ("maxPrice", "")));
        Assert.Equal("paramRepeated", Assert.Single(empties).Code);
    }

    [Fact]
    public void Shape_errors_are_returned_alone()
    {
        var defs = new[] { Def("a", FieldType.Int, required: true), Def("b", FieldType.Int) };
        var (values, errors) = QueryParams.Parse("Q", defs, Raw(("b", "x"), ("b", "y"), ("zzz", "1"), ("aaa", "1")));
        Assert.Empty(values);
        // Sorted by name; the missing required a and the bad value of b are not reported.
        Assert.Equal([("p.aaa", "unknownParam"), ("p.b", "paramRepeated"), ("p.zzz", "unknownParam")],
            errors.Select(e => (e.Parameter, e.Code)));
        Assert.All(errors, e => Assert.True(QueryParams.IsShapeError(e)));
    }

    [Fact]
    public void Values_are_typed_as_documented()
    {
        var defs = new[]
        {
            Def("s", FieldType.String), Def("i", FieldType.Int), Def("d", FieldType.Decimal), Def("b", FieldType.Bool),
            Def("dt", FieldType.Date), Def("ts", FieldType.DateTime), Def("r", FieldType.Ref, target: "Brand"),
        };
        var (values, errors) = QueryParams.Parse("Q", defs,
            Raw(("s", "x"), ("i", "1"), ("d", "1.5"), ("b", "false"), ("dt", "2026-01-31"), ("ts", "2026-01-31T09:30:00Z"), ("r", "9")));
        Assert.Empty(errors);
        Assert.Equal(
            [typeof(string), typeof(long), typeof(decimal), typeof(bool), typeof(DateOnly), typeof(DateTime), typeof(long)],
            defs.Select(d => values[d.Name].GetType()));
    }
}
