using System.Text.Json.Serialization;

namespace Karu.Metamodel;

public sealed record EntityDef
{
    /// <param name="feature">Feature folder name, e.g. catalogue.</param>
    /// <param name="declaredFields">Fields in declaration order; the platform id and deletedAt are added in front.</param>
    /// <param name="isAggregate">True for an aggregate root (<c>aggregate: true</c>); needed for <paramref name="children"/>.</param>
    /// <param name="children">The root's child collections in declaration order.</param>
    /// <param name="owner">For a child entity: its root and collection; needs <paramref name="ownerField"/>.</param>
    /// <param name="ownerField">For a child entity: the owner field from <see cref="FieldDef.ForOwner"/>, placed after
    /// deletedAt.</param>
    /// <param name="storage">The storage properties; null or <see cref="EntityStorage.Managed"/> for a managed entity. A
    /// mapped entity needs <paramref name="table"/> and <paramref name="id"/>, has no platform <c>deletedAt</c> field, and
    /// its <see cref="Fields"/> are <c>[id, (owner), ..declared]</c>.</param>
    /// <param name="table">A mapped entity's table name (<see cref="Naming.EnsureMappedName"/> rules).</param>
    /// <param name="id">A mapped entity's key field, from <see cref="FieldDef.ForMappedId"/>.</param>
    /// <param name="key">The key of an entity that declares <c>id:</c> or maps one; null derives it from <see cref="Fields"/>[0]:
    /// <see cref="KeyDef.Surrogate"/> for a managed entity, a declared key of the mapped id's type and the storage's
    /// <see cref="EntityStorage.KeyGeneration"/> for a mapped one. A managed entity's declared key part replaces the platform
    /// id as <c>Fields[0]</c>; a mapped entity's key part must be <paramref name="id"/>. A child entity cannot have an
    /// assigned key.</param>
    /// <exception cref="ArgumentException">A child entity is given an assigned key; or a single-part key's part is not a
    /// field <c>id</c> of type id; or a composite key's part is not one of the declared fields (add-composite-keys: a
    /// composite entity has no <c>id</c> field, no <paramref name="id"/>, and its key parts are among its declared fields;
    /// a child's owner field may itself be a key part).</exception>
    public EntityDef(string feature, string name, IEnumerable<FieldDef> declaredFields, bool isAggregate = false,
        IEnumerable<ChildCollectionDef>? children = null, OwnerDef? owner = null, FieldDef? ownerField = null,
        EntityStorage? storage = null, string? table = null, FieldDef? id = null, KeyDef? key = null)
    {
        Storage = storage ?? EntityStorage.Managed;
        var composite = key is { Parts.Count: > 1 };
        if (Storage.IsMapped)
        {
            if (composite)
            {
                if (table == null || id != null) throw new ArgumentException($"Mapped composite-keyed entity {name} needs its table and has no id field");
            }
            else
            {
                if (table == null || id == null) throw new ArgumentException($"Mapped entity {name} needs its table and its id field");
                if (id is not { Type: FieldType.Id, Name: "id" })
                    throw new ArgumentException($"Entity {name}: the mapped id must be a field named 'id' of type id");
            }
            Naming.EnsureMappedName(table, "table");
            if (Storage.Schema != null) Naming.EnsureMappedName(Storage.Schema, "schema");
            Table = table;
        }
        else
        {
            if (table != null || id != null) throw new ArgumentException($"Entity {name} is managed and keeps its derived table and id");
            // Defence in depth: identifiers that reach SQL come only from here, and must be boring.
            Table = Naming.Table(feature, name);
        }
        if (key != null)
        {
            if (composite)
            {
                if (isAggregate || (children ?? []).Any())
                    throw new ArgumentException($"Entity {name}: a composite-keyed entity cannot own children");
            }
            else
            {
                if (key.Parts.Count != 1) throw new ArgumentException($"Entity {name}: a key needs at least one part");
                if (key.Single is not { Type: FieldType.Id, Name: "id" })
                    throw new ArgumentException($"Entity {name}: the key part must be a field named 'id' of type id");
                if (Storage.IsMapped && !ReferenceEquals(key.Single, id) && key.Single != id)
                    throw new ArgumentException($"Entity {name}: the key of a mapped entity must be its id field");
                if (key.Assigned && owner != null)
                    throw new ArgumentException($"Child entity {name} cannot have an assigned key");
            }
        }
        var declared = declaredFields.ToArray();
        if (composite)
            foreach (var part in key!.Parts)
                if (!declared.Contains(part))
                    throw new ArgumentException($"Entity {name}: key part '{part.Name}' is not one of its declared fields");
        // A composite child whose key has the reference to its root: that part is the owner (add-composite-keys, aggregates).
        var ownerInKey = composite && ownerField != null && key!.Parts.Contains(ownerField);
        if (declared.Any(f => f.Name == "id")) throw new ArgumentException($"Entity {name} declares the reserved field 'id'");
        if (declared.Any(f => f.Name == FieldDef.PlatformDeletedAt.Name))
            throw new ArgumentException($"Entity {name} declares the reserved field 'deletedAt'");
        if ((owner == null) != (ownerField == null))
            throw new ArgumentException($"Entity {name}: a child entity needs both its owner and its owner field");
        if (ownerField != null && (ownerField.Type != FieldType.Ref || !ownerField.Required || ownerField.Target!.QualifiedName != owner!.Root
                || (!ownerInKey && (!ownerField.ReadOnly || !ownerField.IsPlatform))))
            throw new ArgumentException($"Entity {name}: the owner field must be a required, read-only platform reference to {owner?.Root}");
        if (ownerField != null && !ownerInKey && declared.Any(f => f.Name == ownerField.Name))
            throw new ArgumentException($"Entity {name} declares '{ownerField.Name}', which is its owner field");
        Feature = feature;
        Name = name;
        QualifiedName = $"{Naming.PascalCase(feature)}.{name}";
        Label = Label.ForEntity(feature, name);
        DeclaredFields = declared;
        var extraOwner = ownerField != null && !ownerInKey ? new[] { ownerField } : [];
        Fields = composite
            ? Storage.IsMapped ? [.. extraOwner, .. declared] : [FieldDef.PlatformDeletedAt, .. extraOwner, .. declared]
            : Storage.IsMapped
            ? (ownerField == null ? [id!, .. declared] : [id!, ownerField, .. declared])
            : ownerField == null ? [key?.Single ?? FieldDef.PlatformId, FieldDef.PlatformDeletedAt, .. declared]
            : [key?.Single ?? FieldDef.PlatformId, FieldDef.PlatformDeletedAt, ownerField, .. declared];
        IsAggregate = isAggregate;
        Owner = owner;
        OwnerField = ownerField;
        if (owner != null && isAggregate) throw new ArgumentException($"Child entity {name} cannot be an aggregate root");
        Children = (children ?? []).ToArray();
        Key = key ?? (Storage.IsMapped
            ? new KeyDef([Fields[0]], KeySource.Declared, Fields[0].KeyType, Storage.KeyGeneration == KeyGeneration.None,
                Storage.KeyGeneration, Fields[0].Max is { } max ? (int)max : null)
            : KeyDef.Surrogate(Fields[0]));
        Columns = Fields.SelectMany(f => f.Type == FieldType.Value ? f.Parts : f.HasColumn ? [f] : Array.Empty<FieldDef>()).ToArray();
        DisplayField = declared.FirstOrDefault(f => f is { Name: "name", Type: FieldType.String, HasColumn: true })
            ?? declared.FirstOrDefault(f => f is { Type: FieldType.String, HasColumn: true })
            ?? Key.Parts[0];
    }

