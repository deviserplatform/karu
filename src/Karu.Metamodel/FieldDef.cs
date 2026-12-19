namespace Karu.Metamodel;

/// <summary>The resolved target of a reference field: the target entity's qualified name (e.g. Catalogue.Brand) and
/// table. Strings instead of an <see cref="EntityDef"/>, so self references do not create object cycles. A mapped target
/// also carries its <paramref name="Schema"/> (null: the current schema) and <paramref name="KeyColumn"/>, so DDL and joins
/// never assume <c>id</c>; <paramref name="Mapped"/> says the names come from a storage file (their letter case is kept).</summary>
/// <param name="KeyType">The key type of the target entity; omitted from the JSON when it is the default (<see cref="Metamodel.KeyType.Int"/>).</param>
/// <param name="KeyMaxLength">The declared <c>max</c> of the target's string id, for dialects whose foreign key columns must have the
/// length of the column they reference; null for other keys and when unknown. Never serialized.</param>
public sealed record ReferenceTarget(string QualifiedName, string Table, string? Schema = null, string KeyColumn = "id", bool Mapped = false,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    KeyType KeyType = KeyType.Int,
    [property: System.Text.Json.Serialization.JsonIgnore]
    int? KeyMaxLength = null);

/// <summary>Where a snapshot field copies its value from (ADR-0034).</summary>
/// <param name="Path">The declared path, e.g. <c>product.category.taxClass</c>.</param>
/// <param name="Reference">The first segment: a reference field of the same entity, whose change triggers the copy.</param>
/// <param name="Source">The field at the end of the path (a stored scalar field or a value-object part).</param>
public sealed record SnapshotDef(string Path, string Reference, FieldDef Source)
{
    /// <summary>The path from the referenced record: <c>category.taxClass</c> for <c>product.category.taxClass</c>.</summary>
    public string TargetPath => Path[(Reference.Length + 1)..];
}

public sealed partial record FieldDef
{
    public const int DefaultPrecision = 15;
    public const int DefaultScale = 2;

