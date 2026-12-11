using System.Text;
using System.Text.Json;

namespace Karu.Extensions.Sdk;

/// <summary>
/// The read-only event an event subscriber receives: the event's qualified name, its source (entity and record id) and
/// its fields. It wraps an <see cref="EntityRecord"/> on the event's schema, so unknown names and wrong types give the
/// record API's did-you-mean and type errors.
/// <para>Wire format (the subscriber input):
/// <c>{"event":"Catalogue.ProductRepriced","source":{"entity":"Catalogue.Product","id":7},"fields":{"sku":"TV-55","price":110.00,"percent":10}}</c>.
/// The source <c>id</c> follows the JSON key rule: a number for an integer key, a string for a uuid or string key
/// (<c>"id":"EU/WEST"</c>). Read without the source entity's schema, a string that is a canonical uuid is a uuid key and
/// any other string a string key; both have the same <see cref="RecordKey.Text"/>.
/// <c>fields</c> holds every field of the schema in schema order when written; a field missing on read is null.</para>
/// </summary>
public sealed class EventRecord
{
    readonly EntityRecord _fields;

    EventRecord(EntityRecord fields, string sourceEntity, RecordKey sourceKey)
    {
        _fields = fields;
        SourceEntity = sourceEntity;
        SourceKey = sourceKey;
    }

    /// <summary>The event's schema: named like the event, its fields, no id.</summary>
    public EntitySchema Schema => _fields.Schema;

    /// <summary>The event's qualified name, e.g. <c>Catalogue.ProductRepriced</c>.</summary>
    public string Event => _fields.Entity;

    /// <summary>The qualified name of the entity whose command emitted the event, e.g. <c>Catalogue.Product</c>.</summary>
    public string SourceEntity { get; }

    /// <summary>The key of the record the emitting command saved.</summary>
    public RecordKey SourceKey { get; }

    /// <summary>The id of the record the emitting command saved, for an integer key. For a uuid or string key it throws
    /// <see cref="InvalidOperationException"/> naming <see cref="SourceKey"/>.</summary>
    public long SourceId => KeyText.AsLong(SourceKey, SourceEntity + " source");

    /// <summary>Reads a field as <typeparamref name="T"/>, as <see cref="EntityRecord.Get{T}"/> does.</summary>
    public T Get<T>(string field) => _fields.Get<T>(field);

    /// <summary>True when the field's value is null.</summary>
    public bool IsNull(string field) => _fields.IsNull(field);

    /// <summary>Builds an event from CLR values keyed by field name (as <see cref="EntityRecord.Create"/>; unset fields
    /// are null).</summary>
    /// <exception cref="ArgumentException">The schema has an id, computed, enum or ref field, the source entity is empty
    /// or the source id is not positive.</exception>
    public static EventRecord Create(EntitySchema schema, string sourceEntity, long sourceId, IReadOnlyDictionary<string, object?> values)
    {
        ArgumentNullException.ThrowIfNull(schema);
        ArgumentNullException.ThrowIfNull(values);
        Check(schema, sourceEntity);
        if (sourceId <= 0) throw new ArgumentOutOfRangeException(nameof(sourceId), sourceId, "An event's source id is a record id (1 or more).");
        return new(EntityRecord.Create(schema, values), sourceEntity, RecordKey.Of(sourceId));
    }

    /// <summary>As the <see cref="long"/> overload, for an int source id.</summary>
    public static EventRecord Create(EntitySchema schema, string sourceEntity, int sourceId, IReadOnlyDictionary<string, object?> values) =>
        Create(schema, sourceEntity, (long)sourceId, values);

    /// <summary>As <see cref="Create(EntitySchema, string, long, IReadOnlyDictionary{string, object?})"/>, from the source
    /// record's key (an integer, uuid or string key).</summary>
    public static EventRecord Create(EntitySchema schema, string sourceEntity, RecordKey sourceKey, IReadOnlyDictionary<string, object?> values)
    {
        ArgumentNullException.ThrowIfNull(schema);
        ArgumentNullException.ThrowIfNull(sourceKey);
        ArgumentNullException.ThrowIfNull(values);
        Check(schema, sourceEntity);
        return new(EntityRecord.Create(schema, values), sourceEntity, sourceKey);
    }

