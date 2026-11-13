namespace Karu.Metamodel;

/// <summary>A port of a feature (ADR-0026): an outside service a command handler calls, with its operations. Declared in
/// <c>ports:</c> of a feature file and bound to an adapter in <c>infra/connectors.yaml</c>; the application model only
/// names the port, never the adapter.</summary>
public sealed record PortDef
{
    readonly IReadOnlyList<PortOperationDef> _operations;

    /// <param name="name">Port name, e.g. TaxRegistry.</param>
    /// <param name="feature">Folder name of the declaring feature, e.g. customers.</param>
    /// <param name="operations">The operations in declaration order.</param>
    public PortDef(string name, string feature, IReadOnlyList<PortOperationDef> operations)
    {
        if (string.IsNullOrEmpty(name)) throw new ArgumentException("A port has a name", nameof(name));
        if (string.IsNullOrEmpty(feature)) throw new ArgumentException($"Port {name} needs its feature", nameof(feature));
        ArgumentNullException.ThrowIfNull(operations);
        Name = name;
        Feature = feature;
        _operations = Array.AsReadOnly(operations.ToArray());
    }

    public string Name { get; }
    /// <summary>Folder name of the declaring feature, e.g. customers.</summary>
    public string Feature { get; }
    /// <summary>The operations in declaration order.</summary>
    public IReadOnlyList<PortOperationDef> Operations => _operations;

    /// <summary>e.g. Customers.TaxRegistry.</summary>
    public string QualifiedName => $"{Naming.PascalCase(Feature)}.{Name}";

    /// <summary>An operation by name, or null.</summary>
    public PortOperationDef? Find(string operation) => _operations.FirstOrDefault(o => o.Name == operation);
}

/// <summary>One call of a port: the fields sent and the fields answered, each in declaration order. Every field is
/// nullable (add-connector-ports design D1.7).</summary>
public sealed record PortOperationDef
{
    readonly IReadOnlyList<PortFieldDef> _input;
    readonly IReadOnlyList<PortFieldDef> _output;

    public PortOperationDef(string name, IReadOnlyList<PortFieldDef> input, IReadOnlyList<PortFieldDef> output)
    {
        if (string.IsNullOrEmpty(name)) throw new ArgumentException("An operation has a name", nameof(name));
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(output);
        Name = name;
        _input = Array.AsReadOnly(input.ToArray());
        _output = Array.AsReadOnly(output.ToArray());
    }

    public string Name { get; }
    public IReadOnlyList<PortFieldDef> Input => _input;
    public IReadOnlyList<PortFieldDef> Output => _output;
}

/// <summary>A field of a port operation: a scalar (string, int, decimal, bool, date, datetime) or a value object with its
/// parts. Enums, references, ids and lists are not port field types (KARU929).</summary>
public sealed record PortFieldDef
{
    readonly IReadOnlyList<FieldDef> _parts;

    /// <param name="valueObject">Value fields only: the qualified value object, e.g. Customers.Address.</param>
    /// <param name="parts">Value fields only: the value object's part fields in declaration order (the value object's own
    /// field definitions, so their columns are the part's own).</param>
    public PortFieldDef(string name, FieldType type, string? valueObject = null, IReadOnlyList<FieldDef>? parts = null)
    {
        if (string.IsNullOrEmpty(name)) throw new ArgumentException("A port field has a name", nameof(name));
        if (type is not (FieldType.String or FieldType.Int or FieldType.Decimal or FieldType.Bool or FieldType.Date
            or FieldType.DateTime or FieldType.Value))
            throw new ArgumentException($"Port field '{name}': a port field is string, int, decimal, bool, date, datetime or a value object, not {type}", nameof(type));
        if (type == FieldType.Value)
        {
            if (valueObject == null || !valueObject.Contains('.') || parts == null || parts.Count == 0)
                throw new ArgumentException($"Port field '{name}' is a value object field and needs a qualified value object and its parts", nameof(valueObject));
        }
        else if (valueObject != null || parts is { Count: > 0 })
            throw new ArgumentException($"Port field '{name}' of type {type} cannot have a value object or parts", nameof(valueObject));
        Name = name;
        Type = type;
        ValueObject = type == FieldType.Value ? valueObject : null;
        _parts = Array.AsReadOnly((type == FieldType.Value ? parts! : []).ToArray());
    }

    public string Name { get; }
    public FieldType Type { get; }
    /// <summary>The qualified value object of a <see cref="FieldType.Value"/> field, e.g. Customers.Address; else null.</summary>
    public string? ValueObject { get; }
    /// <summary>The parts of a value field; empty for the scalar types.</summary>
    public IReadOnlyList<FieldDef> Parts => _parts;
}
