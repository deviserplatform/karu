using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Karu.Metamodel;

/// <summary>One problem found by <see cref="ConditionJson"/>: <see cref="Where"/> is a JSON path into the parsed
/// condition (<c>$.all[1].value</c>), <see cref="Message"/> says what is wrong.</summary>
public sealed record ConditionJsonError(string Where, string Message)
{
    public override string ToString() => $"{Where}: {Message}";
}

/// <summary>The outcome of <see cref="ConditionJson.Parse(JsonElement, Func{string, FieldDef?})"/>:
/// <see cref="Condition"/> when <see cref="Errors"/> is empty, else null.</summary>
public sealed record ConditionParseResult(ConditionDef? Condition, IReadOnlyList<ConditionJsonError> Errors)
{
    public bool Ok => Condition is not null && Errors.Count == 0;
}

/// <summary>
/// Parses the explicit JSON form of a condition into a <see cref="ConditionDef"/> (add-conditions-audit-row-filter
/// design D3): <c>{ "field", "op", "value" }</c> (no <c>value</c> for <c>isNull</c>, an array for <c>in</c>),
/// <c>{ "all": [...] }</c>, <c>{ "any": [...] }</c>, <c>{ "not": {...} }</c>. No shorthand. It accepts exactly what
/// <c>Karu.Ui.ViewWhere</c> and the SDK's <c>Condition.ToJson()</c> emit. Values are in API JSON form: string and enum
/// as strings, int, id and ref as whole numbers (a uuid or string id or reference as its canonical key text: a JSON string,
/// never a number), decimal as a string or a number, bool, date <c>yyyy-MM-dd</c>,
/// datetime ISO 8601 with <c>Z</c> (or a numeric offset), converted to UTC. Never throws for bad input: problems are
/// returned, all of them where possible.
/// <para>Checked here per terminal field (given by the caller's <c>fieldOf</c>): the path resolves (<c>fieldOf</c>
/// returns non-null), it is not a whole value field, not <c>deletedAt</c>, not a computed field without a column, the
/// operator fits the type (string: every operator; int, decimal, date, datetime: eq ne lt le gt ge in isNull; enum: eq
/// ne in isNull with declared values; bool: eq ne isNull; ref and id: eq ne in isNull with whole numbers) and the
/// value converts. Left to the caller: how a path walks reference chains and value parts (it is inside
/// <c>fieldOf</c>), and any policy beyond the field (for example which entities a path may reach).</para>
/// </summary>
public static class ConditionJson
{
    private const int MaxDepth = 32;