    /// <summary>Reads the subscriber input strictly: an object with exactly <c>event</c> (equal to the schema's name),
    /// <c>source</c> (<c>{entity, id}</c>) and <c>fields</c>. Shape errors throw <see cref="WireFormatException"/>, an
    /// unknown field <see cref="UnknownFieldException"/>.</summary>
    public static EventRecord FromJson(EntitySchema eventSchema, JsonElement json)
    {
        ArgumentNullException.ThrowIfNull(eventSchema);
        EventSchemas.Check(eventSchema, nameof(eventSchema));
        var (name, sourceEntity, sourceKey, fields) = ReadShape(json);
        if (name != eventSchema.QualifiedName)
            throw new WireFormatException($"a subscriber input is for event '{name}', not '{eventSchema.QualifiedName}'");
        return new(EntityRecord.FromJson(eventSchema, fields), sourceEntity, sourceKey);
    }

    /// <summary>The event name of a subscriber input, read with the same strict shape checks as <see cref="FromJson"/>
    /// but without a schema.</summary>
    public static string ReadEventName(JsonElement json) => ReadShape(json).Event;

    /// <summary>The event as subscriber-input JSON (see the class summary).</summary>
    public JsonElement ToJson()
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer, WireFormat.WriterOptions)) WriteTo(writer);
        using var doc = JsonDocument.Parse(buffer.ToArray());
        return doc.RootElement.Clone();
    }

    /// <summary>Writes the event as <see cref="ToJson"/> does.</summary>
    public void WriteTo(Utf8JsonWriter writer)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WriteStartObject();
        writer.WriteString("event", Event);
        writer.WriteStartObject("source");
        writer.WriteString("entity", SourceEntity);
        KeyText.WriteKey(writer, "id", SourceKey);
        writer.WriteEndObject();
        writer.WritePropertyName("fields");
        _fields.WriteTo(writer);
        writer.WriteEndObject();
    }

    /// <summary>The subscriber-input JSON as compact text.</summary>
    public override string ToString()
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer, WireFormat.WriterOptions)) WriteTo(writer);
        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    static void Check(EntitySchema schema, string sourceEntity)
    {
        EventSchemas.Check(schema, nameof(schema));
        if (schema.IdField is not null) throw new ArgumentException($"Event '{schema.QualifiedName}' has no id field.", nameof(schema));
        if (string.IsNullOrEmpty(sourceEntity)) throw new ArgumentException("An event needs its source entity.", nameof(sourceEntity));
    }

    static (string Event, string SourceEntity, RecordKey SourceKey, JsonElement Fields) ReadShape(JsonElement json)
    {
        if (json.ValueKind != JsonValueKind.Object) throw Bad($"must be a JSON object, not {json.ValueKind}");
        string? name = null, entity = null;
        RecordKey? id = null;
        JsonElement? fields = null;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var p in json.EnumerateObject())
        {
            if (!seen.Add(p.Name)) throw Bad($"has property '{p.Name}' twice");
            switch (p.Name)
            {
                case "event":
                    name = p.Value.ValueKind == JsonValueKind.String ? p.Value.GetString() : throw Bad("has an event that is not a string");
                    break;
                case "source":
                    (entity, id) = ReadSource(p.Value);
                    break;
                case "fields":
                    fields = p.Value.ValueKind == JsonValueKind.Object ? p.Value : throw Bad("has fields that are not an object");
                    break;
                default: throw Bad($"has the unknown property '{p.Name}'");
            }
        }
        if (string.IsNullOrEmpty(name)) throw Bad("has no event");
        if (entity is null || id is null) throw Bad("has no source");
        if (fields is null) throw Bad("has no fields");
        return (name, entity, id, fields.Value);
    }

    static (string Entity, RecordKey Id) ReadSource(JsonElement json)
    {
        if (json.ValueKind != JsonValueKind.Object) throw Bad("has a source that is not an object");
        string? entity = null;
        RecordKey? id = null;
        foreach (var p in json.EnumerateObject())
        {
            if (p.Name == "entity" && entity is null && p.Value.ValueKind == JsonValueKind.String) entity = p.Value.GetString();
            else if (p.Name == "id" && id is null && KeyText.ReadKey(p.Value) is { } key) id = key;
            else throw Bad($"has a source with the bad property '{p.Name}'; a source is {{ \"entity\": <string>, \"id\": <integer or string> }}");
        }
        if (string.IsNullOrEmpty(entity) || id is null)
            throw Bad("has a source without its entity or a positive id");
        return (entity, id);
    }

    static WireFormatException Bad(string what) => new($"a subscriber input {what}");
}