    public string Feature { get; }
    public string Name { get; }
    public string QualifiedName { get; }
    /// <summary>The table name: derived for a managed entity, the storage file's for a mapped one.</summary>
    public string Table { get; }
    public Label Label { get; }
    /// <summary>The storage properties; <see cref="EntityStorage.Managed"/> for a managed entity.</summary>
    public EntityStorage Storage { get; }
    /// <summary>True for a mapped entity: Karu reads and writes an existing table and never creates it.</summary>
    [JsonIgnore] public bool IsMapped => Storage.IsMapped;
    /// <summary>The PostgreSQL schema of a mapped table; null for the connection's current schema and for managed entities.</summary>
    [JsonIgnore] public string? Schema => Storage.Schema;
    /// <summary>How records stop being live: the platform <c>deleted_at</c> for a managed entity, else the storage file's.</summary>
    [JsonIgnore] public SoftDeleteDef SoftDelete => Storage.SoftDelete;
    /// <summary>True when the entity cannot be created, updated or deleted through Karu (<c>readOnly</c> in the storage file).</summary>
    [JsonIgnore] public bool ReadOnly => Storage.ReadOnly;
    /// <summary>True when records can be deleted at all (soft or hard); false when deletes are disabled or the entity is read-only.</summary>
    [JsonIgnore] public bool DeleteAllowed => !Storage.ReadOnly && Storage.DeleteMode != DeleteMode.Disabled;
    /// <summary>True when the entity has the platform <c>deletedAt</c> field, so <see cref="DeletedAt"/> may be read: managed entities only.</summary>
    [JsonIgnore] public bool HasDeletedAt => !IsMapped;
    /// <summary>True when <paramref name="action"/> is possible on the entity at all, whoever the caller is: reads always;
    /// create and update unless read-only; delete unless read-only or deletes are disabled. Permissions are a separate check.</summary>
    public bool Allows(StandardAction action) => action switch
    {
        StandardAction.Read => true,
        StandardAction.Create or StandardAction.Update => !ReadOnly,
        StandardAction.Delete => DeleteAllowed,
        _ => throw new ArgumentOutOfRangeException(nameof(action), action, null),
    };
    /// <summary>Platform fields first: <c>[id, deletedAt, ...declared]</c> (design D1); a child entity has its owner field
    /// after deletedAt: <c>[id, deletedAt, customer, ...declared]</c>.</summary>
    public IReadOnlyList<FieldDef> Fields { get; }
    /// <summary>The declared fields in declaration order, without the platform fields.</summary>
    public IReadOnlyList<FieldDef> DeclaredFields { get; }
    /// <summary>The entity's id field; always equals <see cref="Key"/>.<see cref="KeyDef.Single"/>.</summary>
    /// <exception cref="InvalidOperationException">The entity has a composite key and no <c>id</c> field.</exception>
    public FieldDef Id => Key.Single;
    /// <summary>The entity's key (add-record-keys design D4): the surrogate platform id unless the model declares one.
    /// Not serialized.</summary>
    [JsonIgnore] public KeyDef Key { get; }
    /// <summary>The platform soft-delete field (column <c>deleted_at</c>) of a managed entity. Not serialized: it is
    /// <c>Fields[1]</c> (<c>Fields[0]</c> of a composite-keyed entity, which has no id field before it), and a mapped entity has none.</summary>
    /// <exception cref="InvalidOperationException">For a mapped entity, which has no such field (see <see cref="HasDeletedAt"/>
    /// and <see cref="SoftDelete"/>).</exception>
    [JsonIgnore] public FieldDef DeletedAt => HasDeletedAt ? Fields[Key.Parts.Count > 1 ? 0 : 1]
        : throw new InvalidOperationException($"Mapped entity {QualifiedName} has no deletedAt field; use SoftDelete");
    /// <summary>True for an aggregate root (<c>aggregate: true</c>).</summary>
    public bool IsAggregate { get; }
    /// <summary>The root's child collections in declaration order; empty for other entities. Settable with <c>with</c>
    /// (the builder adds each collection's readonlyWhen once every entity exists).</summary>
    public IReadOnlyList<ChildCollectionDef> Children
    {
        get => _children;
        init
        {
            var list = value.ToArray();
            if (list.Length > 0 && !IsAggregate) throw new ArgumentException($"Entity {Name} declares children and needs isAggregate");
            if (list.Select(c => c.Name).Distinct().Count() != list.Length)
                throw new ArgumentException($"Entity {Name} declares a collection twice");
            _children = Array.AsReadOnly(list);
        }
    }
    readonly IReadOnlyList<ChildCollectionDef> _children = [];
    /// <summary>For a child entity: the root and collection that own it; null otherwise.</summary>
    public OwnerDef? Owner { get; }
    /// <summary>True when the entity is the child of an aggregate root's collection.</summary>
    public bool IsChild => Owner != null;
    /// <summary>For a child entity: the platform owner field (<c>customer</c>, column <c>customer_id</c>); null
    /// otherwise.</summary>
    public FieldDef? OwnerField { get; }

