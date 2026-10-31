namespace Karu.Sdk;

/// <summary>Schema of one entity, as the runtime knows it from YAML.</summary>
public sealed class EntitySchema
{
    public EntitySchema(string name, IEnumerable<FieldSchema> fields, IReadOnlyDictionary<string, string> children)
    {
        Name = name;
        Fields = fields.ToDictionary(f => f.Name, StringComparer.Ordinal);
        Children = children;
    }

    public string Name { get; }
    public IReadOnlyDictionary<string, FieldSchema> Fields { get; }
    /// <summary>Child collection name -> child entity name.</summary>
    public IReadOnlyDictionary<string, string> Children { get; }

    public bool HasMember(string name) => Fields.ContainsKey(name) || Children.ContainsKey(name);
}

public sealed record FieldSchema(string Name, string Type, bool Required = false, IReadOnlyList<string>? Values = null, string? Ref = null)
{
    /// <summary>CLR type a value of this field is stored as inside a <see cref="Record"/>.</summary>
    public Type ClrType => ClrTypeFor(Type);

    public static Type ClrTypeFor(string yamlType) => yamlType switch
    {
        "string" or "enum" or "ref" => typeof(string),
        "int" => typeof(int),
        "decimal" => typeof(decimal),
        "bool" => typeof(bool),
        "date" => typeof(DateOnly),
        "datetime" => typeof(DateTime),
        _ => throw new NotSupportedException($"Unknown field type '{yamlType}'"),
    };
}
