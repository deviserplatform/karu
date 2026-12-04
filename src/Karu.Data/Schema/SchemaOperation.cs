using Karu.Metamodel;

namespace Karu.Data.Schema;

/// <summary>A dialect-neutral schema change; rendered to SQL by IDdlGenerator.</summary>
public abstract record SchemaOperation
{
    /// <summary>Create-table (reference columns carry their target inline), then one partial unique index per unique
    /// field (the platform id needs none), then one index per reference column, each in field order (design D6).</summary>
    public static IReadOnlyList<SchemaOperation> ForNewEntity(EntityDef entity) =>
    [
        new CreateTable(entity),
        .. Indexes(entity),
    ];

    /// <summary>The index part of <see cref="ForNewEntity"/>: one <see cref="CreateUniqueIndex"/> per unique field
    /// (not the platform id), then one <see cref="CreateIndex"/> per reference column, each in field order. Also used
    /// to recreate every index after a SQLite table rebuild (add-alter-migrations D3, D7).</summary>
    public static IReadOnlyList<SchemaOperation> Indexes(EntityDef entity) =>
        entity.IsMapped ? [] : // a mapped table has no deleted_at; its indexes belong to the existing database (D9)
    [
        .. entity.Columns.Where(f => f.Unique && f.Name != entity.Id.Name)
            .Select(f => new CreateUniqueIndex(entity.Table, f.Column)),
        .. entity.Columns.Where(f => f.Type == FieldType.Ref)
            .Select(f => new CreateIndex(entity.Table, f.Column)),
    ];
}

/// <summary>A new table with one column per <see cref="EntityDef.Columns"/> entry, in field order (a computed field
/// that is not stored has none, add-extension-sdk D9).</summary>
public sealed record CreateTable(EntityDef Entity) : SchemaOperation;

/// <summary>Unique among live rows only: always partial on <c>deleted_at IS NULL</c> (soft-delete spec).</summary>
public sealed record CreateUniqueIndex(string Table, string Column) : SchemaOperation
{
    public string IndexName => $"ux_{Table}_{Column}";
    public string LiveColumn => FieldDef.PlatformDeletedAt.Column;
}

/// <summary>A plain index, used for reference columns.</summary>
public sealed record CreateIndex(string Table, string Column) : SchemaOperation
{
    public string IndexName => $"ix_{Table}_{Column}";
}

/// <summary>Every change to one existing table, as one operation so SQLite can rebuild the table once
/// (add-alter-migrations D3). Index changes apply in this order: <paramref name="DroppedIndexes"/> first, then
/// <paramref name="RenamedIndexes"/> with the column renames, then <paramref name="CreatedIndexes"/> last.</summary>
/// <param name="Entity">The new entity (after the change).</param>
/// <param name="Summary">The dialect-neutral comment written above the statements (D6), without the leading <c>-- </c>.</param>
/// <param name="Columns">Column changes; the platform columns never appear here.</param>
/// <param name="DroppedIndexes">Index names (<c>ux_…</c>, <c>ix_…</c>), dropped first.</param>
/// <param name="RenamedIndexes">Index renames that follow a column rename.</param>
/// <param name="CreatedIndexes"><see cref="CreateUniqueIndex"/> and <see cref="CreateIndex"/> operations, created last.</param>
/// <remarks>Equality compares the lists element by element, so tests can compare whole operations.</remarks>
public sealed record AlterTable(
    EntityDef Entity,
    string Summary,
    IReadOnlyList<ColumnChange> Columns,
    IReadOnlyList<string> DroppedIndexes,
    IReadOnlyList<(string From, string To)> RenamedIndexes,
    IReadOnlyList<SchemaOperation> CreatedIndexes) : SchemaOperation
{
    public bool Equals(AlterTable? other) =>
        other is not null
        && (ReferenceEquals(Entity, other.Entity) || Entity == other.Entity)
        && Summary == other.Summary
        && Columns.SequenceEqual(other.Columns)
        && DroppedIndexes.SequenceEqual(other.DroppedIndexes)
        && RenamedIndexes.SequenceEqual(other.RenamedIndexes)
        && CreatedIndexes.SequenceEqual(other.CreatedIndexes);

    public override int GetHashCode() => HashCode.Combine(Entity.QualifiedName, Summary, Columns.Count);
}

/// <summary>One column change inside an <see cref="AlterTable"/>.</summary>
public abstract record ColumnChange;

/// <summary>A new column; <paramref name="Fill"/> is the value of existing rows (see <see cref="Conversions.Fill"/>).</summary>
public sealed record AddColumn(FieldDef Field, ColumnFill Fill) : ColumnChange;

/// <summary>A dropped column; <paramref name="Old"/> is rebuilt from the snapshot column. Its data is lost.</summary>
public sealed record DropColumn(FieldDef Old) : ColumnChange;

/// <summary>A kept column whose name, type, precision/scale, target or required flag changes. It is a rename when
/// <see cref="IsRename"/> (<c>Old.Column != Field.Column</c>). <paramref name="Conversion"/> comes from
/// <see cref="Conversions.Classify"/>.</summary>
public sealed record AlterColumn(FieldDef Old, FieldDef Field, Conversion Conversion) : ColumnChange
{
    public bool IsRename => Old.Column != Field.Column;
}

/// <summary>The value an <see cref="AddColumn"/> writes into existing rows.</summary>
public abstract record ColumnFill;

/// <summary>Existing rows get NULL (optional field).</summary>
public sealed record FillNull : ColumnFill;

/// <summary>Existing rows get the enum default <paramref name="EnumValue"/> (required enum with a default).</summary>
public sealed record FillValue(string EnumValue) : ColumnFill;

/// <summary>The value is unknown: rendered as a <c>karu_review('&lt;Entity.field&gt;: &lt;Reason&gt;')</c> call.
/// <paramref name="Reason"/> has no entity/field prefix.</summary>
public sealed record FillReview(string Reason) : ColumnFill;

/// <summary>How a kept column's stored values convert (D4).</summary>
public enum ConversionKind
{
    /// <summary>Stored values stay as they are; no type statement.</summary>
    Same,
    /// <summary>An automatic conversion that keeps every value or fails loudly.</summary>
    Cast,
    /// <summary>A reviewer must write the conversion; rendered as a <c>karu_review(...)</c> call.</summary>
    Review,
}

/// <param name="Kind">Same, Cast or Review.</param>
/// <param name="Reason">Set for Review only, e.g. <c>enum to ref</c> (no entity/field prefix).</param>
/// <param name="FillNullsWith">Set when an optional field becomes a required enum with a default: NULLs get this value.</param>
public sealed record Conversion(ConversionKind Kind, string? Reason = null, string? FillNullsWith = null);
