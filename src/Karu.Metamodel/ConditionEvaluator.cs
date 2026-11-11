namespace Karu.Metamodel;

/// <summary>
/// In-memory evaluation of a <see cref="ConditionDef"/> with the semantics SQL gives it on every provider
/// (add-conditions-audit-row-filter design D3; the browser port in <c>core/conditions.ts</c> mirrors this file):
/// <list type="bullet">
/// <item>Kleene three-valued logic. A comparison whose field is empty (<c>null</c>) is unknown, except
/// <see cref="CondOp.IsNull"/>, which is true or false. <c>not</c> of unknown is unknown; <c>all</c> is false when any
/// item is false, else unknown when any is unknown; <c>any</c> is true when any item is true, else unknown when any
/// is unknown. The final unknown is false (<see cref="Holds"/>). So <c>ne</c> and <c>not</c> never match an empty field.</item>
/// <item>Strings (text and enum) compare by Unicode code point, which is UTF-8 byte order: SQLite BINARY and
/// PostgreSQL <c>COLLATE "C"</c>. <c>contains</c> and <c>startsWith</c> fold the ASCII letters A–Z only (Ä never
/// folds to ä) and treat <c>%</c>, <c>_</c> and <c>\</c> literally. An empty search text matches every non-null value.</item>
/// <item>Numbers (int, id, reference as <see cref="long"/>; <see cref="decimal"/>) compare numerically, so 1.0 equals
/// 1.00; dates compare as <see cref="DateOnly"/>; datetimes as instants (<see cref="DateTime"/> of kind Local is
/// converted, Unspecified is taken as UTC; <see cref="DateTimeOffset"/> is accepted).</item>
/// </list>
/// A comparison between incompatible types (a string against a number, an ordering on bool) is a programming error and
/// throws <see cref="InvalidOperationException"/>; conditions from the builder or <see cref="ConditionJson"/> are
/// typed by their field, so they never do.
/// </summary>
public static class ConditionEvaluator
{
    /// <summary>True when <paramref name="condition"/> holds; unknown counts as false. <paramref name="valueOf"/>
    /// returns the typed value of a field path of the condition (null when empty): string for string and enum, long for
    /// int, id and ref (any integer type is accepted), decimal, bool, DateOnly, DateTime in UTC. A value part of a value
    /// field is asked as <c>billing.city</c>.</summary>
    public static bool Holds(ConditionDef condition, Func<string, object?> valueOf) => Evaluate(condition, valueOf) == true;

    /// <summary>The three-valued result: true, false or null (unknown).</summary>
    public static bool? Evaluate(ConditionDef condition, Func<string, object?> valueOf)
    {
        ArgumentNullException.ThrowIfNull(condition);
        ArgumentNullException.ThrowIfNull(valueOf);
        return Eval(condition, valueOf);
    }

    private static bool? Eval(ConditionDef c, Func<string, object?> valueOf)
    {
        switch (c)
        {
            case CondNot n:
                return Eval(n.Inner, valueOf) is { } inner ? !inner : null;
            case CondAll a:
            {
                var unknown = false;
                foreach (var item in a.Items)
                {
                    var r = Eval(item, valueOf);
                    if (r == false) return false;
                    if (r == null) unknown = true;
                }
                return unknown ? null : true;
            }
            case CondAny a:
            {
                var unknown = false;
                foreach (var item in a.Items)
                {
                    var r = Eval(item, valueOf);
                    if (r == true) return true;
                    if (r == null) unknown = true;
                }
                return unknown ? null : false;
            }
            case CondCompare cmp:
                return Compare(cmp, valueOf(cmp.Path));
            default:
                throw new NotSupportedException(c.GetType().Name);
        }
    }

