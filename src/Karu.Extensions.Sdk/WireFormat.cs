using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace Karu.Extensions.Sdk;

/// <summary>A reference value: the referenced record's key and its display text. <see cref="Id"/> is the key of an
/// integer-keyed target as a <see cref="long"/>; it throws <see cref="InvalidOperationException"/> naming
/// <see cref="Key"/> for a uuid or string key.</summary>
public sealed record RecordRef(RecordKey Key, string Display)
{
    /// <summary>A reference to an integer-keyed record.</summary>
    public RecordRef(long id, string display) : this(RecordKey.Of(id), display) { }

    /// <summary>A reference to an integer-keyed record, from an int id.</summary>
    public RecordRef(int id, string display) : this(RecordKey.Of((long)id), display) { }

    public RecordKey Key { get; } = Key ?? throw new ArgumentNullException(nameof(Key));

    public string Display { get; } = Display ?? throw new ArgumentNullException(nameof(Display));

    /// <summary>The key as a <see cref="long"/>; throws <see cref="InvalidOperationException"/> when the target's key is
    /// not an integer (use <see cref="Key"/>).</summary>
    public long Id => KeyText.AsLong(Key, "the referenced record");

    bool PrintMembers(System.Text.StringBuilder builder)
    {
        builder.Append(Key.Types is [RecordKeyPartType.Integer] ? "Id = " : "Key = ").Append(Key.Text).Append(", Display = ").Append(Display);
        return true;
    }
}

/// <summary>Shared texts and checks of the record key members (<c>Id</c> beside <c>Key</c>) of the SDK types.</summary>
static class KeyText
{
    /// <summary>The key as a long, or <see cref="InvalidOperationException"/> naming <c>Key</c>.</summary>
    public static long AsLong(RecordKey key, string owner) =>
        key.Types is [RecordKeyPartType.Integer] ? (long)key.Parts[0] : throw NotInteger(key, owner);

    public static InvalidOperationException NotInteger(RecordKey key, string owner) =>
        new($"The key of {owner} is {(key.IsComposite ? "composite" : TypeWord(key.Types[0]))}, not an integer; use Key.");

    /// <summary>The key as written on the wire: a JSON number for an integer key, a string otherwise.</summary>
    public static void WriteKey(Utf8JsonWriter writer, RecordKey key)
    {
        if (key.Types is [RecordKeyPartType.Integer]) writer.WriteNumberValue((long)key.Parts[0]);
        else writer.WriteStringValue(key.Text);
    }

    public static void WriteKey(Utf8JsonWriter writer, string name, RecordKey key)
    {
        writer.WritePropertyName(name);
        WriteKey(writer, key);
    }

    /// <summary>Reads a key given no schema: a JSON number is an integer key; a string is a uuid key when it is a
    /// canonical uuid and a string key otherwise (the text is the same either way). Null when it is neither.</summary>
    public static RecordKey? ReadKey(JsonElement json)
    {
        if (json.ValueKind == JsonValueKind.Number)
            return json.TryGetInt64(out var l) && l >= 1 ? RecordKey.Of(l) : null;
        if (json.ValueKind != JsonValueKind.String) return null;
        var text = json.GetString()!;
        if (text.Length == 0) return null;
        return RecordKey.TryParse(text, RecordKeyPartType.Uuid, out var uuid) ? uuid : RecordKey.Of(text);
    }

    /// <summary>Reads a key of a known type: a JSON number for an integer key, a string for another.</summary>
    public static RecordKey? ReadKey(JsonElement json, RecordKeyPartType type) => type switch
    {
        RecordKeyPartType.Integer => json.ValueKind == JsonValueKind.Number && json.TryGetInt64(out var l) && l >= 1 ? RecordKey.Of(l) : null,
        _ => json.ValueKind == JsonValueKind.String && RecordKey.TryParse(json.GetString(), type, out var key) ? key : null,
    };

    public static string TypeWord(RecordKeyPartType type) => type switch
    {
        RecordKeyPartType.Uuid => "uuid",
        RecordKeyPartType.String => "string",
        _ => "int",
    };

