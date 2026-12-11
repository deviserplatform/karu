using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.Json;
using Karu.Extensions.Sdk;
using Karu.Metamodel;

namespace Karu.Data.Records;

/// <summary>
/// Key values in the engine (add-record-keys design D8). In row dictionaries and internal write values a key or a
/// reference is a <see cref="long"/> for an integer key and the canonical <see cref="string"/> for a uuid or string key;
/// these helpers turn that raw value into a <see cref="RecordKey"/> and back, and read the JSON form of a key (a JSON
/// number for an integer key, a JSON string otherwise).
/// </summary>
public static class KeyValues
{
    /// <summary>The key part type that a metamodel key type maps to (Int to Integer, Uuid to Uuid, String to String).</summary>
    public static RecordKeyPartType PartType(KeyType type) => type switch
    {
        KeyType.Int => RecordKeyPartType.Integer,
        KeyType.Uuid => RecordKeyPartType.Uuid,
        KeyType.String => RecordKeyPartType.String,
        _ => throw new NotSupportedException(type.ToString()),
    };

    /// <summary>The key type of an id field (its own) or a reference field (its target's); null for any other field.</summary>
    public static KeyType? KeyTypeOf(FieldDef field) => field.Type switch
    {
        FieldType.Id => field.KeyType,
        FieldType.Ref => field.Target?.KeyType,
        _ => null,
    };

    /// <summary>The key of a single-part <paramref name="key"/> definition for the raw value <paramref name="raw"/>.</summary>
    /// <exception cref="ArgumentException">The raw value is not one the key type holds.</exception>
    /// <exception cref="InvalidOperationException">The key is composite: use <see cref="KeyOf(KeyDef, IReadOnlyDictionary{string, object?})"/>.</exception>
    public static RecordKey KeyOf(KeyDef key, object raw) => key.Parts.Count > 1
        ? throw new InvalidOperationException(
            $"The key has {key.Parts.Count} parts; use KeyOf(KeyDef, IReadOnlyDictionary<string, object?>) with the row.")
        : KeyOf(key.Type, raw);