    /// <param name="target">Set for <see cref="FieldType.Ref"/> fields only.</param>
    /// <param name="renamedFrom">The field's previous name (the <c>renamedFrom</c> hint), or null.</param>
    /// <param name="computed">The qualified calculation contract that computes the field (e.g. Catalogue.IsPremium), or
    /// null for a field that is not computed.</param>
    /// <param name="stored">True when the computed value is kept in a column; needs <paramref name="computed"/>.</param>
    /// <param name="valueObject">Value fields only: the qualified value object, e.g. Customers.Address.</param>
    /// <param name="parts">Value fields only: the expanded part fields, columns prefixed with <paramref name="column"/>
    /// (build them with <see cref="ForValue"/>).</param>
    /// <param name="platform">True for a child entity's owner field (see <see cref="ForOwner"/>).</param>
    /// <param name="physicalType">The declared storage type of the column from a storage file (for example <c>smallint</c>),
    /// or null; it sets <see cref="IntegerWidth"/>.</param>
    /// <param name="mapped">True for a field of a mapped entity: names follow <see cref="Naming.EnsureMappedName"/> and the
    /// columns of value-object parts need no common prefix.</param>
    /// <param name="keyType">The key type of an <see cref="FieldType.Id"/> field (default <see cref="Metamodel.KeyType.Int"/>);
    /// no other field can have another one.</param>
    public FieldDef(
        string name, FieldType type, string column, Label label,
        bool required = false, bool unique = false, decimal? min = null, decimal? max = null,
        IReadOnlyList<string>? enumValues = null, IReadOnlyList<Label>? enumLabels = null,
        int precision = DefaultPrecision, int scale = DefaultScale, bool readOnly = false,
        ReferenceTarget? target = null, string? defaultValue = null, string? renamedFrom = null,
        string? computed = null, bool stored = false, string? valueObject = null,
        IReadOnlyList<FieldDef>? parts = null, bool platform = false, string? physicalType = null, bool mapped = false, KeyType keyType = KeyType.Int)
    {
        if (mapped) Naming.EnsureMappedName(column, "column");
        else Naming.EnsureStorageName(column, "column");
        if (type == FieldType.Ref && target == null)
            throw new ArgumentException($"Reference field '{name}' needs a target");
        if (type != FieldType.Ref && target != null)
            throw new ArgumentException($"Field '{name}' of type {type} cannot have a reference target");
        if (target != null)
        {
            if (mapped || target.Mapped) Naming.EnsureMappedName(target.Table, "table");
            else Naming.EnsureStorageName(target.Table, "table");
            if (target.Mapped) Naming.EnsureMappedName(target.KeyColumn, "column");
            if (target.Schema != null) Naming.EnsureMappedName(target.Schema, "schema");
        }
        if (defaultValue != null && (type != FieldType.Enum || !(enumValues ?? []).Contains(defaultValue)))
            throw new ArgumentException($"Field '{name}': a default must be one of the values of an enum field");
        if (stored && computed == null)
            throw new ArgumentException($"Field '{name}': stored needs computed; only computed fields are stored", nameof(stored));
        if (computed != null && required)
            throw new ArgumentException($"Field '{name}' is computed and cannot be required", nameof(required));
        if (computed != null && !computed.Contains('.'))
            throw new ArgumentException($"Field '{name}': the computing contract must be qualified, e.g. Catalogue.IsPremium", nameof(computed));
        if (type == FieldType.Value)
        {
            if (valueObject == null || !valueObject.Contains('.') || parts == null || parts.Count == 0)
                throw new ArgumentException($"Value field '{name}' needs a qualified value object and its parts, e.g. FieldDef.ForValue");
            if (unique || computed != null || target != null)
                throw new ArgumentException($"Value field '{name}' cannot be unique, computed or a reference");
            foreach (var p in parts)
                if (p.Type is FieldType.Ref or FieldType.Value or FieldType.Id || p.IsComputed || (!mapped && !p.Column.StartsWith(column + "_", StringComparison.Ordinal)))
                    throw new ArgumentException($"Value field '{name}': part '{p.Name}' must be a scalar field with a column '{column}_...'");
        }
        else if (valueObject != null || parts != null)
            throw new ArgumentException($"Field '{name}' of type {type} cannot have value-object parts");
        if (platform && type != FieldType.Ref)
            throw new ArgumentException($"Field '{name}': only an owner reference can be a declared platform field", nameof(platform));
        if (keyType != KeyType.Int && type != FieldType.Id)
            throw new ArgumentException($"Field '{name}' of type {type} cannot have the key type {keyType}", nameof(keyType));
        Name = name;
        Type = type;
        KeyType = keyType;
        Column = column;
        Label = label;
        Required = required;
        Unique = unique;
        Min = min;
        Max = max;
        EnumValues = (enumValues ?? []).ToArray();
        EnumLabels = (enumLabels ?? []).ToArray();
        Precision = precision;
        Scale = scale;
        ReadOnly = readOnly;
        Target = target;
        Default = defaultValue;
        RenamedFrom = renamedFrom;
        Computed = computed;
        Stored = stored;
        ValueObject = valueObject;
        Parts = Array.AsReadOnly((parts ?? []).ToArray());
        _platform = platform;
        PhysicalType = physicalType;
    }