    public static string Expected(RecordKeyPartType type) => type switch
    {
        RecordKeyPartType.Integer => "a JSON integer",
        RecordKeyPartType.Uuid => "a lowercase uuid string",
        _ => "a non-empty JSON string",
    };

    /// <summary>A value as a single-part key of <paramref name="type"/>: a matching <see cref="RecordKey"/>, or the
    /// natural CLR value (long or int for an integer key, <see cref="Guid"/> for a uuid, string).</summary>
    public static bool TryKey(RecordKeyPartType type, object? value, out RecordKey? key)
    {
        key = value switch
        {
            RecordKey k when k.Types is [var t] && t == type => k,
            long l when type == RecordKeyPartType.Integer && l >= 1 => RecordKey.Of(l),
            int i when type == RecordKeyPartType.Integer && i >= 1 => RecordKey.Of(i),
            Guid g when type == RecordKeyPartType.Uuid => RecordKey.Of(g),
            string s when type == RecordKeyPartType.String && s.Length > 0 => RecordKey.Of(s),
            _ => null,
        };
        return key is not null;
    }
}

/// <summary>
/// The JSON wire format of contract input and output (extension-sdk spec "JSON wire format", ADR-0005). It is the
/// invocation format, different from the data API's string decimals; <c>Karu.Data</c> converts typed values on both
/// sides.
/// <list type="bullet">
/// <item>id and int are JSON integers; decimals are JSON numbers written with <c>WriteNumberValue(decimal)</c> and read
/// with <c>GetDecimal()</c>, so they never pass through binary floating point; bools are JSON booleans.</item>
/// <item>dates are <c>yyyy-MM-dd</c>; datetimes are UTC <c>yyyy-MM-dd'T'HH:mm:ss.fff'Z'</c>; enums and strings are
/// JSON strings; references are <c>{ "id": 3, "display": "Lumina" }</c>; null is JSON null.</item>
/// </list>
/// A value field is a nested JSON object of its parts (each in its format) or null; it needs its
/// <see cref="FieldSchema"/> (the overloads taking one), because the parts come from the schema.
/// CLR types: id <see cref="long"/>, string and enum <see cref="string"/>, int <see cref="int"/>, decimal
/// <see cref="decimal"/>, bool <see cref="bool"/>, date <see cref="DateOnly"/>, datetime <see cref="System.DateTime"/>
/// (UTC), ref <see cref="RecordRef"/>.
/// </summary>
public static class WireFormat
{
    public const string DateFormat = "yyyy-MM-dd";
    public const string DateTimeFormat = "yyyy-MM-dd'T'HH:mm:ss.fff'Z'";

    /// <summary>The writer options of every JSON text the SDK produces: compact, with relaxed escaping (quotes, accents
    /// and apostrophes stay readable; the text is never embedded in HTML).</summary>
    public static JsonWriterOptions WriterOptions { get; } = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    static readonly string[] DateTimeReadFormats = ["yyyy-MM-dd'T'HH:mm:ss'Z'", "yyyy-MM-dd'T'HH:mm:ss.FFFFFFF'Z'"];
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>The CLR type a value of the kind has inside a record and in <see cref="Read"/>'s result.</summary>
    public static Type ClrType(FieldKind kind) => kind switch
    {
        FieldKind.Id => typeof(long),
        FieldKind.String or FieldKind.Enum => typeof(string),
        FieldKind.Int => typeof(int),
        FieldKind.Decimal => typeof(decimal),
        FieldKind.Bool => typeof(bool),
        FieldKind.Date => typeof(DateOnly),
        FieldKind.DateTime => typeof(System.DateTime),
        FieldKind.Ref => typeof(RecordRef),
        FieldKind.Value => typeof(ValueRecord),
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };

    /// <summary>The CLR type a value of the field has inside a record: as <see cref="ClrType(FieldKind)"/>, except that the
    /// id field of a uuid or string key holds a <see cref="RecordKey"/>.</summary>
    public static Type ClrType(FieldSchema field)
    {
        ArgumentNullException.ThrowIfNull(field);
        return field.Kind == FieldKind.Id && field.Key != RecordKeyPartType.Integer ? typeof(RecordKey) : ClrType(field.Kind);
    }

