using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Karu.Sdk;

/// <summary>Thrown when extension code names a field or child collection the entity does not have.</summary>
public sealed class UnknownFieldException(string message) : KeyNotFoundException(message);

/// <summary>
/// The untyped record: the runtime's own representation of one entity instance (ADR-0004).
/// Values are stored as the CLR type of their YAML field type; children are lists of records.
/// </summary>
public sealed class Record
{
    readonly Dictionary<string, object?> _values = new(StringComparer.Ordinal);
    readonly Dictionary<string, List<Record>> _children = new(StringComparer.Ordinal);

    public Record(EntitySchema schema) => Schema = schema;

    public EntitySchema Schema { get; }
    public string Entity => Schema.Name;

    public T Get<T>(string field)
    {
        var schema = FieldOrThrow(field);
        _values.TryGetValue(field, out var value);
        if (value is null)
        {
            if (default(T) is null) return default!; // reference type or Nullable<T>
            throw new InvalidOperationException($"{Entity}.{field} is null; read it as {typeof(T).Name}? instead.");
        }
        if (value is T t) return t;
        var target = Nullable.GetUnderlyingType(typeof(T)) ?? typeof(T);
        // Widening numeric reads only (int -> decimal/long/double); everything else is a programming error.
        if (value is int i && (target == typeof(decimal) || target == typeof(long) || target == typeof(double)))
            return (T)Convert.ChangeType(i, target, CultureInfo.InvariantCulture);
        throw new InvalidCastException($"{Entity}.{field} is {schema.Type} ({value.GetType().Name}); it cannot be read as {typeof(T).Name}.");
    }

    public void Set(string field, object? value)
    {
        var schema = FieldOrThrow(field);
        if (value is not null && value.GetType() != schema.ClrType)
            throw new InvalidCastException($"{Entity}.{field} is {schema.Type}; cannot store a {value.GetType().Name}.");
        _values[field] = value;
    }

    public IReadOnlyList<Record> Children(string name)
    {
        if (!Schema.Children.ContainsKey(name))
            throw new UnknownFieldException(Unknown("child collection", name, Schema.Children.Keys));
        return _children.TryGetValue(name, out var list) ? list : [];
    }

    public void AddChild(string name, Record child)
    {
        if (!Schema.Children.TryGetValue(name, out var entity))
            throw new UnknownFieldException(Unknown("child collection", name, Schema.Children.Keys));
        if (child.Entity != entity) throw new ArgumentException($"{Entity}.{name} holds {entity}, not {child.Entity}.");
        if (!_children.TryGetValue(name, out var list)) _children[name] = list = [];
        list.Add(child);
    }

    FieldSchema FieldOrThrow(string field) =>
        Schema.Fields.TryGetValue(field, out var f) ? f : throw new UnknownFieldException(Unknown("field", field, Schema.Fields.Keys));

    string Unknown(string what, string name, IEnumerable<string> known)
    {
        var names = known.ToList();
        var best = names.Select(n => (n, d: Distance(n.ToLowerInvariant(), name.ToLowerInvariant()))).OrderBy(x => x.d).FirstOrDefault();
        var hint = best.n is not null && best.d <= 2 ? $" Did you mean '{best.n}'?" : "";
        return $"Entity '{Entity}' has no {what} '{name}'.{hint} Known: {string.Join(", ", names)}.";
    }

    static int Distance(string a, string b)
    {
        var d = new int[a.Length + 1, b.Length + 1];
        for (var i = 0; i <= a.Length; i++) d[i, 0] = i;
        for (var j = 0; j <= b.Length; j++) d[0, j] = j;
        for (var i = 1; i <= a.Length; i++)
            for (var j = 1; j <= b.Length; j++)
                d[i, j] = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
        return d[a.Length, b.Length];
    }

    // ---- JSON (ADR-0005: every contract input is JSON-serialisable) ----

    /// <summary>Builds a record from JSON, strictly: unknown properties and wrong JSON kinds are rejected.</summary>
    public static Record FromJson(JsonElement json, EntitySchema schema, Func<string, EntitySchema> resolve)
    {
        if (json.ValueKind != JsonValueKind.Object) throw new JsonException($"{schema.Name} must be a JSON object.");
        var record = new Record(schema);
        foreach (var p in json.EnumerateObject())
        {
            if (schema.Fields.TryGetValue(p.Name, out var f))
                record._values[p.Name] = p.Value.ValueKind == JsonValueKind.Null ? null : ReadValue(p.Value, f, schema.Name);
            else if (schema.Children.TryGetValue(p.Name, out var childEntity))
            {
                var childSchema = resolve(childEntity);
                foreach (var item in p.Value.EnumerateArray()) record.AddChild(p.Name, FromJson(item, childSchema, resolve));
            }
            else throw new JsonException($"Entity '{schema.Name}' has no field '{p.Name}'.");
        }
        return record;
    }

    static object ReadValue(JsonElement v, FieldSchema f, string entity) => f.Type switch
    {
        "string" or "enum" or "ref" => v.ValueKind == JsonValueKind.String ? v.GetString()! : throw Bad(entity, f, v),
        "int" => v.ValueKind == JsonValueKind.Number ? v.GetInt32() : throw Bad(entity, f, v),
        // GetDecimal parses the JSON text directly: no double in between, so no precision loss.
        "decimal" => v.ValueKind == JsonValueKind.Number ? v.GetDecimal() : throw Bad(entity, f, v),
        "bool" => v.ValueKind is JsonValueKind.True or JsonValueKind.False ? v.GetBoolean() : throw Bad(entity, f, v),
        "date" => DateOnly.ParseExact(v.GetString()!, "yyyy-MM-dd", CultureInfo.InvariantCulture),
        "datetime" => v.GetDateTime(),
        _ => throw Bad(entity, f, v),
    };

    public JsonObject ToJson()
    {
        var o = new JsonObject();
        foreach (var (k, v) in _values) o[k] = v is null ? null : JsonValue.Create(v);
        foreach (var (k, list) in _children) o[k] = new JsonArray(list.Select(c => (JsonNode)c.ToJson()).ToArray());
        return o;
    }

    static JsonException Bad(string entity, FieldSchema f, JsonElement v) => new($"{entity}.{f.Name} is {f.Type}; JSON {v.ValueKind} is not accepted.");
}
