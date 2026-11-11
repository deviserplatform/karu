using Karu.Metamodel;

namespace Karu.Metamodel.Tests;

/// <summary>"Shared cases", server part: every case of tests/shared/condition-cases.json through
/// <see cref="ConditionEvaluator"/>, plus the semantics the cases cannot express (types, kinds, three-valued result).</summary>
public class ConditionEvaluatorTests
{
    public static IEnumerable<object[]> CaseNames => SharedConditionCases.Names;

    [Theory]
    [MemberData(nameof(CaseNames))]
    public void Shared_case(string name)
    {
        var c = SharedConditionCases.Find(name);
        var parsed = ConditionJson.Parse(c.Condition, SharedConditionCases.FieldOf);
        Assert.True(parsed.Ok, string.Join("; ", parsed.Errors));
        Assert.Equal(c.Expected, ConditionEvaluator.Holds(parsed.Condition!, p => SharedConditionCases.Typed(c.Record, p)));
    }

    [Fact]
    public void Case_file_has_unique_names_and_both_outcomes()
    {
        var names = SharedConditionCases.All.Select(c => c.Name).ToList();
        Assert.Equal(names.Count, names.Distinct(StringComparer.Ordinal).Count());
        Assert.True(names.Count >= 40);
        Assert.Contains(SharedConditionCases.All, c => c.Expected);
        Assert.Contains(SharedConditionCases.All, c => !c.Expected);
    }

    [Fact]
    public void Case_file_covers_every_operator_and_combinator_and_field_type()
    {
        var ops = new HashSet<string>();
        var fields = new HashSet<string>();
        void Walk(System.Text.Json.JsonElement e)
        {
            if (e.TryGetProperty("all", out var all)) foreach (var i in all.EnumerateArray()) Walk(i);
            else if (e.TryGetProperty("any", out var any)) foreach (var i in any.EnumerateArray()) Walk(i);
            else if (e.TryGetProperty("not", out var not)) { ops.Add("not"); Walk(not); }
            else { ops.Add(e.GetProperty("op").GetString()!); fields.Add(e.GetProperty("field").GetString()!); }
            if (e.TryGetProperty("all", out _)) ops.Add("all");
            if (e.TryGetProperty("any", out _)) ops.Add("any");
        }
        foreach (var c in SharedConditionCases.All) Walk(c.Condition);
        Assert.Equal(["all", "any", "contains", "eq", "ge", "gt", "in", "isNull", "le", "lt", "ne", "not", "startsWith"], ops.Order(StringComparer.Ordinal));
        Assert.Equal(SharedConditionCases.Fields.Keys.Order(StringComparer.Ordinal), fields.Order(StringComparer.Ordinal));
    }

    private static bool? Eval(ConditionDef c, params (string Path, object? Value)[] values) =>
        ConditionEvaluator.Evaluate(c, p => values.FirstOrDefault(v => v.Path == p).Value);

    [Fact]
    public void Evaluate_is_three_valued_and_Holds_treats_unknown_as_false()
    {
        var unknown = new CondCompare("qty", CondOp.Eq, 1L);
        Assert.Null(Eval(unknown));
        Assert.False(ConditionEvaluator.Holds(unknown, _ => null));
        Assert.Null(Eval(new CondNot(unknown)));
        Assert.Null(Eval(new CondAll([unknown, new CondCompare("name", CondOp.IsNull, null)])));
        Assert.False(Eval(new CondAll([unknown, new CondCompare("name", CondOp.Eq, "a")]), ("name", "b")));
        Assert.True(Eval(new CondAny([unknown, new CondCompare("name", CondOp.Eq, "a")]), ("name", "a")));
        Assert.Null(Eval(new CondAny([unknown, new CondCompare("name", CondOp.Eq, "a")]), ("name", "b")));
        Assert.True(Eval(new CondNot(new CondAll([unknown, new CondCompare("name", CondOp.Eq, "a")])), ("name", "b")));
    }

    [Fact]
    public void IsNull_is_never_unknown_and_a_false_value_means_not_empty_as_in_SQL()
    {
        Assert.True(Eval(new CondCompare("x", CondOp.IsNull, null)));
        Assert.False(Eval(new CondCompare("x", CondOp.IsNull, null), ("x", 1L)));
        Assert.False(Eval(new CondCompare("x", CondOp.IsNull, false)));
        Assert.True(Eval(new CondCompare("x", CondOp.IsNull, false), ("x", 1L)));
    }