    /// <summary>The model's name of the kind: id, string, int, decimal, bool, date, datetime, enum or ref.</summary>
    public static string TypeName(FieldKind kind) => kind.ToString().ToLowerInvariant();

    /// <summary>Converts a CLR value to the kind's CLR type (<see cref="ClrType"/>), or returns false. Besides the exact
    /// type it accepts int for id; int and long for decimal; and <see cref="DateTimeOffset"/> or a local
    /// <see cref="System.DateTime"/> for datetime (converted to UTC; an unspecified kind is taken as UTC).</summary>
    public static bool TryConvert(FieldKind kind, object? value, out object? converted)
    {
        converted = null;
        if (value is null) return true;
        if (kind == FieldKind.Value) return false;
        converted = (kind, value) switch
        {
            (FieldKind.Id, long l) => l,
            (FieldKind.Id, int i) => (long)i,
            (FieldKind.Id, RecordKey { IsComposite: false } k) when k.Types[0] == RecordKeyPartType.Integer => (long)k.Parts[0],
            (FieldKind.String or FieldKind.Enum, string s) => s,
            (FieldKind.Int, int i) => i,
            (FieldKind.Decimal, decimal d) => d,
            (FieldKind.Decimal, int i) => (decimal)i,
            (FieldKind.Decimal, long l) => (decimal)l,
            (FieldKind.Bool, bool b) => b,
            (FieldKind.Date, DateOnly d) => d,
            (FieldKind.DateTime, System.DateTime dt) => dt.Kind switch
            {
                DateTimeKind.Utc => dt,
                DateTimeKind.Local => dt.ToUniversalTime(),
                _ => System.DateTime.SpecifyKind(dt, DateTimeKind.Utc),
            },
            (FieldKind.DateTime, DateTimeOffset o) => o.UtcDateTime,
            (FieldKind.Ref, RecordRef r) => r,
            _ => null,
        };
        return converted is not null;
    }

    /// <summary>Writes one value of the kind. Throws <see cref="WireFormatException"/> when the value is not of the
    /// kind (see <see cref="TryConvert"/>).</summary>
    public static void Write(Utf8JsonWriter writer, FieldKind kind, object? value)
    {
        ArgumentNullException.ThrowIfNull(writer);
        if (kind == FieldKind.Value && value is not null) throw new WireFormatException("a value field is written with its field schema");
        if (!TryConvert(kind, value, out var v))
            throw new WireFormatException($"{Grammar.A(TypeName(kind))} value cannot be written from {Grammar.A(value!.GetType().Name)}");
        switch (v)
        {
            case null: writer.WriteNullValue(); break;
            case long l: writer.WriteNumberValue(l); break;
            case int i: writer.WriteNumberValue(i); break;
            case decimal d: writer.WriteNumberValue(d); break;
            case bool b: writer.WriteBooleanValue(b); break;
            case string s: writer.WriteStringValue(s); break;
            case DateOnly d: writer.WriteStringValue(d.ToString(DateFormat, Inv)); break;
            case System.DateTime dt: writer.WriteStringValue(dt.ToString(DateTimeFormat, Inv)); break;
            case RecordRef r:
                writer.WriteStartObject();
                KeyText.WriteKey(writer, "id", r.Key);
                writer.WriteString("display", r.Display);
                writer.WriteEndObject();
                break;
        }
    }

