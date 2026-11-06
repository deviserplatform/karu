namespace Karu.Metamodel;

public sealed record EntityDef
{
    /// <param name="feature">Feature folder name, e.g. catalogue.</param>
    /// <param name="declaredFields">Fields in declaration order; the platform id and deletedAt are added in front.</param>
    public EntityDef(string feature, string name, IEnumerable<FieldDef> declaredFields)
    {
        // Defence in depth: identifiers that reach SQL come only from here, and must be boring.
        Table = Naming.Table(feature, name);
        var declared = declaredFields.ToArray();
        if (declared.Any(f => f.Name == "id")) throw new ArgumentException($"Entity {name} declares the reserved field 'id'");
        if (declared.Any(f => f.Name == FieldDef.PlatformDeletedAt.Name))
            throw new ArgumentException($"Entity {name} declares the reserved field 'deletedAt'");
        Feature = feature;
        Name = name;
        QualifiedName = $"{Naming.PascalCase(feature)}.{name}";
        Label = Label.ForEntity(feature, name);
        DeclaredFields = declared;
        Fields = [FieldDef.PlatformId, FieldDef.PlatformDeletedAt, .. declared];
        Id = Fields[0];
        DeletedAt = Fields[1];
        Columns = Fields.Where(f => f.HasColumn).ToArray();
        DisplayField = declared.FirstOrDefault(f => f is { Name: "name", Type: FieldType.String, HasColumn: true })
            ?? declared.FirstOrDefault(f => f is { Type: FieldType.String, HasColumn: true })
            ?? Id;
    }

    public string Feature { get; }
    public string Name { get; }
    public string QualifiedName { get; }
    public string Table { get; }
    public Label Label { get; }
    /// <summary>Platform fields first: <c>[id, deletedAt, ...declared]</c> (design D1).</summary>
    public IReadOnlyList<FieldDef> Fields { get; }
    /// <summary>The declared fields in declaration order, without the platform fields.</summary>
    public IReadOnlyList<FieldDef> DeclaredFields { get; }
    public FieldDef Id { get; }
    /// <summary>The platform soft-delete field (column <c>deleted_at</c>).</summary>
    public FieldDef DeletedAt { get; }

    /// <summary>The fields that have a database column (<see cref="FieldDef.HasColumn"/>), in <see cref="Fields"/> order:
    /// every field except computed fields that are not stored.</summary>
    public IReadOnlyList<FieldDef> Columns { get; }

    /// <summary>The field whose value is a record's display text: the declared string field <c>name</c>, else the
    /// first declared string field, else <see cref="Id"/>. Fields without a column are skipped.</summary>
    public FieldDef DisplayField { get; }

    public FieldDef? Field(string name) => Fields.FirstOrDefault(f => f.Name == name);

    /// <summary>The entity's state machines in declaration order; empty when it has none. Each machine's field must be a
    /// declared enum field of this entity (the builder also makes it read-only and gives it a default).</summary>
    public IReadOnlyList<StateMachineDef> StateMachines
    {
        get => _stateMachines;
        init
        {
            foreach (var m in value)
                if (DeclaredFields.FirstOrDefault(f => f.Name == m.Field) is not { Type: FieldType.Enum })
                    throw new ArgumentException($"Entity {Name}: the state machine field '{m.Field}' is not a declared enum field");
            _stateMachines = value.ToArray();
        }
    }
    readonly IReadOnlyList<StateMachineDef> _stateMachines = [];

    /// <summary>While this condition is true for a record, the record cannot be updated; null when absent.</summary>
    public ConditionDef? ReadonlyWhen { get; init; }

    /// <summary>The entity's read, create, update and delete role lists; <see cref="EntityPermissions.None"/> when
    /// the feature has no entry for it.</summary>
    public EntityPermissions Permissions { get; init; } = EntityPermissions.None;

    /// <summary>Registry-only previous entity name; does not affect the storage table name.</summary>
    public string? RenamedFrom { get; init; }

    /// <summary>Qualified names of the entity's rule contracts (e.g. Catalogue.PremiumNeedsWarranty), in declaration
    /// order; empty when it has none.</summary>
    public IReadOnlyList<string> Rules
    {
        get => _rules;
        init => _rules = Qualified(value, $"Entity {Name}");
    }
    readonly IReadOnlyList<string> _rules = [];

    internal static string[] Qualified(IReadOnlyList<string> rules, string owner) =>
        rules.Any(r => !r.Contains('.'))
            ? throw new ArgumentException($"{owner}: rules must be qualified contract names, e.g. Catalogue.PremiumNeedsWarranty")
            : rules.ToArray();

    /// <summary>True when <paramref name="field"/> is the field of one of the entity's state machines.</summary>
    public bool IsStateField(FieldDef field) => StateMachines.Any(m => m.Field == field.Name);

    /// <summary>The state machine on <paramref name="field"/>, or null.</summary>
    public StateMachineDef? StateMachine(string field) => StateMachines.FirstOrDefault(m => m.Field == field);
}
