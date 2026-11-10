namespace Karu.Metamodel;

/// <summary>A value object of a feature (ADR-0009): an ordered group of scalar part fields that an entity field holds
/// with <c>value: &lt;Name&gt;</c>. Its parts are templates: their <see cref="FieldDef.Column"/> is the part's own
/// column (<c>postal_code</c>), and <see cref="FieldDef.ForValue"/> prefixes it with the value field's column.</summary>
public sealed record ValueObjectDef
{
    /// <param name="feature">Feature folder name, e.g. customers.</param>
    /// <param name="fields">Scalar part fields in declaration order: no references, value fields, computed or unique
    /// parts.</param>
    public ValueObjectDef(string feature, string name, IEnumerable<FieldDef> fields)
    {
        var parts = fields.ToArray();
        if (parts.Length == 0) throw new ArgumentException($"Value object {name} needs at least one field", nameof(fields));
        foreach (var p in parts)
        {
            if (p.Type is FieldType.Ref or FieldType.Value or FieldType.Id)
                throw new ArgumentException($"Value object {name}: field '{p.Name}' must be a scalar field, not {p.Type}");
            if (p.IsComputed || p.Unique)
                throw new ArgumentException($"Value object {name}: field '{p.Name}' cannot be computed or unique");
        }
        if (parts.Select(p => p.Name).Distinct().Count() != parts.Length)
            throw new ArgumentException($"Value object {name} declares a field twice");
        Feature = feature;
        Name = name;
        QualifiedName = $"{Naming.PascalCase(feature)}.{name}";
        Fields = Array.AsReadOnly(parts);
    }

    public string Feature { get; }
    public string Name { get; }
    /// <summary>Feature qualifier and name, e.g. Customers.Address.</summary>
    public string QualifiedName { get; }
    public IReadOnlyList<FieldDef> Fields { get; }

    public FieldDef? Field(string name) => Fields.FirstOrDefault(f => f.Name == name);
}
