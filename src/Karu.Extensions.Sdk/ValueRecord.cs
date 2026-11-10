using System.Text.Json;

namespace Karu.Extensions.Sdk;

/// <summary>
/// The read-only value of a value field as an extension sees it (add-children-and-value-objects D9): the parts of one
/// value object (<c>Customers.Address</c>), each a scalar read like a field of <see cref="EntityRecord"/>. An optional
/// value field with no value is null in the record (<see cref="EntityRecord.GetValueObject"/> returns null), never an empty
/// <see cref="ValueRecord"/>. On the wire it is a nested JSON object <c>{ "line1": "...", "city": "..." }</c> of the
/// parts in declaration order, each in its wire format; a part missing from the input is null.
/// </summary>
public sealed class ValueRecord
{
    readonly object?[] _values;
    readonly Dictionary<string, int> _index;

    ValueRecord(FieldSchema field)
    {
        Field = field;
        _values = new object?[field.Parts!.Count];
        _index = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < field.Parts.Count; i++) _index[field.Parts[i].Name] = i;
    }

    /// <summary>The value field's schema.</summary>
    public FieldSchema Field { get; }

    /// <summary>The qualified value object, e.g. <c>Customers.Address</c>.</summary>
    public string ValueObject => Field.ValueObject!;

    /// <summary>The parts in declaration order.</summary>
    public IReadOnlyList<FieldSchema> Parts => Field.Parts!;

    /// <summary>Reads a part as <typeparamref name="T"/>: string (string and enum parts), int, decimal, bool,
    /// <see cref="DateOnly"/> or <see cref="DateTime"/> (UTC), or their nullable forms. A null read as a value type that
    /// cannot be null throws <see cref="FieldTypeException"/>; an unknown part throws <see cref="UnknownFieldException"/>
    /// naming the value object.</summary>
    public T Get<T>(string part)
    {
        var (schema, value) = Read(part);
        var requested = typeof(T);
        var underlying = Nullable.GetUnderlyingType(requested) ?? requested;
        var expected = WireFormat.ClrType(schema.Kind);
        if (underlying != expected)
            throw new FieldTypeException(ValueObject, part,
                $"{ValueObject}.{part} is {WireFormat.TypeName(schema.Kind)}; read it as {expected.Name}, not as {TypeName(requested)}.");
        if (value is null)
        {
            if (requested.IsValueType && Nullable.GetUnderlyingType(requested) is null)
                throw new FieldTypeException(ValueObject, part, $"{ValueObject}.{part} is null; read it as {requested.Name}? instead.");
            return default!;
        }
        return (T)value;
    }

    /// <summary>True when the part's value is null.</summary>
    public bool IsNull(string part) => Read(part).Value is null;

    /// <summary>The parts as CLR values keyed by part name, in declaration order (what <see cref="Create"/> accepts).</summary>
    public IReadOnlyDictionary<string, object?> ToDictionary()
    {
        var result = new Dictionary<string, object?>(_values.Length, StringComparer.Ordinal);
        for (var i = 0; i < _values.Length; i++) result[Parts[i].Name] = _values[i];
        return result;
    }

    (FieldSchema Schema, object? Value) Read(string part)
    {
        ArgumentNullException.ThrowIfNull(part);
        if (!_index.TryGetValue(part, out var i)) throw Unknown(Field, part);
        return (Parts[i], _values[i]);
    }

    /// <summary>Builds the value of <paramref name="field"/> (a <see cref="FieldKind.Value"/> field) from wire-format JSON,
    /// strictly: the input must be an object, a property the value object does not have throws
    /// <see cref="UnknownFieldException"/>, a wrong JSON kind <see cref="WireFormatException"/>. A missing part is null.</summary>
    public static ValueRecord FromJson(FieldSchema field, JsonElement json)
    {
        CheckField(field);
        if (json.ValueKind != JsonValueKind.Object)
            throw new WireFormatException($"the value of '{field.ValueObject}' must be a JSON object of its parts, not {json.ValueKind}");
        var record = new ValueRecord(field);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var p in json.EnumerateObject())
        {
            if (!record._index.TryGetValue(p.Name, out var i)) throw Unknown(field, p.Name);
            if (!seen.Add(p.Name)) throw new WireFormatException($"the value of '{field.ValueObject}' has part '{p.Name}' twice");
            try
            {
                record._values[i] = WireFormat.Read(field.Parts![i].Kind, p.Value);
            }
            catch (WireFormatException e)
            {
                throw new WireFormatException($"{p.Name}: {e.Message}");
            }
        }
        return record;
    }

    /// <summary>Builds a value from CLR values keyed by part name (see <see cref="WireFormat.TryConvert(FieldKind, object?, out object?)"/>
    /// for the accepted types). Unset parts are null. An unknown part throws <see cref="UnknownFieldException"/>, a value of
    /// the wrong type <see cref="FieldTypeException"/>.</summary>
    public static ValueRecord Create(FieldSchema field, IReadOnlyDictionary<string, object?> values)
    {
        CheckField(field);
        ArgumentNullException.ThrowIfNull(values);
        var record = new ValueRecord(field);
        foreach (var (name, value) in values)
        {
            if (!record._index.TryGetValue(name, out var i)) throw Unknown(field, name);
            var part = field.Parts![i];
            if (!WireFormat.TryConvert(part.Kind, value, out var converted))
                throw new FieldTypeException(field.ValueObject!, name,
                    $"{field.ValueObject}.{name} is {WireFormat.TypeName(part.Kind)}; {Grammar.A(value!.GetType().Name)} value cannot be stored in it.");
            record._values[i] = converted;
        }
        return record;
    }

    /// <summary>The value as a wire-format JSON object, one property per part in declaration order.</summary>
    public JsonElement ToJson()
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer, WireFormat.WriterOptions)) WriteTo(writer);
        using var doc = JsonDocument.Parse(buffer.ToArray());
        return doc.RootElement.Clone();
    }

    /// <summary>Writes the value as <see cref="ToJson"/> does.</summary>
    public void WriteTo(Utf8JsonWriter writer)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WriteStartObject();
        for (var i = 0; i < _values.Length; i++)
        {
            writer.WritePropertyName(Parts[i].Name);
            WireFormat.Write(writer, Parts[i].Kind, _values[i]);
        }
        writer.WriteEndObject();
    }

    public override string ToString() => ValueObject;

    static void CheckField(FieldSchema field)
    {
        ArgumentNullException.ThrowIfNull(field);
        if (field.Kind != FieldKind.Value)
            throw new ArgumentException($"Field '{field.Name}' is {WireFormat.TypeName(field.Kind)}, not a value field.", nameof(field));
    }

    static UnknownFieldException Unknown(FieldSchema field, string part) =>
        new(field.ValueObject!, part, field.Parts!.Select(p => p.Name), "Value object");

    static string TypeName(Type t) => Nullable.GetUnderlyingType(t) is { } u ? u.Name + "?" : t.Name;
}