    /// <summary>Reads one value of the kind: null for JSON null, otherwise a value of <see cref="ClrType"/>. Throws
    /// <see cref="WireFormatException"/> on a wrong JSON kind or a malformed value.</summary>
    public static object? Read(FieldKind kind, JsonElement json)
    {
        if (json.ValueKind == JsonValueKind.Null) return null;
        var name = TypeName(kind);
        switch (kind)
        {
            case FieldKind.Value:
                throw new WireFormatException("a value field is read with its field schema");
            case FieldKind.Id:
                return json.ValueKind == JsonValueKind.Number && json.TryGetInt64(out var l) ? l : throw Bad(name, "a JSON integer", json);
            case FieldKind.Int:
                return json.ValueKind == JsonValueKind.Number && json.TryGetInt32(out var i) ? i : throw Bad(name, "a JSON integer", json);
            case FieldKind.Decimal:
                return json.ValueKind == JsonValueKind.Number && json.TryGetDecimal(out var d) ? d : throw Bad(name, "a JSON number", json);
            case FieldKind.Bool:
                return json.ValueKind is JsonValueKind.True or JsonValueKind.False ? json.GetBoolean() : throw Bad(name, "a JSON boolean", json);
            case FieldKind.String:
            case FieldKind.Enum:
                return json.ValueKind == JsonValueKind.String ? json.GetString()! : throw Bad(name, "a JSON string", json);
            case FieldKind.Date:
                if (json.ValueKind == JsonValueKind.String &&
                    DateOnly.TryParseExact(json.GetString(), DateFormat, Inv, DateTimeStyles.None, out var date)) return date;
                throw Bad(name, "a yyyy-MM-dd string", json);
            case FieldKind.DateTime:
                if (json.ValueKind == JsonValueKind.String &&
                    System.DateTime.TryParseExact(json.GetString(), DateTimeReadFormats, Inv,
                        DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var dt)) return dt;
                throw Bad(name, "a UTC ISO 8601 string ending in Z", json);
            case FieldKind.Ref:
                return ReadRef(json);
            default:
                throw new ArgumentOutOfRangeException(nameof(kind), kind, null);
        }
    }

    /// <summary>As <see cref="TryConvert(FieldKind, object?, out object?)"/> for a field, which also accepts a value field:
    /// a <see cref="ValueRecord"/> of the same value object, or a dictionary of part values (a dictionary with an unknown
    /// part throws <see cref="UnknownFieldException"/>, one with a mistyped part <see cref="FieldTypeException"/>).</summary>
    public static bool TryConvert(FieldSchema field, object? value, out object? converted)
    {
        ArgumentNullException.ThrowIfNull(field);
        if (field.Kind is FieldKind.Id or FieldKind.Ref && field.Key != RecordKeyPartType.Integer) return TryConvertKeyed(field, value, out converted);
        if (field.Kind != FieldKind.Value) return TryConvert(field.Kind, value, out converted);
        converted = value switch
        {
            null => null,
            ValueRecord r => r.ValueObject == field.ValueObject ? r : null,
            IReadOnlyDictionary<string, object?> d => ValueRecord.Create(field, d),
            _ => null,
        };
        return value is null || converted is not null;
    }

    static bool TryConvertKeyed(FieldSchema field, object? value, out object? converted)
    {
        converted = null;
        if (value is null) return true;
        if (field.Kind == FieldKind.Id)
        {
            if (!KeyText.TryKey(field.Key, value, out var key)) return false;
            converted = key;
            return true;
        }
        if (value is RecordRef r && r.Key.Types is [var t] && t == field.Key)
        {
            converted = r;
            return true;
        }
        return false;
    }

    /// <summary>As <see cref="Write(Utf8JsonWriter, FieldKind, object?)"/> for a field, a value field as its nested object.</summary>
    public static void Write(Utf8JsonWriter writer, FieldSchema field, object? value)
    {
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(field);
        if (field.Kind is FieldKind.Id or FieldKind.Ref && field.Key != RecordKeyPartType.Integer)
        {
            if (!TryConvertKeyed(field, value, out var keyed))
                throw new WireFormatException($"{Grammar.A(TypeName(field.Kind))} value cannot be written from {Grammar.A(value!.GetType().Name)}");
            switch (keyed)
            {
                case null: writer.WriteNullValue(); break;
                case RecordKey k: writer.WriteStringValue(k.Text); break;
                case RecordRef r:
                    writer.WriteStartObject();
                    KeyText.WriteKey(writer, "id", r.Key);
                    writer.WriteString("display", r.Display);
                    writer.WriteEndObject();
                    break;
            }
            return;
        }
        if (field.Kind != FieldKind.Value) { Write(writer, field.Kind, value); return; }
        if (!TryConvert(field, value, out var v))
            throw new WireFormatException($"a value of '{field.ValueObject}' cannot be written from {Grammar.A(value!.GetType().Name)}");
        if (v is ValueRecord record) record.WriteTo(writer);
        else writer.WriteNullValue();
    }

