namespace Karu.Metamodel;

public sealed record EntityDef
{
    /// <param name="feature">Feature folder name, e.g. catalogue.</param>
    /// <param name="declaredFields">Fields in declaration order; the platform id is added in front.</param>
    public EntityDef(string feature, string name, IEnumerable<FieldDef> declaredFields)
    {
        // Defence in depth: identifiers that reach SQL come only from here, and must be boring.
        Table = Naming.Table(feature, name);
        var declared = declaredFields.ToArray();
        if (declared.Any(f => f.Name == "id")) throw new ArgumentException($"Entity {name} declares the reserved field 'id'");
        Feature = feature;
        Name = name;
        QualifiedName = $"{Naming.PascalCase(feature)}.{name}";
        Label = Label.ForEntity(feature, name);
        Fields = [FieldDef.PlatformId, .. declared];
        Id = Fields[0];
        DisplayField = declared.FirstOrDefault(f => f is { Name: "name", Type: FieldType.String })
            ?? declared.FirstOrDefault(f => f.Type == FieldType.String)
            ?? Id;
    }

    public string Feature { get; }
    public string Name { get; }
    public string QualifiedName { get; }
    public string Table { get; }
    public Label Label { get; }
    public IReadOnlyList<FieldDef> Fields { get; }
    public FieldDef Id { get; }

    /// <summary>The field whose value is a record's display text: the declared string field <c>name</c>, else the
    /// first declared string field, else <see cref="Id"/>.</summary>
    public FieldDef DisplayField { get; }

    public FieldDef? Field(string name) => Fields.FirstOrDefault(f => f.Name == name);
}