    private static readonly Regex DateTimeText = new(
        @"^\d{4}-\d\d-\d\dT\d\d:\d\d(:\d\d(\.\d+)?)?(Z|[+-]\d\d:\d\d)$", RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex UuidText = new(
        "^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$", RegexOptions.CultureInvariant | RegexOptions.Compiled);

    /// <summary>The key type held by an id field or a reference field (its target's); null for any other field.</summary>
    private static KeyType? KeyOf(FieldDef f) => f.Type switch
    {
        FieldType.Id => f.KeyType,
        FieldType.Ref => f.Target?.KeyType,
        _ => null,
    };

    private static readonly Dictionary<string, CondOp> Ops = new(StringComparer.Ordinal)
    {
        ["eq"] = CondOp.Eq, ["ne"] = CondOp.Ne, ["lt"] = CondOp.Lt, ["le"] = CondOp.Le, ["gt"] = CondOp.Gt,
        ["ge"] = CondOp.Ge, ["in"] = CondOp.In, ["contains"] = CondOp.Contains, ["startsWith"] = CondOp.StartsWith,
        ["isNull"] = CondOp.IsNull,
    };

    /// <summary>Parses <paramref name="json"/>; <paramref name="fieldOf"/> maps a field path of the filtered entity to
    /// the terminal field (null when the path does not resolve).</summary>
    public static ConditionParseResult Parse(JsonElement json, Func<string, FieldDef?> fieldOf)
    {
        ArgumentNullException.ThrowIfNull(fieldOf);
        var errors = new List<ConditionJsonError>();
        var condition = Read(json, "$", fieldOf, errors, 0);
        return errors.Count == 0 && condition is not null
            ? new ConditionParseResult(condition, [])
            : new ConditionParseResult(null, errors.Count > 0 ? errors : [new("$", "The condition is invalid.")]);
    }

    /// <summary>Parses a <see cref="JsonNode"/> (as <c>ViewWhere.From</c> returns); a null node is an error.</summary>
    public static ConditionParseResult Parse(JsonNode? json, Func<string, FieldDef?> fieldOf)
    {
        if (json is null) return new(null, [new("$", "The condition is missing.")]);
        using var doc = JsonDocument.Parse(json.ToJsonString());
        return Parse(doc.RootElement, fieldOf);
    }

    /// <summary>Parses JSON text; malformed JSON is an error, not an exception.</summary>
    public static ConditionParseResult Parse(string json, Func<string, FieldDef?> fieldOf)
    {
        ArgumentNullException.ThrowIfNull(json);
        try
        {
            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 64 });
            return Parse(doc.RootElement, fieldOf);
        }
        catch (JsonException e)
        {
            return new(null, [new("$", "Not valid JSON: " + e.Message)]);
        }
    }

    private static ConditionDef? Read(JsonElement e, string at, Func<string, FieldDef?> fieldOf, List<ConditionJsonError> errors, int depth)
    {
        if (depth > MaxDepth) return Fail(errors, at, $"The condition is nested deeper than {MaxDepth} levels.");
        if (e.ValueKind != JsonValueKind.Object) return Fail(errors, at, "A condition is an object.");

        var names = e.EnumerateObject().Select(p => p.Name).ToList();
        if (names.Count != names.Distinct(StringComparer.Ordinal).Count()) return Fail(errors, at, "The condition repeats a key.");

        if (names.Contains("all") || names.Contains("any"))
        {
            var key = names.Contains("all") ? "all" : "any";
            if (names.Count != 1) return Fail(errors, at, $"'{key}' stands alone; remove the other keys ({string.Join(", ", names.Where(n => n != key))}).");
            var itemsAt = $"{at}.{key}";
            if (e.GetProperty(key) is not { ValueKind: JsonValueKind.Array } arr) return Fail(errors, itemsAt, $"'{key}' needs a list of conditions.");
            if (arr.GetArrayLength() == 0) return Fail(errors, itemsAt, $"'{key}' needs at least one condition.");
            var items = new List<ConditionDef>();
            var ok = true;
            var i = 0;
            foreach (var item in arr.EnumerateArray())
            {
                if (Read(item, $"{itemsAt}[{i++}]", fieldOf, errors, depth + 1) is { } c) items.Add(c);
                else ok = false;
            }
            if (!ok) return null;
            return key == "all" ? new CondAll(items) : new CondAny(items);
        }

        if (names.Contains("not"))
        {
            if (names.Count != 1) return Fail(errors, at, $"'not' stands alone; remove the other keys ({string.Join(", ", names.Where(n => n != "not"))}).");
            return Read(e.GetProperty("not"), $"{at}.not", fieldOf, errors, depth + 1) is { } inner ? new CondNot(inner) : null;
        }

        if (names.Contains("field") || names.Contains("op")) return ReadCompare(e, names, at, fieldOf, errors);

        return Fail(errors, at, names.Count == 0
            ? "An empty condition; use { field, op, value }, { all }, { any } or { not }."
            : $"Unknown condition shape with keys {string.Join(", ", names)}; use the explicit form {{ field, op, value }}, {{ all }}, {{ any }} or {{ not }}.");
    }

    private static CondCompare? ReadCompare(JsonElement e, List<string> names, string at, Func<string, FieldDef?> fieldOf, List<ConditionJsonError> errors)
    {
        var before = errors.Count;
        foreach (var n in names.Where(n => n is not ("field" or "op" or "value")))
            errors.Add(new($"{at}.{n}", $"Unknown key '{n}'; a comparison has field, op and value."));

        string? path = null;
        if (!e.TryGetProperty("field", out var f)) errors.Add(new($"{at}.field", "A comparison needs 'field'."));
        else if (f.ValueKind != JsonValueKind.String || string.IsNullOrEmpty(f.GetString())) errors.Add(new($"{at}.field", "'field' is a field path as text."));
        else path = f.GetString();

        CondOp? op = null;
        string? opText = null;
        if (!e.TryGetProperty("op", out var o)) errors.Add(new($"{at}.op", "A comparison needs 'op'."));
        else if (o.ValueKind != JsonValueKind.String) errors.Add(new($"{at}.op", "'op' is an operator name as text."));
        else if (!Ops.TryGetValue(o.GetString()!, out var parsed))
            errors.Add(new($"{at}.op", $"Unknown operator '{o.GetString()}'. Use one of: {string.Join(", ", Ops.Keys)}."));
        else { op = parsed; opText = o.GetString(); }

        FieldDef? field = null;
        if (path is not null)
        {
            field = fieldOf(path);
            if (field is null) errors.Add(new($"{at}.field", $"Unknown field '{path}'."));
            else if (FieldProblem(field) is { } problem) errors.Add(new($"{at}.field", $"Field '{path}' {problem}."));
        }

        var hasValue = e.TryGetProperty("value", out var v);
        if (op == CondOp.IsNull)
        {
            if (hasValue) errors.Add(new($"{at}.value", "'isNull' takes no value."));
        }
        else if (op is not null && !hasValue)
            errors.Add(new($"{at}.value", $"'{opText}' needs a 'value'."));

        if (errors.Count > before || path is null || op is null || field is null) return null;

        if (OpProblem(field, op.Value) is { } opProblem)
        {
            errors.Add(new($"{at}.op", $"'{opText}' {opProblem} (field '{path}' is {TypeName(field)})."));
            return null;
        }
        if (op == CondOp.IsNull) return new CondCompare(path, op.Value, null);

        var valueAt = $"{at}.value";
        if (op == CondOp.In)
        {
            if (v.ValueKind != JsonValueKind.Array) { errors.Add(new(valueAt, "'in' needs a list of values.")); return null; }
            if (v.GetArrayLength() == 0) { errors.Add(new(valueAt, "'in' needs at least one value.")); return null; }
            var list = new List<object>();
            var i = 0;
            foreach (var item in v.EnumerateArray())
            {
                if (Convert(field, item, $"{valueAt}[{i++}]", errors) is { } typed) list.Add(typed);
            }
            return errors.Count > before ? null : new CondCompare(path, op.Value, list);
        }
        return Convert(field, v, valueAt, errors) is { } one ? new CondCompare(path, op.Value, one) : null;
    }

    /// <summary>Why a terminal field cannot appear in a condition, or null.</summary>
    private static string? FieldProblem(FieldDef f)
    {
        if (f.Type == FieldType.Value) return "is a value field; compare one of its parts, for example 'billing.city'";
        if (f.Name == FieldDef.PlatformDeletedAt.Name && f.IsPlatform) return "is the soft-delete marker and cannot be used";
        if (!f.HasColumn) return "is computed and not stored, so it cannot be compared";
        return null;
    }

    private static string? OpProblem(FieldDef f, CondOp op)
    {
        if (op == CondOp.IsNull) return null;
        var ok = f.Type switch
        {
            FieldType.String => true,
            FieldType.Int or FieldType.Decimal or FieldType.Date or FieldType.DateTime =>
                op is CondOp.Eq or CondOp.Ne or CondOp.Lt or CondOp.Le or CondOp.Gt or CondOp.Ge or CondOp.In,
            FieldType.Enum or FieldType.Ref or FieldType.Id => op is CondOp.Eq or CondOp.Ne or CondOp.In,
            FieldType.Bool => op is CondOp.Eq or CondOp.Ne,
            _ => false,
        };
        return ok ? null : "does not apply to this type";
    }

    private static string TypeName(FieldDef f) => f.Type == FieldType.Ref ? "a reference" : $"of type {f.Type.ToString().ToLowerInvariant()}";

    private static object? Convert(FieldDef f, JsonElement v, string at, List<ConditionJsonError> errors)
    {
        var inv = CultureInfo.InvariantCulture;
        switch (f.Type)
        {
            case FieldType.String when v.ValueKind == JsonValueKind.String:
                return v.GetString();
            case FieldType.Enum when v.ValueKind == JsonValueKind.String:
                if (f.EnumValues.Contains(v.GetString()!, StringComparer.Ordinal)) return v.GetString();
                errors.Add(new(at, $"'{v.GetString()}' is not one of the values of '{f.Name}': {string.Join(", ", f.EnumValues)}."));
                return null;
            case FieldType.Id or FieldType.Ref when KeyOf(f) is KeyType.Uuid or KeyType.String:
                // Design D9: a uuid or string key is a JSON string in canonical form; a number is refused.
                if (v.ValueKind == JsonValueKind.String &&
                    (KeyOf(f) == KeyType.Uuid ? UuidText.IsMatch(v.GetString()!) : v.GetString()!.Length > 0)) return v.GetString();
                break;
            case FieldType.Int or FieldType.Id or FieldType.Ref when v.ValueKind == JsonValueKind.Number:
                if (long.TryParse(v.GetRawText(), NumberStyles.AllowLeadingSign, inv, out var l)) return l;
                break;
            case FieldType.Decimal when v.ValueKind is JsonValueKind.Number or JsonValueKind.String:
            {
                var text = v.ValueKind == JsonValueKind.String ? v.GetString()! : v.GetRawText();
                var style = v.ValueKind == JsonValueKind.String
                    ? NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint
                    : NumberStyles.Float;
                if (decimal.TryParse(text, style, inv, out var d)) return d;
                break;
            }
            case FieldType.Bool when v.ValueKind is JsonValueKind.True or JsonValueKind.False:
                return v.GetBoolean();
            case FieldType.Date when v.ValueKind == JsonValueKind.String:
                if (DateOnly.TryParseExact(v.GetString(), "yyyy-MM-dd", inv, DateTimeStyles.None, out var date)) return date;
                break;
            case FieldType.DateTime when v.ValueKind == JsonValueKind.String:
                if (DateTimeText.IsMatch(v.GetString()!) && DateTimeOffset.TryParse(v.GetString(), inv, DateTimeStyles.None, out var dto))
                    return dto.UtcDateTime;
                break;
        }
        errors.Add(new(at, $"{Describe(v)} is not a valid value for '{f.Name}', which {Expected(f)}."));
        return null;
    }

    private static string Describe(JsonElement v) => v.ValueKind switch
    {
        JsonValueKind.String => $"'{v.GetString()}'",
        JsonValueKind.Null => "null (use op isNull for 'no value')",
        JsonValueKind.Object => "an object",
        JsonValueKind.Array => "a list",
        _ => v.GetRawText(),
    };

    private static string Expected(FieldDef f) => f.Type switch
    {
        FieldType.String => "needs text",
        FieldType.Enum => $"needs one of: {string.Join(", ", f.EnumValues)}",
        FieldType.Id when KeyOf(f) is KeyType.Uuid => "needs the uuid as text, lowercase and hyphenated",
        FieldType.Id when KeyOf(f) is KeyType.String => "needs the key as non-empty text",
        FieldType.Ref when KeyOf(f) is KeyType.Uuid => "is a reference and needs the id as a uuid in text, lowercase and hyphenated",
        FieldType.Ref when KeyOf(f) is KeyType.String => "is a reference and needs the id as non-empty text",
        FieldType.Int or FieldType.Id => "needs a whole number",
        FieldType.Ref => "is a reference and needs the whole number id",
        FieldType.Decimal => "needs a number or numeric text such as \"12.50\"",
        FieldType.Bool => "needs true or false",
        FieldType.Date => "needs a date such as 2026-01-31",
        FieldType.DateTime => "needs a UTC date and time such as 2026-01-31T09:30:00Z",
        _ => "has no condition value",
    };

    private static ConditionDef? Fail(List<ConditionJsonError> errors, string at, string message)
    {
        errors.Add(new(at, message));
        return null;
    }
}
