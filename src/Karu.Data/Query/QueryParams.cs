using System.Globalization;
using System.Text.RegularExpressions;
using Karu.Extensions.Sdk;
using Karu.Metamodel;

namespace Karu.Data.Query;

/// <summary>
/// Parses the raw <c>p.&lt;name&gt;</c> request values of a query (add-sql-queries design D9; shared by the YAML query
/// path and, in group 8, the sql query path). Every error has the request key <c>p.&lt;name&gt;</c> as its
/// <see cref="QueryError.Parameter"/>. Shape errors (<see cref="UnknownCode"/>, <see cref="RepeatedCode"/>) are
/// returned alone; otherwise value errors (<see cref="RequiredCode"/>, <see cref="InvalidCode"/>) come for all
/// parameters at once, in declaration order.
/// </summary>
public static partial class QueryParams
{
    public const string UnknownCode = "unknownParam";
    public const string RepeatedCode = "paramRepeated";
    public const string RequiredCode = "paramRequired";
    public const string InvalidCode = "paramInvalid";

    /// <summary>The request key prefix of a parameter.</summary>
    public const string Prefix = "p.";

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>The request key of a parameter: <c>p.&lt;name&gt;</c>.</summary>
    public static string Key(string name) => Prefix + name;

    /// <summary>True for the errors that make a request malformed (400), as opposed to a bad value (422).</summary>
    public static bool IsShapeError(QueryError error) => error.Code is UnknownCode or RepeatedCode;

    /// <param name="queryName">The query's name, used in the unknownParam message.</param>
    /// <param name="defs">The declared parameters.</param>
    /// <param name="raw">Raw values by name (without <c>p.</c>), as <see cref="ListRequest.Params"/>.</param>
    /// <param name="model">Optional: gives the <c>ref</c> message the label of the target entity (lower-cased). Without
    /// it the entity's own name (the part after the last dot of the target's qualified name) is used.</param>
    /// <returns><c>Values</c>: the supplied parameters by name, typed as long (int, ref), decimal, string, bool,
    /// <see cref="DateOnly"/> (date) and a UTC <see cref="DateTime"/> (datetime); a ref to a uuid or string key is its canonical
    /// text as a string; <c>Errors</c>: empty when valid.</returns>
    public static (IReadOnlyDictionary<string, object> Values, IReadOnlyList<QueryError> Errors) Parse(
        string queryName, IReadOnlyList<QueryParamDef> defs, IReadOnlyDictionary<string, IReadOnlyList<string>> raw,
        AppModel? model = null)
    {
        var values = new Dictionary<string, object>(StringComparer.Ordinal);
        var shape = new List<QueryError>();
        var declared = defs.Select(d => d.Name).ToHashSet(StringComparer.Ordinal);
        foreach (var name in raw.Keys.Order(StringComparer.Ordinal))
        {
            if (!declared.Contains(name))
            {
                var known = defs.Count == 0 ? "The query has no parameters." : "Parameters: " + string.Join(", ", defs.Select(d => d.Name)) + ".";
                shape.Add(new(Key(name), UnknownCode, $"Unknown parameter '{name}' of query {queryName}. {known}"));
            }
            else if (raw[name].Count > 1)
                shape.Add(new(Key(name), RepeatedCode, $"Give {Key(name)} once; this request gives it {raw[name].Count.ToString(Inv)} times."));
        }
        if (shape.Count > 0) return (values, shape);

        var errors = new List<QueryError>();
        foreach (var def in defs)
        {
            var text = raw.TryGetValue(def.Name, out var given) && given.Count == 1 ? given[0] : "";
            var label = def.Field.Label.Text;
            if (text.Length == 0)
            {
                if (def.Required) errors.Add(new(Key(def.Name), RequiredCode, $"{label} is required."));
                continue;
            }
            if (TryValue(def.Field, text, out var value)) values[def.Name] = value;
            else errors.Add(new(Key(def.Name), InvalidCode, InvalidMessage(def, model)));
        }
        return (values, errors);
    }

    /// <summary>The paramInvalid message of a parameter: what it needs, by type.</summary>
    internal static string InvalidMessage(QueryParamDef def, AppModel? model = null)
    {
        var label = def.Field.Label.Text;
        return def.Field.Type switch
        {
            FieldType.Int => $"{label} needs a whole number.",
            FieldType.Decimal => $"{label} needs a number such as 12.50.",
            FieldType.Bool => $"{label} needs true or false.",
            FieldType.Date => $"{label} needs a date such as 2026-01-31.",
            FieldType.DateTime => $"{label} needs a date and time such as 2026-01-31T09:30:00Z.",
            FieldType.Ref => $"{label} needs the id of a {TargetLabel(def.Field, model)}.",
            _ => $"{label} is not valid.",
        };
    }

    private static string TargetLabel(FieldDef field, AppModel? model)
    {
        var qualified = field.Target!.QualifiedName;
        var text = model?.FindEntity(qualified)?.Label.Text ?? qualified[(qualified.LastIndexOf('.') + 1)..];
        return text.ToLowerInvariant();
    }

    private static bool TryValue(FieldDef field, string text, out object value)
    {
        value = text;
        switch (field.Type)
        {
            case FieldType.String:
                return true;
            case FieldType.Int:
                if (!IntPattern().IsMatch(text) || !long.TryParse(text, NumberStyles.AllowLeadingSign, Inv, out var l)) return false;
                value = l;
                return true;
            case FieldType.Decimal:
                if (!DecimalPattern().IsMatch(text) ||
                    !decimal.TryParse(text, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, Inv, out var d)) return false;
                value = d;
                return true;
            case FieldType.Bool:
                if (text is not ("true" or "false")) return false;
                value = text == "true";
                return true;
            case FieldType.Date:
                if (!DateOnly.TryParseExact(text, "yyyy-MM-dd", Inv, DateTimeStyles.None, out var date)) return false;
                value = date;
                return true;
            case FieldType.DateTime:
                if (!DateTimePattern().IsMatch(text) || !DateTimeOffset.TryParse(text, Inv, DateTimeStyles.None, out var dto)) return false;
                // Storage keeps milliseconds: a finer threshold would silently change which rows compare (D9).
                if (dto.UtcDateTime.Ticks % TimeSpan.TicksPerMillisecond != 0) return false;
                value = dto.UtcDateTime;
                return true;
            case FieldType.Ref when field.Target is { KeyType: not KeyType.Int } target:
                // A uuid or string key: only the canonical text (add-record-keys D9).
                var part = target.KeyType == KeyType.Uuid ? RecordKeyPartType.Uuid : RecordKeyPartType.String;
                if (!RecordKey.TryParse(text, part, out var key)) return false;
                value = key.Text;
                return true;
            case FieldType.Ref:
                if (!IdPattern().IsMatch(text) || !long.TryParse(text, NumberStyles.None, Inv, out var id) || id < 1) return false;
                value = id;
                return true;
            default:
                return false;
        }
    }

    [GeneratedRegex(@"^-?[0-9]+$")]
    private static partial Regex IntPattern();

    [GeneratedRegex(@"^-?[0-9]+(\.[0-9]+)?$")]
    private static partial Regex DecimalPattern();

    [GeneratedRegex(@"^[0-9]+$")]
    private static partial Regex IdPattern();

    [GeneratedRegex(@"^[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}:[0-9]{2}(:[0-9]{2}(\.[0-9]{1,7})?)?(Z|[+-][0-9]{2}:[0-9]{2})$")]
    private static partial Regex DateTimePattern();
}