    [Fact]
    public void Integers_of_any_width_compare_numerically_and_with_decimals()
    {
        Assert.True(Eval(new CondCompare("n", CondOp.Eq, 5L), ("n", 5)));
        Assert.True(Eval(new CondCompare("n", CondOp.Lt, 10L), ("n", (short)5)));
        Assert.True(Eval(new CondCompare("n", CondOp.Eq, 5L), ("n", 5.00m)));
        Assert.True(Eval(new CondCompare("n", CondOp.In, new List<object> { 1L, 2L }), ("n", 2)));
    }

    [Fact]
    public void Datetimes_compare_as_instants_whatever_their_kind_or_offset()
    {
        var utc = new DateTime(2026, 1, 31, 9, 30, 0, DateTimeKind.Utc);
        Assert.True(Eval(new CondCompare("t", CondOp.Eq, utc), ("t", new DateTimeOffset(2026, 1, 31, 10, 30, 0, TimeSpan.FromHours(1)))));
        Assert.True(Eval(new CondCompare("t", CondOp.Eq, utc), ("t", utc.ToLocalTime())));
        Assert.True(Eval(new CondCompare("t", CondOp.Eq, utc), ("t", DateTime.SpecifyKind(utc, DateTimeKind.Unspecified))));
        Assert.True(Eval(new CondCompare("t", CondOp.Lt, utc.AddTicks(1)), ("t", utc)));
    }

    [Fact]
    public void Strings_compare_by_code_point_not_by_UTF16_unit()
    {
        var astral = "\U0001F600";
        var bmp = "\uff5e";
        Assert.Equal(-1, Math.Sign(string.CompareOrdinal(astral, bmp))); // what a UTF-16 compare would say
        Assert.True(Eval(new CondCompare("s", CondOp.Gt, bmp), ("s", astral)));
        Assert.True(Eval(new CondCompare("s", CondOp.Lt, "ab"), ("s", "a")));
        Assert.True(Eval(new CondCompare("s", CondOp.Lt, "a"), ("s", "Z")));
        Assert.True(Eval(new CondCompare("s", CondOp.Eq, "\U0001F600"), ("s", "\U0001F600")));
    }

    [Fact]
    public void Folding_touches_ASCII_letters_only()
    {
        Assert.True(Eval(new CondCompare("s", CondOp.Contains, "ABC"), ("s", "xabcx")));
        Assert.False(Eval(new CondCompare("s", CondOp.Contains, "äbc"), ("s", "ÄBC")));
        Assert.False(Eval(new CondCompare("s", CondOp.StartsWith, "ı"), ("s", "I"))); // dotless i
        Assert.False(Eval(new CondCompare("s", CondOp.Contains, "K"), ("s", "\u212A"))); // Kelvin sign does not fold to k
    }

    [Fact]
    public void Incompatible_types_are_a_programming_error()
    {
        Assert.Throws<InvalidOperationException>(() => Eval(new CondCompare("n", CondOp.Eq, "5"), ("n", 5L)));
        Assert.Throws<InvalidOperationException>(() => Eval(new CondCompare("b", CondOp.Lt, true), ("b", false)));
        Assert.Throws<InvalidOperationException>(() => Eval(new CondCompare("n", CondOp.Contains, "5"), ("n", 5L)));
        Assert.Throws<InvalidOperationException>(() => Eval(new CondCompare("d", CondOp.Eq, new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc)), ("d", new DateOnly(2026, 1, 1))));
        Assert.Throws<InvalidOperationException>(() => Eval(new CondCompare("n", CondOp.In, 5L), ("n", 5L)));
        Assert.Throws<ArgumentNullException>(() => ConditionEvaluator.Holds(null!, _ => null));
    }

    [Fact]
    public void Value_parts_are_asked_by_their_path()
    {
        var asked = new List<string>();
        var holds = ConditionEvaluator.Holds(new CondCompare("billing.city", CondOp.Eq, "Oslo"), p => { asked.Add(p); return "Oslo"; });
        Assert.True(holds);
        Assert.Equal(["billing.city"], asked);
    }

    [Fact]
    public void Every_leaf_is_read_at_most_once()
    {
        var counts = new Dictionary<string, int>();
        var tree = new CondAll([new CondCompare("a", CondOp.Eq, 1L), new CondCompare("b", CondOp.Eq, 1L)]);
        ConditionEvaluator.Holds(tree, p => { counts[p] = counts.GetValueOrDefault(p) + 1; return 1L; });
        Assert.All(counts.Values, n => Assert.Equal(1, n));
    }
}