    public string Name { get; }
    public FieldType Type { get; }
    /// <summary>The key type of an id field; <see cref="Metamodel.KeyType.Int"/> for every other field. Not serialized.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public KeyType KeyType { get; }
    public string Column { get; }
    public Label Label { get; }
    public bool Required { get; }
    public bool Unique { get; }
    public decimal? Min { get; }
    public decimal? Max { get; }
    public IReadOnlyList<string> EnumValues { get; }
    public IReadOnlyList<Label> EnumLabels { get; }
    public int Precision { get; }
    public int Scale { get; }
    public bool ReadOnly { get; }
    /// <summary>The referenced entity, for <see cref="FieldType.Ref"/> fields; null otherwise.</summary>
    public ReferenceTarget? Target { get; }
    /// <summary>The value of a new record (enum fields only, one of <see cref="EnumValues"/>); null when absent.</summary>
    public string? Default { get; }
    /// <summary>The field's previous name from the <c>renamedFrom</c> hint, which tells the migration generator to
    /// rename the column instead of dropping it; null when absent. It has no other runtime effect and is not stored in
    /// the snapshot.</summary>
    public string? RenamedFrom { get; }
    /// <summary>The qualified calculation contract that computes the field, e.g. Catalogue.IsPremium; null when the
    /// field is not computed.</summary>
    public string? Computed { get; }
    /// <summary>True for a computed field whose value is kept in a column and recalculated on every save.</summary>
    public bool Stored { get; }
    /// <summary>The qualified value object of a <see cref="FieldType.Value"/> field (e.g. Customers.Address); null
    /// otherwise.</summary>
    public string? ValueObject { get; }
    /// <summary>A value field's parts in the value object's order: scalar fields named as the part, with column
    /// <c>&lt;field column&gt;_&lt;part column&gt;</c> (billing_line1) and <see cref="Required"/> = field required and
    /// part required. Empty for other fields.</summary>
    public IReadOnlyList<FieldDef> Parts { get; }
    readonly bool _platform;
    /// <summary>The declared storage type of the column (<c>type</c> in the storage file), as written; null when none.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? PhysicalType { get; }
    /// <summary>The width in bits of an integer column, from <see cref="PhysicalType"/>: 16 for <c>smallint</c>/<c>int2</c>,
    /// 32 for <c>integer</c>/<c>int</c>/<c>int4</c>, else 64 (also without a declared type).</summary>
    [System.Text.Json.Serialization.JsonIgnore] public int IntegerWidth => PhysicalType?.Trim().ToLowerInvariant() switch
    {
        "smallint" or "int2" => 16,
        "integer" or "int" or "int4" => 32,
        _ => 64,
    };
    /// <summary>The range of values an integer column holds, from <see cref="PhysicalType"/>: (0, 255) for <c>tinyint</c>, the signed
    /// 16-bit range for <c>smallint</c>/<c>int2</c>, the signed 32-bit range for <c>integer</c>/<c>int</c>/<c>int4</c>, else the
    /// <c>long</c> range (also without a declared type).</summary>
    [System.Text.Json.Serialization.JsonIgnore] public (long Min, long Max) IntegerRange => PhysicalType?.Trim().ToLowerInvariant() switch
    {
        "tinyint" => (0, 255),
        "smallint" or "int2" => (short.MinValue, short.MaxValue),
        "integer" or "int" or "int4" => (int.MinValue, int.MaxValue),
        _ => (long.MinValue, long.MaxValue),
    };
    /// <summary>True for a fixed-length character column (<c>char(n)</c>, <c>character(n)</c>, <c>nchar(n)</c>) declared in
    /// <see cref="PhysicalType"/>: the database pads stored values with spaces. <c>varchar(n)</c>, <c>character varying(n)</c>,
    /// bare <c>char</c>, <c>bpchar</c> and <c>text</c> are not fixed length.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public bool FixedLength => PhysicalType != null && FixedLengthType().IsMatch(PhysicalType);
    [System.Text.RegularExpressions.GeneratedRegex(@"^\s*(char|character|nchar)\s*\(\s*\d+\s*\)\s*$", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant)]
    private static partial System.Text.RegularExpressions.Regex FixedLengthType();
    /// <summary>True when <see cref="Computed"/> is set.</summary>
    public bool IsComputed => Computed != null;
    /// <summary>True when the field has a database column: every field except a computed field that is not stored and a
    /// value field, whose parts have the columns.</summary>
    public bool HasColumn => Type != FieldType.Value && (!IsComputed || Stored);

    /// <summary>The field is required while this condition holds for the record being saved (entity fields only); null
    /// when absent. Set by the builder once every entity exists.</summary>
    public ConditionDef? RequiredWhen { get; init; }
    /// <summary>While this condition is true for the stored record, the field cannot be changed; null when absent. May
    /// use reference paths.</summary>
    public ConditionDef? ReadonlyWhen { get; init; }

    /// <summary>Set for a snapshot field (<c>sku: { snapshot: product.sku }</c>, ADR-0034): the platform copies the value
    /// from the end of the path when the record is created or <see cref="SnapshotDef.Reference"/> changes, and the field
    /// is <see cref="ReadOnly"/> otherwise. Null for other fields. Set by the builder once every entity exists.</summary>
    public SnapshotDef? Snapshot { get; init; }
    /// <summary>Reference fields only: the condition the target record must meet when the reference is set or changed
    /// (<c>refWhen</c>, ADR-0034), on the target's fields and reference paths; null when absent.</summary>
    public ConditionDef? RefWhen { get; init; }
    /// <summary>True when <see cref="Snapshot"/> is set.</summary>
    public bool IsSnapshot => Snapshot != null;

    /// <summary>The part of a value field by name, or null.</summary>
    public FieldDef? Part(string name) => Parts.FirstOrDefault(p => p.Name == name);

    /// <summary>The snapshot and path name of one of this value field's parts: <c>billing.line1</c>.</summary>
    public string StorageName(FieldDef part) => Type == FieldType.Value && Parts.Contains(part)
        ? $"{Name}.{part.Name}" : throw new ArgumentException($"'{part.Name}' is not a part of value field '{Name}'", nameof(part));

