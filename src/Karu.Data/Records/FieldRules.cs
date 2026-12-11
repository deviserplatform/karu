using System.Globalization;
using System.Text.Json;
using Karu.Extensions.Sdk;
using Karu.Metamodel;

namespace Karu.Data.Records;

/// <summary>Outcome of validation: typed values keyed by field name when valid, else every error found.</summary>
public sealed record ValidationResult(IReadOnlyDictionary<string, object?> Values, IReadOnlyList<FieldError> Errors)
{
    public bool IsValid => Errors.Count == 0;
}

/// <summary>
/// Server-side field rules (design §8). Collects all errors; messages use field label text, codes are stable:
/// required, type, minLength, maxLength, min, max, enum, scale, precision, unknownField, readOnly (and unique, from the
/// database, and reference, from RecordService). A reference value is the target's key in JSON form: a JSON integer returned as a long for an integer key, a JSON string
/// returned as its canonical text for a uuid or string key (add-record-keys D3, D8). The assigned <c>id</c> of a create body is checked as a
/// key of its type (D6): required, a JSON integer from 1 within the width of its column, a canonical lowercase uuid as a JSON string, or a
/// non-empty JSON string no longer than <c>max</c> code points; it is returned as a <see cref="long"/> or as the text.
/// </summary>
public static class FieldRules
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>Validates a record body against every field of <paramref name="entity"/>; an unknown key names the
    /// entity (<see cref="ValidateFields"/> with the entity's fields and label). A state field in the body gets
    /// <c>readOnly</c> with the message <c>"&lt;Label&gt; changes only through commands."</c> (design D6); a computed field
    /// in the body gets <c>readOnly</c> with <c>"&lt;Label&gt; is calculated and cannot be set."</c> (add-extension-sdk D9); the
    /// owner field of an ownership with <c>"&lt;Label&gt; is set from the signed-in user and cannot be sent."</c>
    /// (add-record-ownership D4).</summary>
    /// <param name="keep">Field names the save keeps at their stored value (a field whose <c>readonlyWhen</c> holds, design
    /// D6): skipped entirely, so neither <c>required</c> nor a value is produced for them. Null keeps nothing.</param>
    public static ValidationResult Validate(EntityDef entity, JsonElement body, IReadOnlySet<string>? keep = null)
    {
        var result = ValidateFields(entity.Fields, body, entity.Label.Text, keep);
        if ((entity.StateMachines.Count == 0 && entity.Ownership?.Field is null) || !result.Errors.Any(e => e.Code == "readOnly")) return result;
        var errors = result.Errors.Select(e =>
            e is { Code: "readOnly", Field: { } name } && entity.Field(name) is { } f
                ? entity.IsStateField(f) ? e with { Message = $"{f.Label.Text} changes only through commands." }
                : entity.IsOwnerField(f) ? e with { Message = $"{f.Label.Text} is set from the signed-in user and cannot be sent." }
                : e
                : e).ToList();
        return result with { Errors = errors };
    }

    /// <summary>
    /// The field-list core of <see cref="Validate"/> (design D7, D9): checks <paramref name="body"/> against
    /// <paramref name="fields"/> (for example a command's input fields) with the same rules and codes. A key that names
    /// none of the fields gets <c>unknownField</c> with the message <c>"&lt;ownerLabel&gt; has no field '&lt;key&gt;'."</c>.
    /// </summary>
    public static ValidationResult ValidateFields(IReadOnlyList<FieldDef> fields, JsonElement body, string ownerLabel,
        IReadOnlySet<string>? keep = null)
    {
        var errors = new List<FieldError>();
        var values = new Dictionary<string, object?>();

        if (body.ValueKind != JsonValueKind.Object)
        {
            errors.Add(new FieldError(null, "type", "The request body must be a JSON object of field values."));
            return new ValidationResult(values, errors);
        }

        var sent = new Dictionary<string, JsonElement>();
        foreach (var p in body.EnumerateObject()) sent[p.Name] = p.Value;

        foreach (var field in fields)
        {
            if (keep is not null && keep.Contains(field.Name)) continue;
            var present = sent.TryGetValue(field.Name, out var json);
            if (field.ReadOnly)
            {
                if (present) errors.Add(new(field.Name, "readOnly", field.IsComputed
                    ? $"{field.Label.Text} is calculated and cannot be set."
                    : field.Snapshot is { } snapshot ? SnapshotReadOnly(field, fields.FirstOrDefault(f => f.Name == snapshot.Reference))
                    : $"{field.Label.Text} is generated and cannot be set."));
                continue;
            }
            if (!present || json.ValueKind == JsonValueKind.Null || IsBlankString(field, json))
            {
                if (field.Required) errors.Add(new(field.Name, "required", $"{field.Label.Text} is required."));
                else values[field.Name] = null;
                continue;
            }
            var before = errors.Count;
            var value = Check(field, json, errors);
            if (errors.Count == before) values[field.Name] = value;
        }

        foreach (var name in sent.Keys)
            if (!fields.Any(f => f.Name == name))
                errors.Add(new(name, "unknownField", $"{ownerLabel} has no field '{name}'."));

        return new ValidationResult(values, errors);
    }

    /// <summary>The <c>readOnly</c> message of a snapshot field a body sends (add-reference-snapshot D4).</summary>
    internal static string SnapshotReadOnly(FieldDef snapshot, FieldDef? reference) =>
        $"{snapshot.Label.Text} is copied from {reference?.Label.Text ?? snapshot.Snapshot!.Reference} and cannot be set.";

    private static bool IsBlankString(FieldDef f, JsonElement j) =>
        (f.Type == FieldType.String || (f.Type == FieldType.Id && f.KeyType == KeyType.String))
        && j.ValueKind == JsonValueKind.String && j.GetString()!.Length == 0;

    private static object? Check(FieldDef f, JsonElement j, List<FieldError> errors)
    {
        var label = f.Label.Text;
        switch (f.Type)
        {
            case FieldType.String:
            {
                if (j.ValueKind != JsonValueKind.String) return Type(f, "text", errors);
                var s = j.GetString()!;
                var len = new StringInfo(s).LengthInTextElements;
                if (f.Min is { } mn && len < mn) errors.Add(new(f.Name, "minLength", $"{label} must be at least {Fmt(mn)} characters."));
                if (f.Max is { } mx && len > mx) errors.Add(new(f.Name, "maxLength", $"{label} must be at most {Fmt(mx)} characters."));
                return s;
            }
            case FieldType.Int:
            {
                if (j.ValueKind != JsonValueKind.Number || !j.TryGetInt32(out var i)) return Type(f, "a whole number", errors);
                if (!WithinWidth(f, i, errors)) return i;
                CheckRange(f, i, errors);
                return i;
            }
            case FieldType.Decimal:
            {
                var text = j.ValueKind switch
                {
                    JsonValueKind.Number => j.GetRawText(),
                    JsonValueKind.String => j.GetString()!.Trim(),
                    _ => null,
                };
                const NumberStyles styles = NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent;
                if (text is null || !decimal.TryParse(text, styles, Inv, out var d)) return Type(f, "a decimal number", errors);
                var scale = ScaleOf(d);
                var ok = true;
                if (scale > f.Scale)
                {
                    errors.Add(new(f.Name, "scale", $"{label} allows at most {f.Scale} decimal places."));
                    ok = false;
                }
                if (IntegerDigits(d) > f.Precision - f.Scale)
                {
                    errors.Add(new(f.Name, "precision", $"{label} allows at most {f.Precision - f.Scale} digits before the decimal point."));
                    ok = false;
                }
                if (ok) CheckRange(f, d, errors);
                return d;
            }
            case FieldType.Bool:
                return j.ValueKind is JsonValueKind.True or JsonValueKind.False ? j.GetBoolean() : Type(f, "true or false", errors);
            case FieldType.Date:
                if (j.ValueKind == JsonValueKind.String &&
                    DateOnly.TryParseExact(j.GetString(), "yyyy-MM-dd", Inv, DateTimeStyles.None, out var date)) return date;
                return Type(f, "a date as yyyy-MM-dd", errors);
            case FieldType.DateTime:
                if (j.ValueKind == JsonValueKind.String &&
                    DateTimeOffset.TryParse(j.GetString(), Inv, DateTimeStyles.AssumeUniversal, out var dto)) return dto.UtcDateTime;
                return Type(f, "an ISO 8601 date and time", errors);
            case FieldType.Enum:
            {
                if (j.ValueKind != JsonValueKind.String) return Type(f, "text", errors);
                var s = j.GetString()!;
                if (!f.EnumValues.Contains(s, StringComparer.Ordinal))
                    errors.Add(new(f.Name, "enum", $"{label} must be one of: {string.Join(", ", f.EnumValues)}."));
                return s;
            }
            case FieldType.Id:
                return CheckKey(f, j, errors);
            case FieldType.Ref:
                // The target id; that it names a live record is checked by RecordService inside the insert transaction.
                if (f.Target is { KeyType: not KeyType.Int } target)
                {
                    if (KeyValues.TryRead(j, target.KeyType, out var key)) return key.Text;
                    return Type(f, target.KeyType == KeyType.Uuid
                        ? "the id of a record (a lowercase uuid as text)"
                        : "the id of a record (text)", errors);
                }
                if (j.ValueKind != JsonValueKind.Number || !j.TryGetInt64(out var id))
                    return Type(f, "the id of a record (a whole number)", errors);
                WithinWidth(f, id, errors);
                return id;
            case FieldType.Value:
                return CheckValue(f, j, errors);
            default:
                throw new NotSupportedException(f.Type.ToString());
        }
    }

    /// <summary>The assigned id of a create body (add-record-keys D6): a <see cref="long"/> (integer key) or the canonical text.
    /// A length counts code points, as the <c>length()</c> of the column check does on both providers.</summary>
    private static object? CheckKey(FieldDef f, JsonElement j, List<FieldError> errors)
    {
        var label = f.Label.Text;
        switch (f.KeyType)
        {
            case KeyType.Int:
            {
                if (j.ValueKind != JsonValueKind.Number || !j.TryGetInt64(out var n)) return Type(f, "a whole number", errors);
                var max = f.IntegerWidth >= 64 ? long.MaxValue : (1L << (f.IntegerWidth - 1)) - 1;
                if (n >= 1 && n <= max) return n;
                errors.Add(new(f.Name, "outOfRange", $"{label} must be between 1 and {max.ToString(Inv)}."));
                return null;
            }
            case KeyType.Uuid:
                return KeyValues.TryRead(j, KeyType.Uuid, out var uuid) ? uuid.Text : Type(f, "a lowercase uuid as text", errors);
            default:
            {
                if (j.ValueKind != JsonValueKind.String) return Type(f, "text", errors);
                var s = j.GetString()!;
                if (f.Max is { } mx && s.EnumerateRunes().Count() > mx)
                {
                    errors.Add(new(f.Name, "maxLength", $"{label} must be at most {Fmt(mx)} characters."));
                    return null;
                }
                return s;
            }
        }
    }

    private static object? CheckValue(FieldDef field, JsonElement json, List<FieldError> errors)
    {
        var label = field.Label.Text;
        var voName = field.ValueObject?.Split('.').Last();
        if (json.ValueKind != JsonValueKind.Object)
        {
            errors.Add(new(field.Name, "type", $"{label} must be an object of {voName} fields."));
            return null;
        }
        var sent = json.EnumerateObject().ToDictionary(p => p.Name, p => p.Value, StringComparer.Ordinal);
        foreach (var key in sent.Keys)
            if (field.Part(key) is null)
                errors.Add(new($"{field.Name}.{key}", "unknownField", $"{voName} has no field '{key}'."));
        var values = new List<KeyValuePair<string, object?>>();
        foreach (var part in field.Parts)
        {
            var before = errors.Count;
            var present = sent.TryGetValue(part.Name, out var value);
            if (!present || value.ValueKind == JsonValueKind.Null || IsBlankString(part, value))
            {
                if (part.Required) errors.Add(new($"{field.Name}.{part.Name}", "required", $"{part.Label.Text} is required."));
                else values.Add(new(part.Name, null));
                continue;
            }
            var typed = Check(part, value, errors);
            if (errors.Count == before) values.Add(new(part.Name, typed));
            else
                for (var i = before; i < errors.Count; i++)
                    if (errors[i].Field == part.Name) errors[i] = errors[i] with { Field = $"{field.Name}.{part.Name}" };
        }
        return values.All(v => v.Value is null) ? null : new ValueRecord(values);
    }

    /// <summary>add-storage-mapping D1 item 4: a field whose declared physical type is <c>smallint</c> or <c>integer</c>
    /// refuses a value outside that range with <c>outOfRange</c>, on every dialect, before SQL runs. Fields without a
    /// declared type (always, for managed entities) are 64 bits wide and never refused here.</summary>
    private static bool WithinWidth(FieldDef f, long value, List<FieldError> errors)
    {
        if (f.IntegerWidth >= 64) return true;
        var max = (1L << (f.IntegerWidth - 1)) - 1;
        var min = -max - 1;
        if (value >= min && value <= max) return true;
        errors.Add(new(f.Name, "outOfRange", $"{f.Label.Text} must be between {min.ToString(Inv)} and {max.ToString(Inv)}."));
        return false;
    }

    private static void CheckRange(FieldDef f, decimal v, List<FieldError> errors)
    {
        if (f.Min is { } mn && v < mn) errors.Add(new(f.Name, "min", $"{f.Label.Text} must be at least {Fmt(mn)}."));
        if (f.Max is { } mx && v > mx) errors.Add(new(f.Name, "max", $"{f.Label.Text} must be at most {Fmt(mx)}."));
    }

    private static object? Type(FieldDef f, string expected, List<FieldError> errors)
    {
        errors.Add(new(f.Name, "type", $"{f.Label.Text} must be {expected}."));
        return null;
    }

    private static string Fmt(decimal d) => d.ToString("0.############################", Inv);

    /// <summary>Decimal places actually needed (trailing zeros do not count: 9.990 has scale 2).</summary>
    private static int ScaleOf(decimal d) => (decimal.GetBits(d / 1.0000000000000000000000000000m)[3] >> 16) & 0xFF;

    private static int IntegerDigits(decimal d)
    {
        var t = Math.Truncate(Math.Abs(d));
        return t == 0 ? 0 : t.ToString("0", Inv).Length;
    }
}
