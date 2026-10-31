using System.Globalization;
using Karu.Metamodel;

namespace Karu.Data.Records;

/// <summary>JSON value formats (data-api): decimals as strings with exactly the scale digits, ISO dates, UTC datetimes
/// with Z, references as <c>{ "id", "display" }</c> or null.</summary>
public static class RecordJson
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>Values ready for any JSON serializer: numbers, bools, strings and reference objects only, in field
    /// order. The platform <c>deletedAt</c> is never exposed (soft-delete spec).</summary>
    public static Dictionary<string, object?> ToJson(EntityDef entity, IReadOnlyDictionary<string, object?> record)
    {
        var result = new Dictionary<string, object?>();
        foreach (var f in entity.Fields.Where(f => f.Name != entity.DeletedAt.Name))
            result[f.Name] = record.TryGetValue(f.Name, out var v) ? Format(f, v) : null;
        return result;
    }

    /// <summary>A query row keyed by path, each value in its terminal field's format.</summary>
    public static Dictionary<string, object?> ToJson(QueryRow row)
    {
        var result = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var (path, value) in row) result[path] = Format(row.Fields[path], value);
        return result;
    }

    /// <summary><c>{ "id": n, "display": "..." }</c>.</summary>
    public static Dictionary<string, object?> ToJson(RefValue value) => new() { ["id"] = value.Id, ["display"] = value.Display };

    public static object? Format(FieldDef field, object? value)
    {
        if (value is null) return null;
        return field.Type switch
        {
            FieldType.Id => Convert.ToInt64(value, Inv),
            FieldType.Int => Convert.ToInt32(value, Inv),
            FieldType.Decimal => ((decimal)value).ToString("F" + field.Scale, Inv),
            FieldType.Bool => (bool)value,
            FieldType.Date => ((DateOnly)value).ToString("yyyy-MM-dd", Inv),
            FieldType.DateTime => ((DateTime)value).ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", Inv),
            FieldType.Ref => ToJson((RefValue)value),
            _ => (string)value,
        };
    }
}
