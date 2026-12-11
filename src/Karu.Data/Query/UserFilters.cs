using System.Globalization;
using System.Text.RegularExpressions;
using Karu.Data.Dialect;
using Karu.Extensions.Sdk;
using Karu.Metamodel;

namespace Karu.Data.Query;

/// <summary>The outcome of parsing user filters: one condition per valid filter, one error per invalid filter.</summary>
public sealed record UserFilterResult(IReadOnlyList<CondCompare> Conditions, IReadOnlyList<QueryError> Errors)
{
    public bool IsValid => Errors.Count == 0;
}

/// <summary>
/// Parses raw user filters <c>&lt;path&gt;:&lt;op&gt;:&lt;value&gt;</c> (data-api spec, "User filter parameters";
/// design D7) into <see cref="CondCompare"/>s typed like query conditions, so the resolver's condition path does the
/// storage conversion and LIKE escaping. Each filter is checked in order: syntax (split at the first two colons, so
/// a value may hold colons), the path against the allow-list, the op against <see cref="FilterOps.For"/> of the
/// path's terminal field, then the value by type. Every error has parameter <see cref="Parameter"/>.
/// </summary>
public static partial class UserFilters
{
    public const string Parameter = "f";
    public const string SyntaxCode = "filterSyntax";
    public const string NotAllowedCode = "filterNotAllowed";
    public const string OpCode = "filterOp";
    public const string ValueCode = "filterValue";

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <param name="model">Resolves reference paths to their target entities.</param>
    /// <param name="root">The query's source entity; paths start here.</param>
    /// <param name="filters">Raw <c>f</c> values in request order.</param>
    /// <param name="allowed">The allowed paths; null (no filters offered) rejects every filter.</param>
    /// <exception cref="InvalidOperationException">An allowed path does not resolve (the loader validates them).</exception>
    public static UserFilterResult Parse(AppModel model, EntityDef root, IReadOnlyList<string> filters, IReadOnlyList<string>? allowed)
    {
        var conditions = new List<CondCompare>();
        var errors = new List<QueryError>();
        foreach (var raw in filters)
        {
            var (condition, error) = ParseOne(model, root, raw, allowed);
            if (error is not null) errors.Add(error);
            else conditions.Add(condition!);
        }
        return new UserFilterResult(conditions, errors);
    }

    private static (CondCompare?, QueryError?) ParseOne(AppModel model, EntityDef root, string raw, IReadOnlyList<string>? allowed)
    {
        var first = raw.IndexOf(':', StringComparison.Ordinal);
        var second = first < 0 ? -1 : raw.IndexOf(':', first + 1);
        if (second < 0)
            return (null, Error(SyntaxCode, $"Filter '{raw}' must be <path>:<op>:<value>."));
        var path = raw[..first];
        var opName = raw[(first + 1)..second];
        var text = raw[(second + 1)..];

        if (allowed is null || allowed.Count == 0)
            return (null, Error(NotAllowedCode, $"Filter '{path}' is not allowed: this list offers no filters."));
        if (!allowed.Contains(path, StringComparer.Ordinal))
            return (null, Error(NotAllowedCode, $"Filter '{path}' is not allowed; allowed filters: {string.Join(", ", allowed)}."));

        var field = Terminal(model, root, path);
        if (!field.HasColumn) // calculated on read (D9): never filterable, even if a caller allows it
            return (null, Error(NotAllowedCode, $"Filter '{path}' is not allowed: it is calculated on read and has no column."));
        var ops = FilterOps.For(field);
        if (!ops.Contains(opName, StringComparer.Ordinal) || !FilterOps.TryParse(opName, out var op))
            return (null, Error(OpCode, $"Filter '{path}' does not offer '{opName}'; offered ops: {string.Join(", ", ops)}."));

        if (op == CondOp.IsNull)
            return text is "true" or "false"
                ? (new CondCompare(path, op, text == "true"), null)
                : (null, ValueError(path, opName, text, "true or false"));

        return TryValue(field, text, out var value, out var expected)
            ? (new CondCompare(path, op, value), null)
            : (null, ValueError(path, opName, text, expected));
    }