    /// <summary>As <see cref="Read(FieldKind, JsonElement)"/> for a field, a value field as a <see cref="ValueRecord"/>
    /// (null for JSON null).</summary>
    public static object? Read(FieldSchema field, JsonElement json)
    {
        ArgumentNullException.ThrowIfNull(field);
        if (field.Kind is FieldKind.Id or FieldKind.Ref && field.Key != RecordKeyPartType.Integer)
        {
            if (json.ValueKind == JsonValueKind.Null) return null;
            if (field.Kind == FieldKind.Ref) return ReadRef(json, field.Key);
            return KeyText.ReadKey(json, field.Key) ?? throw Bad(TypeName(field.Kind), KeyText.Expected(field.Key), json);
        }
        if (field.Kind != FieldKind.Value) return Read(field.Kind, json);
        return json.ValueKind == JsonValueKind.Null ? null : ValueRecord.FromJson(field, json);
    }

    /// <summary>As <see cref="TryEffectJson(FieldKind, object?, out JsonElement)"/> for a field; a value field's effect is
    /// its whole nested object (or null).</summary>
    public static bool TryEffectJson(FieldSchema field, object? value, out JsonElement json)
    {
        ArgumentNullException.ThrowIfNull(field);
        if (field.Kind is FieldKind.Id or FieldKind.Ref && field.Key != RecordKeyPartType.Integer)
        {
            json = default;
            if (!TryConvertEffect(field, value, out _)) return false;
            using var keyed = new MemoryStream();
            using (var w = new Utf8JsonWriter(keyed, WriterOptions))
            {
                if (TryKeyOfEffect(field, value) is { } k) w.WriteStringValue(k.Text);
                else w.WriteNullValue();
            }
            using var keyedDoc = JsonDocument.Parse(keyed.ToArray());
            json = keyedDoc.RootElement.Clone();
            return true;
        }
        if (field.Kind != FieldKind.Value) return TryEffectJson(field.Kind, value, out json);
        json = default;
        if (!TryConvert(field, value, out _)) return false;
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer, WriterOptions)) Write(writer, field, value);
        using var doc = JsonDocument.Parse(buffer.ToArray());
        json = doc.RootElement.Clone();
        return true;
    }

    /// <summary>As <see cref="ReadEffect(FieldKind, JsonElement)"/> for a field (a value field as <see cref="Read(FieldSchema, JsonElement)"/>).</summary>
    public static object? ReadEffect(FieldSchema field, JsonElement json)
    {
        ArgumentNullException.ThrowIfNull(field);
        if (field.Kind is FieldKind.Ref or FieldKind.Id && field.Key != RecordKeyPartType.Integer)
        {
            if (json.ValueKind == JsonValueKind.Null) return null;
            return KeyText.ReadKey(json, field.Key) ?? throw Bad(TypeName(field.Kind), $"{KeyText.Expected(field.Key)} (the key)", json);
        }
        return field.Kind == FieldKind.Value ? Read(field, json) : ReadEffect(field.Kind, json);
    }

    /// <summary>Converts the value of an effect (a handler's change, a create value or a run input) to the kind's CLR
    /// type, or returns false. As <see cref="TryConvert"/>, except that a reference is its target's id: a
    /// <see cref="long"/>, an <see cref="int"/> or a <see cref="RecordRef"/> become a <see cref="long"/>.</summary>
    public static bool TryConvertEffect(FieldKind kind, object? value, out object? converted)
    {
        if (kind != FieldKind.Ref) return TryConvert(kind, value, out converted);
        converted = value switch
        {
            null => null,
            long l => l,
            int i => (long)i,
            RecordRef { Key.Types: [RecordKeyPartType.Integer] } r => (long)r.Key.Parts[0],
            RecordKey { Types: [RecordKeyPartType.Integer] } k => (long)k.Parts[0],
            _ => null,
        };
        return value is null || converted is not null;
    }

    /// <summary>As <see cref="TryConvertEffect(FieldKind, object?, out object?)"/> for a field: a reference to, or the id
    /// field of, a uuid or string key takes a <see cref="RecordKey"/> of its type or a <see cref="RecordRef"/> to it (and, for a uuid, a
    /// <see cref="Guid"/>; for a string key, a <see cref="string"/>), and converts to a <see cref="RecordKey"/>. An
    /// integer reference or another kind is as the kind overload.</summary>
    public static bool TryConvertEffect(FieldSchema field, object? value, out object? converted)
    {
        ArgumentNullException.ThrowIfNull(field);
        if (field.Kind is not (FieldKind.Ref or FieldKind.Id) || field.Key == RecordKeyPartType.Integer) return TryConvertEffect(field.Kind, value, out converted);
        converted = TryKeyOfEffect(field, value);
        return value is null || converted is not null;
    }

    static RecordKey? TryKeyOfEffect(FieldSchema field, object? value)
    {
        if (value is RecordRef r) value = r.Key;
        return KeyText.TryKey(field.Key, value, out var key) ? key : null;
    }

    /// <summary>Writes the value of an effect: as <see cref="Write"/>, except that a reference is written as its id, a
    /// JSON integer (see <see cref="TryConvertEffect"/>). Throws <see cref="WireFormatException"/> on a misfit.</summary>
    public static void WriteEffect(Utf8JsonWriter writer, FieldKind kind, object? value)
    {
        ArgumentNullException.ThrowIfNull(writer);
        if (kind != FieldKind.Ref)
        {
            Write(writer, kind, value);
            return;
        }
        if (!TryConvertEffect(kind, value, out var v))
            throw new WireFormatException($"a ref value cannot be written from {Grammar.A(value!.GetType().Name)}; give the id as a long or a RecordRef");
        if (v is long id) writer.WriteNumberValue(id);
        else writer.WriteNullValue();
    }

    /// <summary>The value of an effect as a JSON element (see <see cref="WriteEffect"/>), or false on a misfit.</summary>
    public static bool TryEffectJson(FieldKind kind, object? value, out JsonElement json)
    {
        json = default;
        if (!TryConvertEffect(kind, value, out _)) return false;
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer, WriterOptions)) WriteEffect(writer, kind, value);
        using var doc = JsonDocument.Parse(buffer.ToArray());
        json = doc.RootElement.Clone();
        return true;
    }

    /// <summary>Reads the value of an effect: as <see cref="Read"/>, except that a reference is a JSON integer read as a
    /// <see cref="long"/> id.</summary>
    public static object? ReadEffect(FieldKind kind, JsonElement json)
    {
        if (kind != FieldKind.Ref) return Read(kind, json);
        if (json.ValueKind == JsonValueKind.Null) return null;
        return json.ValueKind == JsonValueKind.Number && json.TryGetInt64(out var l) ? l : throw Bad("ref", "a JSON integer (the id)", json);
    }

    static RecordRef ReadRef(JsonElement json, RecordKeyPartType type = RecordKeyPartType.Integer)
    {
        if (json.ValueKind != JsonValueKind.Object) throw Bad("ref", "a JSON object { id, display }", json);
        var shape = type == RecordKeyPartType.Integer ? "<integer>" : "<string>";
        RecordKey? id = null;
        string? display = null;
        foreach (var p in json.EnumerateObject())
        {
            if (p.Name == "id" && id is null && KeyText.ReadKey(p.Value, type) is { } key) id = key;
            else if (p.Name == "display" && p.Value.ValueKind == JsonValueKind.String) display = p.Value.GetString();
            else throw new WireFormatException($"a ref value is {{ \"id\": {shape}, \"display\": <string> }}; property '{p.Name}' is not accepted");
        }
        if (id is null || display is null)
            throw new WireFormatException($"a ref value is {{ \"id\": {shape}, \"display\": <string> }}; both are required");
        return new RecordRef(id, display);
    }

    static WireFormatException Bad(string type, string expected, JsonElement json) =>
        new($"{Grammar.A(type)} value must be {expected}, not {Describe(json)}");

    static string Describe(JsonElement json) => json.ValueKind switch
    {
        JsonValueKind.String or JsonValueKind.Number => $"{json.ValueKind} {json.GetRawText()}",
        _ => json.ValueKind.ToString(),
    };
}

static class Grammar
{
    /// <summary>"a decimal", "an int".</summary>
    public static string A(string word) => ("aeiouAEIOU".Contains(word[0]) ? "an " : "a ") + word;
}
