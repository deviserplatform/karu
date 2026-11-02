namespace Karu.Extensions.Sdk;

/// <summary>The type of a field as an extension sees it. It mirrors the model's field types, but is the SDK's own
/// enum, so extension authors never depend on platform internals (design D1, D5).</summary>
public enum FieldKind { Id, String, Int, Decimal, Bool, Date, DateTime, Enum, Ref }

/// <summary>The kind of a contract: a calculation returns a value, a rule returns a <see cref="RuleResult"/>. The SDK's
/// own enum, apart from the metamodel's <c>Karu.Metamodel.ContractKind</c>.</summary>
public enum ContractKind { Calculation, Rule }

/// <summary>One field of an entity as an extension sees it.</summary>
/// <param name="Name">The field name as declared in YAML (e.g. <c>price</c>).</param>
/// <param name="Kind">The field's type.</param>
/// <param name="IsComputed">True for a field computed by a calculation. Calculations cannot read such fields.</param>
public sealed record FieldSchema(string Name, FieldKind Kind, bool IsComputed = false)
{
    public string Name { get; } = string.IsNullOrEmpty(Name)
        ? throw new ArgumentException("A field schema needs a name.", nameof(Name))
        : Name;
}

/// <summary>An entity as an extension sees it: its qualified name and its fields in declaration order.</summary>
public sealed class EntitySchema
{
    readonly Dictionary<string, FieldSchema> _byName;

    /// <param name="qualifiedName">The entity's qualified name, e.g. <c>Catalogue.Product</c>.</param>
    /// <param name="fields">The fields in declaration order. Names are unique, and at most one field is an id.</param>
    public EntitySchema(string qualifiedName, IEnumerable<FieldSchema> fields)
    {
        if (string.IsNullOrEmpty(qualifiedName)) throw new ArgumentException("An entity schema needs a name.", nameof(qualifiedName));
        ArgumentNullException.ThrowIfNull(fields);
        QualifiedName = qualifiedName;
        Fields = fields.ToArray();
        _byName = new Dictionary<string, FieldSchema>(StringComparer.Ordinal);
        foreach (var field in Fields)
        {
            ArgumentNullException.ThrowIfNull(field, nameof(fields));
            if (!_byName.TryAdd(field.Name, field))
                throw new ArgumentException($"Entity '{qualifiedName}' lists field '{field.Name}' twice.", nameof(fields));
        }
        var ids = Fields.Where(f => f.Kind == FieldKind.Id).ToArray();
        if (ids.Length > 1) throw new ArgumentException($"Entity '{qualifiedName}' has more than one id field.", nameof(fields));
        if (ids.Length == 1 && ids[0].IsComputed) throw new ArgumentException($"Entity '{qualifiedName}': the id field cannot be computed.", nameof(fields));
        IdField = ids.FirstOrDefault();
    }

    /// <summary>The qualified name, e.g. <c>Catalogue.Product</c>.</summary>
    public string QualifiedName { get; }

    /// <summary>The fields in declaration order.</summary>
    public IReadOnlyList<FieldSchema> Fields { get; }

    /// <summary>The field of kind <see cref="FieldKind.Id"/>, or null when the schema has none.</summary>
    public FieldSchema? IdField { get; }

    /// <summary>The field with that exact (ordinal) name, or null.</summary>
    public FieldSchema? Find(string name) => _byName.GetValueOrDefault(name);

    public bool HasField(string name) => _byName.ContainsKey(name);

    public override string ToString() => QualifiedName;
}

/// <summary>A contract as the invoker sees it: name, kind, input entity and, for a calculation, the output type.</summary>
public sealed record ContractSchema
{
    /// <param name="qualifiedName">The contract's qualified name, e.g. <c>Catalogue.IsPremium</c>.</param>
    /// <param name="output">A calculation's output: String, Int, Decimal, Bool, Date or DateTime. Null for a rule.</param>
    public ContractSchema(string qualifiedName, ContractKind kind, EntitySchema input, FieldKind? output)
    {
        if (string.IsNullOrEmpty(qualifiedName)) throw new ArgumentException("A contract schema needs a name.", nameof(qualifiedName));
        ArgumentNullException.ThrowIfNull(input);
        if (kind == ContractKind.Calculation && output is null)
            throw new ArgumentException($"Calculation '{qualifiedName}' needs an output type.", nameof(output));
        if (kind == ContractKind.Rule && output is not null)
            throw new ArgumentException($"Rule '{qualifiedName}' has no output type.", nameof(output));
        if (output is FieldKind.Id or FieldKind.Enum or FieldKind.Ref)
            throw new ArgumentException($"Calculation '{qualifiedName}' cannot return {output}.", nameof(output));
        QualifiedName = qualifiedName;
        Kind = kind;
        Input = input;
        Output = output;
    }

    public string QualifiedName { get; }
    public ContractKind Kind { get; }
    public EntitySchema Input { get; }
    public FieldKind? Output { get; }
}
