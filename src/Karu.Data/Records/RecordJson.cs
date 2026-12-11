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
        // A composite-keyed record that is read on its own carries its composite text as its id, first (add-composite-keys D7).
        if (entity.Key.Parts.Count > 1 && entity.Owner is null && entity.Key.Parts.All(p => record.TryGetValue(p.Name, out var part) && part is not null))
            result["id"] = KeyValues.ToJson(KeyValues.KeyOf(entity.Key, record));
        // A child's owner field is platform: it is never part of the record JSON (aggregates D3).
        foreach (var f in entity.Fields.Where(f => (!entity.HasDeletedAt || f.Name != entity.DeletedAt.Name) && f != entity.OwnerField))
            result[f.Name] = record.TryGetValue(f.Name, out var v) ? Format(f, v) : null;
        // A root read one by one carries each collection as an array of child records, ordered by id (D5).
        foreach (var collection in entity.Children)
            if (record.TryGetValue(collection.Name, out var items) && items is ChildRecords children)
                result[collection.Name] = children.Items.Select(i => ToJson(children.Entity, i)).ToList();
        return result;
    }

    /// <summary>A query row keyed by path, each value in its terminal field's format.</summary>
    public static Dictionary<string, object?> ToJson(QueryRow row)
    {
        var result = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var (path, value) in row) result[path] = Format(row.Fields[path], value);
        return result;
    }

    private static object FormatValue(FieldDef field, object value)
    {
        if (value is not IReadOnlyDictionary<string, object?> parts)
            throw new InvalidOperationException($"Value field '{field.Name}' must be a part dictionary.");
        var result = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var part in field.Parts) result[part.Name] = Format(part, parts.GetValueOrDefault(part.Name));
        return result;
    }

    /// <summary><c>{ "id": n, "display": "..." }</c>; the id is a number for an integer key and a string otherwise.</summary>
    public static Dictionary<string, object?> ToJson(RefValue value) => new() { ["id"] = KeyValues.ToJson(value.Id), ["display"] = value.Display };

    public static object? Format(FieldDef field, object? value)
    {
        if (value is null) return null;
        return field.Type switch
        {
            FieldType.Id => field.KeyType == KeyType.Int ? Convert.ToInt64(value, Inv) : Convert.ToString(value, Inv)!,
            FieldType.Int => Convert.ToInt32(value, Inv),
            FieldType.Decimal => ((decimal)value).ToString("F" + field.Scale, Inv),
            FieldType.Bool => (bool)value,
            FieldType.Date => ((DateOnly)value).ToString("yyyy-MM-dd", Inv),
            FieldType.DateTime => ((DateTime)value).ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", Inv),
            FieldType.Ref => ToJson((RefValue)value),
            FieldType.Value => FormatValue(field, value),
            _ => (string)value,
        };
    }
}
