using Karu.Metamodel;

namespace Karu.Data.Schema;

/// <summary>A dialect-neutral schema change; rendered to SQL by IDdlGenerator.</summary>
public abstract record SchemaOperation
{
    /// <summary>Create-table followed by one unique index per unique field (the platform id needs none).</summary>
    public static IReadOnlyList<SchemaOperation> ForNewEntity(EntityDef entity) =>
    [
        new CreateTable(entity),
        .. entity.Fields.Where(f => f.Unique && f.Name != entity.Id.Name)
            .Select(f => new CreateUniqueIndex(entity.Table, f.Column)),
    ];
}

public sealed record CreateTable(EntityDef Entity) : SchemaOperation;

public sealed record CreateUniqueIndex(string Table, string Column) : SchemaOperation
{
    public string IndexName => $"ux_{Table}_{Column}";
}
