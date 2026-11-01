using System.Globalization;
using System.Text.Json.Nodes;
using Karu.Metamodel;

namespace Karu.Ui;

/// <summary>
/// The explicit JSON form of a view condition for metadata (design D8): <c>{ field, op, value }</c> (no <c>value</c>
/// for <c>isNull</c>, an array for <c>in</c>), <c>{ all: [...] }</c>, <c>{ any: [...] }</c> and <c>{ not: {...} }</c>.
/// Values: text and enum as strings, int as a number, decimal as an invariant string, bool, date <c>yyyy-MM-dd</c>,
/// datetime ISO 8601 UTC with <c>Z</c>. For review (<c>karu ui</c>); the renderer does not interpret it.
/// </summary>
public static class ViewWhere
{
    /// <summary>The explicit form of <paramref name="condition"/>; an unknown condition or value type throws
    /// <see cref="ArgumentException"/>.</summary>
    public static JsonObject From(ConditionDef condition) => condition switch
    {
        CondCompare c => Compare(c),
        CondAll a => new JsonObject { ["all"] = Items(a.Items) },
        CondAny a => new JsonObject { ["any"] = Items(a.Items) },
        CondNot n => new JsonObject { ["not"] = From(n.Inner) },
        _ => throw new ArgumentException($"Condition {condition.GetType().Name} has no metadata form"),
    };

    /// <summary>The ADR-0002 name of an operator, e.g. <c>startsWith</c>.</summary>
    public static string OpName(CondOp op) => op switch
    {
        CondOp.Eq => "eq",
        CondOp.Ne => "ne",
        CondOp.Lt => "lt",
        CondOp.Le => "le",
        CondOp.Gt => "gt",
        CondOp.Ge => "ge",
        CondOp.In => "in",
        CondOp.Contains => "contains",
        CondOp.StartsWith => "startsWith",
        CondOp.IsNull => "isNull",
        _ => throw new ArgumentException($"Operator {op} has no name"),
    };

    private static JsonArray Items(IEnumerable<ConditionDef> items) => new([.. items.Select(i => (JsonNode)From(i))]);

    private static JsonObject Compare(CondCompare c)
    {
        var result = new JsonObject { ["field"] = c.Path, ["op"] = OpName(c.Op) };
        if (c.Op == CondOp.IsNull) return result;
        if (c.Op == CondOp.In)
        {
            var items = c.Value as System.Collections.IEnumerable
                ?? throw new ArgumentException($"Condition on {c.Path} uses 'in' without a list");
            result["value"] = new JsonArray([.. items.Cast<object?>().Select(v => Value(c.Path, v))]);
        }
        else
        {
            result["value"] = Value(c.Path, c.Value);
        }
        return result;
    }

    private static JsonNode Value(string path, object? value) => value switch
    {
        string s => JsonValue.Create(s),
        long l => JsonValue.Create(l),
        int i => JsonValue.Create(i),
        decimal d => JsonValue.Create(Plain(d)),
        bool b => JsonValue.Create(b),
        DateOnly date => JsonValue.Create(date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
        DateTime dt => JsonValue.Create(Utc(dt)),
        DateTimeOffset dto => JsonValue.Create(Utc(dto.UtcDateTime)),
        _ => throw new ArgumentException($"Condition on {path} has a value of type {value?.GetType().Name ?? "null"}, which has no metadata form"),
    };

    /// <summary>ISO 8601 in UTC with <c>Z</c>, fractional seconds only when present: 2026-01-31T09:30:00Z.</summary>
    private static string Utc(DateTime dt)
    {
        var utc = dt.Kind == DateTimeKind.Local ? dt.ToUniversalTime() : DateTime.SpecifyKind(dt, DateTimeKind.Utc);
        return utc.ToString("yyyy-MM-dd'T'HH:mm:ss.FFFFFFF", CultureInfo.InvariantCulture) + "Z";
    }

    /// <summary>Invariant decimal text without trailing zeros, as metadata decimals elsewhere: 1000.00 → "1000".</summary>
    private static string Plain(decimal d) => (d / 1.0000000000000000000000000000m).ToString(CultureInfo.InvariantCulture);
}