    /// <summary>A child collection by name, or null.</summary>
    public ChildCollectionDef? Child(string name) => Children.FirstOrDefault(c => c.Name == name);

    /// <summary>The storage columns in <see cref="Fields"/> order: every field with a column
    /// (<see cref="FieldDef.HasColumn"/>, so not computed fields that are not stored), with each value field replaced in
    /// place by its <see cref="FieldDef.Parts"/>.</summary>
    public IReadOnlyList<FieldDef> Columns { get; }

    /// <summary>The field whose value is a record's display text: the declared string field <c>name</c>, else the
    /// first declared string field, else <see cref="Id"/>. Fields without a column are skipped.</summary>
    public FieldDef DisplayField { get; }

    /// <summary>A field by name, or a value field's part by its storage name (<c>billing.line1</c>, see
    /// <see cref="FieldDef.StorageName"/>), so storage writes keyed by column names reach part columns; null when
    /// neither exists.</summary>
    public FieldDef? Field(string name)
    {
        var field = Fields.FirstOrDefault(f => f.Name == name);
        if (field != null) return field;
        var dot = name.IndexOf('.');
        if (dot < 0) return null;
        var owner = Fields.FirstOrDefault(f => f.Name == name[..dot]);
        return owner is { Type: FieldType.Value } ? owner.Part(name[(dot + 1)..]) : null;
    }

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

