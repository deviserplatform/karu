using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace Karu.Extensions.Sdk;

/// <summary>A reference value: the referenced record's id and its display text.</summary>
public sealed record RecordRef(long Id, string Display)
{
    public string Display { get; } = Display ?? throw new ArgumentNullException(nameof(Display));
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
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };

    /// <summary>The model's name of the kind: id, string, int, decimal, bool, date, datetime, enum or ref.</summary>
    public static string TypeName(FieldKind kind) => kind.ToString().ToLowerInvariant();

    /// <summary>Converts a CLR value to the kind's CLR type (<see cref="ClrType"/>), or returns false. Besides the exact
    /// type it accepts int for id; int and long for decimal; and <see cref="DateTimeOffset"/> or a local
    /// <see cref="System.DateTime"/> for datetime (converted to UTC; an unspecified kind is taken as UTC).</summary>
    public static bool TryConvert(FieldKind kind, object? value, out object? converted)
    {
        converted = null;
        if (value is null) return true;
        converted = (kind, value) switch
        {
            (FieldKind.Id, long l) => l,
            (FieldKind.Id, int i) => (long)i,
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
                writer.WriteNumber("id", r.Id);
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

    static RecordRef ReadRef(JsonElement json)
    {
        if (json.ValueKind != JsonValueKind.Object) throw Bad("ref", "a JSON object { id, display }", json);
        long? id = null;
        string? display = null;
        foreach (var p in json.EnumerateObject())
        {
            if (p.Name == "id" && p.Value.ValueKind == JsonValueKind.Number && p.Value.TryGetInt64(out var l)) id = l;
            else if (p.Name == "display" && p.Value.ValueKind == JsonValueKind.String) display = p.Value.GetString();
            else throw new WireFormatException($"a ref value is {{ \"id\": <integer>, \"display\": <string> }}; property '{p.Name}' is not accepted");
        }
        if (id is null || display is null)
            throw new WireFormatException("a ref value is { \"id\": <integer>, \"display\": <string> }; both are required");
        return new RecordRef(id.Value, display);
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
