using System.Text.Json;

namespace Karu.Extensions.Sdk;

/// <summary>
/// The untyped, read-only record an extension receives (ADR-0004). It holds a value, possibly null, for every field of
/// its <see cref="EntitySchema"/>; a field missing from the input is null.
/// <para>A record built for a calculation (<see cref="ForCalculation"/>) does not hold computed fields: reading one
/// throws <see cref="ComputedFieldException"/>, and an input that carries a non-null value for one is rejected.</para>
/// </summary>
public sealed class EntityRecord
{
    readonly object?[] _values;
    readonly Dictionary<string, int> _index;

    EntityRecord(EntitySchema schema, bool forCalculation)
    {
        Schema = schema;
        ForCalculation = forCalculation;
        _values = new object?[schema.Fields.Count];
        _index = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < schema.Fields.Count; i++) _index[schema.Fields[i].Name] = i;
    }

    public EntitySchema Schema { get; }

    /// <summary>The entity's qualified name, e.g. <c>Catalogue.Product</c>.</summary>
    public string Entity => Schema.QualifiedName;

    /// <summary>True when the record was built as a calculation's input (computed fields are not readable).</summary>
    public bool ForCalculation { get; }

    /// <summary>The record id: the value of the schema's id field; null before the first save or when the schema has no
    /// id field.</summary>
    public long? Id => Schema.IdField is { } f ? (long?)_values[_index[f.Name]] : null;

    /// <summary>Reads a field as <typeparamref name="T"/>: string (string and enum fields), int, decimal, bool,
    /// <see cref="DateOnly"/>, <see cref="DateTime"/> (UTC), long (the id), <see cref="RecordRef"/> or <see cref="ValueRecord"/>, or
    /// their nullable forms. A null read as a value type that cannot be null throws <see cref="FieldTypeException"/>.</summary>
    public T Get<T>(string field)
    {
        var (schema, value) = Read(field);
        var requested = typeof(T);
        var underlying = Nullable.GetUnderlyingType(requested) ?? requested;
        var expected = WireFormat.ClrType(schema.Kind);
        if (underlying != expected)
        {
            var how = schema.Kind switch
            {
                FieldKind.Ref => $"read it with Ref(\"{field}\")",
                FieldKind.Value => $"read it with GetValueObject(\"{field}\")",
                _ => $"read it as {expected.Name}",
            };
            throw new FieldTypeException(Entity, field,
                $"{Entity}.{field} is {WireFormat.TypeName(schema.Kind)}; {how}, not as {TypeName(requested)}.");
        }
        if (value is null)
        {
            if (requested.IsValueType && Nullable.GetUnderlyingType(requested) is null)
                throw new FieldTypeException(Entity, field, $"{Entity}.{field} is null; read it as {requested.Name}? instead.");
            return default!;
        }
        return (T)value;
    }

    /// <summary>True when the field's value is null.</summary>
    public bool IsNull(string field) => Read(field).Value is null;

    /// <summary>Reads a reference field as id plus display text; null when the reference is not set.</summary>
    public RecordRef? Ref(string field)
    {
        var (schema, value) = Read(field);
        if (schema.Kind != FieldKind.Ref)
            throw new FieldTypeException(Entity, field,
                $"{Entity}.{field} is {WireFormat.TypeName(schema.Kind)}; Ref() reads ref fields only, read it as {WireFormat.ClrType(schema.Kind).Name}.");
        return (RecordRef?)value;
    }

    /// <summary>Reads a value field as its parts; null when the field has no value. A field that is not a value field
    /// throws <see cref="FieldTypeException"/>.</summary>
    public ValueRecord? GetValueObject(string field)
    {
        var (schema, value) = Read(field);
        if (schema.Kind != FieldKind.Value)
            throw new FieldTypeException(Entity, field,
                $"{Entity}.{field} is {WireFormat.TypeName(schema.Kind)}; GetValueObject() reads value fields only, read it as {WireFormat.ClrType(schema.Kind).Name}.");
        return (ValueRecord?)value;
    }

    (FieldSchema Schema, object? Value) Read(string field)
    {
        ArgumentNullException.ThrowIfNull(field);
        if (!_index.TryGetValue(field, out var i))
            throw new UnknownFieldException(Entity, field, Schema.Fields.Select(f => f.Name));
        var schema = Schema.Fields[i];
        if (ForCalculation && schema.IsComputed)
            throw new ComputedFieldException(Entity, field, $"{Entity}.{field} is calculated; calculations cannot read it.");
        return (schema, _values[i]);
    }

    /// <summary>Builds a record from wire-format JSON, strictly: the input must be an object, a property the entity
    /// does not have throws <see cref="UnknownFieldException"/>, a wrong JSON kind throws
    /// <see cref="WireFormatException"/>. A missing property is null. With <paramref name="forCalculation"/>, a
    /// computed field must be absent or null, otherwise <see cref="ComputedFieldException"/>.</summary>
    public static EntityRecord FromJson(EntitySchema schema, JsonElement json, bool forCalculation = false)
    {
        ArgumentNullException.ThrowIfNull(schema);
        if (json.ValueKind != JsonValueKind.Object)
            throw new WireFormatException($"the input for '{schema.QualifiedName}' must be a JSON object, not {json.ValueKind}");
        var record = new EntityRecord(schema, forCalculation);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var p in json.EnumerateObject())
        {
            var i = record.IndexOrThrow(p.Name);
            if (!seen.Add(p.Name))
                throw new WireFormatException($"the input for '{schema.QualifiedName}' has property '{p.Name}' twice");
            var field = schema.Fields[i];
            if (forCalculation && field.IsComputed)
            {
                if (p.Value.ValueKind != JsonValueKind.Null) throw ComputedInInput(schema, field);
                continue;
            }
            try
            {
                record._values[i] = WireFormat.Read(field, p.Value);
            }
            catch (WireFormatException e)
            {
                throw new WireFormatException($"{schema.QualifiedName}.{field.Name}: {e.Message}");
            }
        }
        return record;
    }

    /// <summary>Builds a record from CLR values keyed by field name (see <see cref="WireFormat.TryConvert"/> for the
    /// accepted types). Unset fields are null. An unknown name throws <see cref="UnknownFieldException"/>, a value of the
    /// wrong type <see cref="FieldTypeException"/>. With <paramref name="forCalculation"/>, a computed field must be
    /// unset or null, otherwise <see cref="ComputedFieldException"/>.</summary>
    public static EntityRecord Create(EntitySchema schema, IReadOnlyDictionary<string, object?> values, bool forCalculation = false)
    {
        ArgumentNullException.ThrowIfNull(schema);
        ArgumentNullException.ThrowIfNull(values);
        var record = new EntityRecord(schema, forCalculation);
        foreach (var (name, value) in values)
        {
            var i = record.IndexOrThrow(name);
            var field = schema.Fields[i];
            if (forCalculation && field.IsComputed)
            {
                if (value is not null) throw ComputedInInput(schema, field);
                continue;
            }
            if (!WireFormat.TryConvert(field, value, out var converted))
                throw new FieldTypeException(schema.QualifiedName, name,
                    $"{schema.QualifiedName}.{name} is {WireFormat.TypeName(field.Kind)}; {Grammar.A(value!.GetType().Name)} value cannot be stored in it.");
            record._values[i] = converted;
        }
        return record;
    }

    /// <summary>The record as a wire-format JSON object, one property per field in schema order (computed fields left
    /// out when <see cref="ForCalculation"/>).</summary>
    public JsonElement ToJson()
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer, WireFormat.WriterOptions)) WriteTo(writer);
        using var doc = JsonDocument.Parse(buffer.ToArray());
        return doc.RootElement.Clone();
    }

    /// <summary>Writes the record as <see cref="ToJson"/> does.</summary>
    public void WriteTo(Utf8JsonWriter writer)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WriteStartObject();
        for (var i = 0; i < Schema.Fields.Count; i++)
        {
            var field = Schema.Fields[i];
            if (ForCalculation && field.IsComputed) continue;
            writer.WritePropertyName(field.Name);
            WireFormat.Write(writer, field, _values[i]);
        }
        writer.WriteEndObject();
    }

    public override string ToString() => $"{Entity}#{Id?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "new"}";

    int IndexOrThrow(string name) =>
        _index.TryGetValue(name, out var i) ? i : throw new UnknownFieldException(Entity, name, Schema.Fields.Select(f => f.Name));

    static ComputedFieldException ComputedInInput(EntitySchema schema, FieldSchema field) =>
        new(schema.QualifiedName, field.Name, $"{schema.QualifiedName}.{field.Name} is calculated; a calculation's input cannot hold it.");

    static string TypeName(Type t) => Nullable.GetUnderlyingType(t) is { } u ? u.Name + "?" : t.Name;
}