    /// <summary>The qualified name of the row filter contract that narrows which records a caller sees (e.g.
    /// Catalogue.ProductsForRole); null when absent.</summary>
    public string? RowFilter
    {
        get => _rowFilter;
        init => _rowFilter = value != null && !value.Contains('.')
            ? throw new ArgumentException($"Entity {Name}: the row filter must be a qualified contract name, e.g. Catalogue.ProductsForRole")
            : value;
    }
    readonly string? _rowFilter;

    /// <summary>The row filter written in YAML (<c>rowFilter: { where, staff }</c>, add-yaml-row-filters); null when the
    /// entity has none. Exclusive with <see cref="RowFilter"/>, the contract name: an entity has one or the other.</summary>
    public RowFilterDef? RowFilterWhere { get; init; }

    /// <summary>Who owns a record (add-record-ownership): the owner field and staff roles, or the reference through
    /// which the record belongs to the owner of another record; null when the entity is not owned.</summary>
    /// <exception cref="ArgumentException">On a child entity; or the field is not a declared, read-only string field;
    /// or the via field is not a declared reference.</exception>
    public OwnershipDef? Ownership
    {
        get => _ownership;
        init
        {
            if (value is not null)
            {
                if (IsChild) throw new ArgumentException($"Entity {Name} is a child entity and cannot have an ownership");
                if (value.Field is { } owner && DeclaredFields.FirstOrDefault(f => f.Name == owner) is not { Type: FieldType.String, ReadOnly: true, IsComputed: false })
                    throw new ArgumentException($"Entity {Name}: the owner field '{owner}' must be a declared, read-only string field");
                if (value.Via is { } via && DeclaredFields.FirstOrDefault(f => f.Name == via) is not { Type: FieldType.Ref })
                    throw new ArgumentException($"Entity {Name}: the ownership via '{via}' must be a declared reference field");
            }
            _ownership = value;
        }
    }
    readonly OwnershipDef? _ownership;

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

    /// <summary>The record's name only: the synthesized text would read <see cref="DeletedAt"/>, which a mapped entity lacks.</summary>
    public override string ToString() => $"EntityDef {QualifiedName}";

    /// <summary>True when <paramref name="field"/> is the field of one of the entity's state machines.</summary>
    public bool IsStateField(FieldDef field) => StateMachines.Any(m => m.Field == field.Name);

    /// <summary>True when <paramref name="field"/> is the owner field of the entity's <see cref="Ownership"/>.</summary>
    public bool IsOwnerField(FieldDef field) => Ownership?.Field is { } owner && owner == field.Name;

    /// <summary>The state machine on <paramref name="field"/>, or null.</summary>
    public StateMachineDef? StateMachine(string field) => StateMachines.FirstOrDefault(m => m.Field == field);
}

/// <summary>An entity's ownership (add-record-ownership): exactly one of <paramref name="Field"/> (the declared string
/// field holding the owner's identity) and <paramref name="Via"/> (a reference field; the record belongs to the owner of
/// the referenced record). <paramref name="Staff"/> lists the roles that see every record; it is empty with
/// <paramref name="Via"/>, which uses the target's staff roles.</summary>
public sealed record OwnershipDef
{
    public OwnershipDef(string? field, string? via, IReadOnlyList<string>? staff = null)
    {
        if ((field is null) == (via is null)) throw new ArgumentException("An ownership names exactly one of field and via");
        if (via is not null && staff is { Count: > 0 }) throw new ArgumentException("An ownership via a reference takes its staff roles from the target");
        Field = field;
        Via = via;
        Staff = Array.AsReadOnly((staff ?? []).ToArray());
    }

    public string? Field { get; }
    public string? Via { get; }
    public IReadOnlyList<string> Staff { get; }
}

/// <summary>A row filter written in YAML (add-yaml-row-filters design D2): <paramref name="Condition"/> narrows every read and
/// write check of the entity for callers without one of the <paramref name="Staff"/> roles; it takes no parameters and
/// is checked when the model loads. Staff may be empty (every caller except the platform job caller is filtered).</summary>
public sealed record RowFilterDef
{
    public RowFilterDef(ConditionDef condition, IReadOnlyList<string>? staff = null)
    {
        ArgumentNullException.ThrowIfNull(condition);
        Condition = condition;
        Staff = Array.AsReadOnly((staff ?? []).ToArray());
    }

    public ConditionDef Condition { get; }
    public IReadOnlyList<string> Staff { get; }
}