    /// <summary>The value typed as <see cref="CondCompare"/> documents: string (string, enum), long (int, ref),
    /// decimal, bool, DateOnly (date), DateTime (datetime, UTC); a ref to a uuid or string key is its canonical text.</summary>
    private static bool TryValue(FieldDef field, string text, out object? value, out string expected)
    {
        value = null;
        expected = "";
        switch (field.Type)
        {
            case FieldType.String:
                value = text;
                return true;
            case FieldType.Enum:
                expected = "one of " + string.Join(", ", field.EnumValues);
                if (!field.EnumValues.Contains(text, StringComparer.Ordinal)) return false;
                value = text;
                return true;
            case FieldType.Int:
                expected = "a whole number";
                if (!IntPattern().IsMatch(text) || !int.TryParse(text, NumberStyles.AllowLeadingSign, Inv, out var i)) return false;
                value = (long)i;
                return true;
            case FieldType.Decimal:
                expected = $"a decimal number such as 1299.00, with at most {field.Scale} decimal places and " +
                    $"{field.Precision - field.Scale} integer digits";
                if (!DecimalPattern().IsMatch(text) ||
                    !decimal.TryParse(text, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, Inv, out var d)) return false;
                try { StorageValues.CheckDecimal(field, d); }
                catch (FormatException) { return false; }
                value = d;
                return true;
            case FieldType.Date:
                expected = "a date yyyy-MM-dd";
                if (!DateOnly.TryParseExact(text, StorageValues.DateFormat, Inv, DateTimeStyles.None, out var date)) return false;
                value = date;
                return true;
            case FieldType.DateTime:
                expected = "an ISO 8601 date-time with Z or an offset, such as 2026-10-01T09:00:00Z";
                if (!DateTimePattern().IsMatch(text) ||
                    !DateTimeOffset.TryParse(text, Inv, DateTimeStyles.None, out var dto)) return false;
                value = dto.UtcDateTime;
                return true;
            case FieldType.Bool:
                expected = "true or false";
                if (text is not ("true" or "false")) return false;
                value = text == "true";
                return true;
            case FieldType.Ref when field.Target is { KeyType: not KeyType.Int } target:
                expected = target.KeyType == KeyType.Uuid
                    ? "a record id, a lowercase hyphenated uuid"
                    : "a record id, the key text of the record";
                if (!RecordKey.TryParse(text, target.KeyType == KeyType.Uuid ? RecordKeyPartType.Uuid : RecordKeyPartType.String, out var key)) return false;
                value = key.Text;
                return true;
            case FieldType.Ref:
                expected = "a record id, a whole number of 1 or more";
                if (!IdPattern().IsMatch(text) || !long.TryParse(text, NumberStyles.None, Inv, out var id) || id < 1) return false;
                value = id;
                return true;
            default: // FieldType.Value never gets here: Terminal returns the part of a value field (billing.city)
                expected = "nothing: this field cannot be filtered";
                return false;
        }
    }

    /// <summary>The terminal field of a path from <paramref name="root"/> through reference fields.</summary>
    private static FieldDef Terminal(AppModel model, EntityDef root, string path)
    {
        var entity = root;
        var segments = path.Split('.');
        for (var i = 0; ; i++)
        {
            var field = entity.HasDeletedAt && segments[i] == entity.DeletedAt.Name ? null : entity.Field(segments[i])
                ?? throw new InvalidOperationException($"{entity.Name} has no field '{segments[i]}' (filter path '{path}').");
            if (field is null)
                throw new InvalidOperationException($"'{segments[i]}' cannot be filtered (filter path '{path}').");
            if (field.Type == FieldType.Value)
            {
                // A value field is filtered by exactly one of its parts: billing.city.
                if (i == segments.Length - 2 && field.Part(segments[i + 1]) is { } part) return part;
                throw new InvalidOperationException(
                    $"'{segments[i]}' on {entity.Name} is a value field and is filtered by exactly one of its parts (filter path '{path}').");
            }
            if (i == segments.Length - 1) return field;
            if (field.Type != FieldType.Ref)
                throw new InvalidOperationException($"'{segments[i]}' on {entity.Name} is not a reference (filter path '{path}').");
            entity = model.FindEntity(field.Target!.QualifiedName)
                ?? throw new InvalidOperationException($"Unknown entity '{field.Target.QualifiedName}'.");
        }
    }

    private static QueryError Error(string code, string message) => new(Parameter, code, message);

    private static QueryError ValueError(string path, string op, string text, string expected) =>
        Error(ValueCode, $"Filter '{path}:{op}' needs {expected}; got '{text}'.");

    [GeneratedRegex(@"^-?[0-9]+$")]
    private static partial Regex IntPattern();

    [GeneratedRegex(@"^-?[0-9]+(\.[0-9]+)?$")]
    private static partial Regex DecimalPattern();

    [GeneratedRegex(@"^[0-9]+$")]
    private static partial Regex IdPattern();

    [GeneratedRegex(@"^[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}:[0-9]{2}(:[0-9]{2}(\.[0-9]{1,7})?)?(Z|[+-][0-9]{2}:[0-9]{2})$")]
    private static partial Regex DateTimePattern();
}