    /// <summary>The key of <paramref name="key"/> read from <paramref name="row"/> by each part's field name (add-composite-keys
    /// design D2): the single part's raw value, or every part's raw value in key order. A reference part's raw value is its
    /// target's key.</summary>
    /// <exception cref="ArgumentException">A part is missing or null in the row, or its value is not one the part type holds.</exception>
    public static RecordKey KeyOf(KeyDef key, IReadOnlyDictionary<string, object?> row)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(row);
        var types = key.PartTypes;
        var parts = new object[key.Parts.Count];
        for (var i = 0; i < parts.Length; i++)
        {
            var name = key.Parts[i].Name;
            if (!row.TryGetValue(name, out var raw) || raw is null)
                throw new ArgumentException($"The row has no value for key part '{name}'.", nameof(row));
            parts[i] = KeyOf(types[i], raw is RefValue reference ? reference.Id : raw);
        }
        return parts.Length == 1 ? (RecordKey)parts[0] : RecordKey.Of(parts);
    }

    /// <summary>The storage-form value of each part of <paramref name="id"/>, in key order: a <see cref="long"/> for an
    /// integer part, else the canonical text (add-composite-keys design D2).</summary>
    /// <exception cref="InvalidCastException">The key does not have the definition's parts or part types.</exception>
    public static IReadOnlyList<object> RawParts(KeyDef key, RecordKey id)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(id);
        var types = key.PartTypes;
        if (id.Parts.Count != types.Count)
            throw new InvalidCastException($"The record key '{id.Text}' has {id.Parts.Count} parts, not {types.Count}.");
        var raw = new object[types.Count];
        for (var i = 0; i < raw.Length; i++)
        {
            if (id.Types[i] != PartType(types[i]))
                throw new InvalidCastException($"Part {i + 1} of the record key '{id.Text}' is not a {Describe(types[i])} key part.");
            raw[i] = types[i] switch
            {
                KeyType.Int => (long)id.Parts[i],
                KeyType.Uuid => ((Guid)id.Parts[i]).ToString("D"),
                _ => (string)id.Parts[i],
            };
        }
        return raw;
    }

    /// <summary>The key of type <paramref name="type"/> for the raw value: a whole number (<see cref="long"/>, <see cref="int"/>
    /// or <see cref="short"/>) for an integer key; the canonical text (or a <see cref="Guid"/>) for a uuid key; a non-empty
    /// <see cref="string"/> for a string key.</summary>
    /// <exception cref="ArgumentException">The raw value is not one the key type holds, or is not canonical.</exception>
    public static RecordKey KeyOf(KeyType type, object raw)
    {
        ArgumentNullException.ThrowIfNull(raw);
        if (raw is RecordKey already)
            return already.Types.Count == 1 && already.Types[0] == PartType(type)
                ? already
                : throw new ArgumentException($"The record key '{already.Text}' is not a {Describe(type)} key.", nameof(raw));
        switch (type)
        {
            case KeyType.Int when raw is long or int or short:
                return RecordKey.Of(Convert.ToInt64(raw, CultureInfo.InvariantCulture));
            case KeyType.Uuid when raw is Guid g:
                return RecordKey.Of(g);
            case KeyType.Uuid when raw is string text && RecordKey.TryParse(text, RecordKeyPartType.Uuid, out var uuid):
                return uuid;
            case KeyType.String when raw is string s && s.Length > 0:
                return RecordKey.Of(s);
        }
        throw new ArgumentException($"'{raw}' ({raw.GetType().Name}) is not a {Describe(type)} key value.", nameof(raw));
    }

    /// <summary>The raw value of <paramref name="key"/> for the single-part key definition: a <see cref="long"/>, or the
    /// canonical text.</summary>
    /// <exception cref="InvalidCastException">The key is not of the definition's type.</exception>
    public static object Raw(KeyDef key, RecordKey value) => Raw(key.Type, value);

    /// <summary>The raw value of <paramref name="value"/> for a key of type <paramref name="type"/>: a <see cref="long"/> for an
    /// integer key, else the canonical text.</summary>
    /// <exception cref="InvalidCastException">The key is not of the given type (the message names both).</exception>
    public static object Raw(KeyType type, RecordKey value)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (value.IsComposite || value.Types[0] != PartType(type))
            throw new InvalidCastException($"The record key '{value.Text}' is not a {Describe(type)} key.");
        return type == KeyType.Int ? value.AsInt64() : value.Text;
    }

    /// <summary>The JSON rule (design D3, D8): reads <paramref name="json"/> as a key of the definition's type. An integer
    /// key is a JSON number written as a canonical positive integer; a uuid or string key is a JSON string in canonical
    /// form. Anything else, including a number for a uuid or string key and a string for an integer key, is refused.</summary>
    public static bool TryRead(JsonElement json, KeyDef key, [NotNullWhen(true)] out RecordKey? value) =>
        TryRead(json, key.Type, out value);

    /// <summary>As <see cref="TryRead(JsonElement, KeyDef, out RecordKey)"/> for a key type, such as the target of a reference.</summary>
    public static bool TryRead(JsonElement json, KeyType type, [NotNullWhen(true)] out RecordKey? value)
    {
        value = null;
        switch (json.ValueKind)
        {
            case JsonValueKind.Number when type == KeyType.Int:
                return RecordKey.TryParse(json.GetRawText(), RecordKeyPartType.Integer, out value);
            case JsonValueKind.String when type != KeyType.Int:
                return RecordKey.TryParse(json.GetString(), PartType(type), out value);
            default:
                return false;
        }
    }

    /// <summary>The JSON value of <paramref name="value"/>: a <see cref="long"/> for an integer key, else its text.</summary>
    public static object ToJson(RecordKey value) => value is { IsComposite: false, Types: [RecordKeyPartType.Integer] } ? value.AsInt64() : value.Text;

    /// <summary>The JSON node of <paramref name="value"/>: a number for an integer key, else a string.</summary>
    public static System.Text.Json.Nodes.JsonNode ToJsonNode(RecordKey value) => ToJson(value) switch
    {
        long l => System.Text.Json.Nodes.JsonValue.Create(l),
        _ => System.Text.Json.Nodes.JsonValue.Create(value.Text),
    };

    private static string Describe(KeyType type) => type switch
    {
        KeyType.Int => "integer",
        KeyType.Uuid => "uuid",
        _ => "string",
    };
}