    private static bool? Compare(CondCompare c, object? actual)
    {
        // Mirrors QueryResolver: IsNull with Value false means "is not empty".
        if (c.Op == CondOp.IsNull) return (actual is null) == (c.Value is not false);
        if (actual is null) return null;

        switch (c.Op)
        {
            case CondOp.In:
                if (c.Value is not System.Collections.IEnumerable list || c.Value is string)
                    throw new InvalidOperationException($"'in' on '{c.Path}' needs a list.");
                foreach (var item in list)
                    if (Order(c.Path, actual, item) == 0) return true;
                return false;
            case CondOp.Contains:
                return Fold(Text(c, actual)).Contains(Fold(Text(c, c.Value)), StringComparison.Ordinal);
            case CondOp.StartsWith:
                return Fold(Text(c, actual)).StartsWith(Fold(Text(c, c.Value)), StringComparison.Ordinal);
            case CondOp.Eq: return Order(c.Path, actual, c.Value) == 0;
            case CondOp.Ne: return Order(c.Path, actual, c.Value) != 0;
            case CondOp.Lt: return Order(c.Path, actual, c.Value, ordering: true) < 0;
            case CondOp.Le: return Order(c.Path, actual, c.Value, ordering: true) <= 0;
            case CondOp.Gt: return Order(c.Path, actual, c.Value, ordering: true) > 0;
            case CondOp.Ge: return Order(c.Path, actual, c.Value, ordering: true) >= 0;
            default: throw new NotSupportedException(c.Op.ToString());
        }
    }

    private static string Text(CondCompare c, object? v) =>
        v as string ?? throw new InvalidOperationException($"'{c.Op}' on '{c.Path}' needs text values.");

    /// <summary>Lower-cases A–Z only.</summary>
    private static string Fold(string s)
    {
        var needs = false;
        foreach (var ch in s)
            if (ch is >= 'A' and <= 'Z') { needs = true; break; }
        if (!needs) return s;
        return string.Create(s.Length, s, static (span, src) =>
        {
            for (var i = 0; i < src.Length; i++)
                span[i] = src[i] is >= 'A' and <= 'Z' ? (char)(src[i] + 32) : src[i];
        });
    }

    private static int Order(string path, object a, object? b, bool ordering = false)
    {
        if (b is null) throw new InvalidOperationException($"Condition on '{path}' compares with an empty value; use isNull.");
        switch (a)
        {
            case string sa when b is string sb:
                return CodePoints(sa, sb);
            case bool ba when b is bool bb:
                if (ordering) throw new InvalidOperationException($"Ordering does not apply to bool field '{path}'.");
                return ba == bb ? 0 : 1;
            case DateOnly da when b is DateOnly db:
                return da.CompareTo(db);
        }
        if (IsInteger(a) && IsInteger(b)) return ToLong(a).CompareTo(ToLong(b));
        if (IsNumber(a) && IsNumber(b)) return ToDecimal(a).CompareTo(ToDecimal(b));
        if (Instant(a) is { } ia && Instant(b) is { } ib) return ia.CompareTo(ib);
        throw new InvalidOperationException($"Condition on '{path}' compares a {a.GetType().Name} with a {b.GetType().Name}.");
    }

    /// <summary>Unicode code point order, which equals UTF-8 byte order (UTF-16 code unit order differs for
    /// characters above U+FFFF against U+E000–U+FFFF).</summary>
    private static int CodePoints(string a, string b)
    {
        int i = 0, j = 0;
        while (i < a.Length && j < b.Length)
        {
            var (ca, la) = At(a, i);
            var (cb, lb) = At(b, j);
            if (ca != cb) return ca < cb ? -1 : 1;
            i += la;
            j += lb;
        }
        return (a.Length - i).CompareTo(b.Length - j) switch { < 0 => -1, > 0 => 1, _ => 0 };
    }

    private static (int CodePoint, int Length) At(string s, int i) =>
        char.IsHighSurrogate(s[i]) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1])
            ? (char.ConvertToUtf32(s[i], s[i + 1]), 2)
            : (s[i], 1);

    private static bool IsInteger(object v) => v is long or int or short or byte or sbyte or ushort or uint;
    private static bool IsNumber(object v) => IsInteger(v) || v is decimal;
    private static long ToLong(object v) => Convert.ToInt64(v, System.Globalization.CultureInfo.InvariantCulture);
    private static decimal ToDecimal(object v) => v is decimal d ? d : ToLong(v);

    private static DateTime? Instant(object v) => v switch
    {
        DateTime dt => dt.Kind == DateTimeKind.Local ? dt.ToUniversalTime() : DateTime.SpecifyKind(dt, DateTimeKind.Utc),
        DateTimeOffset dto => dto.UtcDateTime,
        _ => null,
    };
}
