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
        .. entity.Fields.Where(f => f.Unique && f.Name != entity.Id.Name)
            .Select(f => new CreateUniqueIndex(entity.Table, f.Column)),
        .. entity.Fields.Where(f => f.Type == FieldType.Ref)
            .Select(f => new CreateIndex(entity.Table, f.Column)),
    ];
}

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