    /// <summary>A value field holding <paramref name="valueObject"/>: column <c>snake(name)</c> (no column of its own)
    /// and one part per value-object field, column-prefixed, required only when both are required.</summary>
    /// <param name="partColumns">For a field of a mapped entity: the column and declared physical type of each part by part
    /// name (a part without an entry keeps the derived name); null for a managed entity.</param>
    public static FieldDef ForValue(string name, Label label, ValueObjectDef valueObject, bool required = false,
        bool readOnly = false, string? renamedFrom = null, IReadOnlyDictionary<string, (string Column, string? Type)>? partColumns = null)
    {
        var column = Naming.Column(name);
        var mapped = partColumns != null;
        var parts = valueObject.Fields.Select(p =>
        {
            var (partColumn, partType) = partColumns != null && partColumns.TryGetValue(p.Name, out var c) ? c : ($"{column}_{p.Column}", null);
            return new FieldDef(p.Name, p.Type, partColumn, p.Label,
                required: required && p.Required, min: p.Min, max: p.Max, enumValues: p.EnumValues, enumLabels: p.EnumLabels,
                precision: p.Precision, scale: p.Scale, readOnly: readOnly || p.ReadOnly, defaultValue: p.Default,
                renamedFrom: p.RenamedFrom, physicalType: partType, mapped: mapped);
        }).ToArray();
        return new FieldDef(name, FieldType.Value, column, label, required: required, readOnly: readOnly,
            renamedFrom: renamedFrom, valueObject: valueObject.QualifiedName, parts: parts, mapped: mapped);
    }

    /// <summary>A child entity's owner field: a required, read-only platform reference named after the root in camel
    /// case (Customer → customer, column customer_id).</summary>
    /// <param name="column">For a child of a mapped entity: the owner column from the storage file (the derived name
    /// otherwise).</param>
    /// <param name="physicalType">The declared type of the owner column, or null.</param>
    public static FieldDef ForOwner(string feature, string child, string rootName, ReferenceTarget root,
        string? column = null, string? physicalType = null)
    {
        var name = char.ToLowerInvariant(rootName[0]) + rootName[1..];
        return new FieldDef(name, FieldType.Ref, column ?? Naming.ReferenceColumn(name), Label.ForField(feature, child, name),
            required: true, readOnly: true, target: root, platform: true, physicalType: physicalType, mapped: column != null);
    }

    /// <summary>The key of a mapped entity: a required, read-only field named <c>id</c> on the mapped key
    /// <paramref name="column"/> (a per-entity field, unlike the managed <see cref="PlatformId"/>).</summary>
    public static FieldDef ForMappedId(string column, string? physicalType = null, KeyType keyType = KeyType.Int) =>
        new("id", FieldType.Id, column, new Label("id", "Id"), required: true, unique: true, readOnly: true,
            physicalType: physicalType, mapped: true, keyType: keyType);

    /// <summary>The id of an entity whose application model declares <c>id:</c>: a required, unique field named <c>id</c>
    /// of <paramref name="keyType"/>. It is read-only unless <paramref name="assigned"/> (the application gives the key on
    /// create; the write path refuses a change after create). <paramref name="max"/> is a string id's maximum length and
    /// is kept in <see cref="Max"/>.</summary>
    /// <param name="column">The key column; a column other than <c>id</c> follows the mapped naming rules.</param>
    public static FieldDef ForDeclaredId(KeyType keyType, bool assigned, int? max, string column = "id", string? physicalType = null) =>
        new("id", FieldType.Id, column, new Label("id", "Id"), required: true, unique: true, max: max, readOnly: !assigned,
            physicalType: physicalType, mapped: column != "id", keyType: keyType);

    /// <summary>Platform-provided id: 64-bit integer generated by the database, read-only.</summary>
    public static FieldDef PlatformId { get; } =
        new("id", FieldType.Id, "id", new Label("id", "Id"), required: true, unique: true, readOnly: true);

    /// <summary>Platform-provided soft-delete marker (ADR-0022): UTC datetime, nullable, read-only; a record is live
    /// while it is null.</summary>
    public static FieldDef PlatformDeletedAt { get; } =
        new("deletedAt", FieldType.DateTime, "deleted_at", new Label("deletedAt", "Deleted at"), readOnly: true);

    /// <summary>True for the platform fields <c>id</c> and <c>deletedAt</c>, and for a child entity's owner field.</summary>
    public bool IsPlatform => _platform || Name == PlatformId.Name || Name == PlatformDeletedAt.Name;
}
