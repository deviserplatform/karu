using Karu.Metamodel;

namespace Karu.Data.Query;

/// <summary>
/// The condition that makes a row live (add-storage-mapping design D7): <c>deleted_at IS NULL</c> for a managed entity,
/// <c>IS NULL</c> on the timestamp column, <c>IS NOT TRUE</c> on a flag column (a null flag is live), or none when the
/// mapped table has no soft delete.
/// </summary>
public static class LiveCondition
{
    /// <summary>The live condition of <paramref name="entity"/> on the table with <paramref name="alias"/>; null when
    /// every row is live (mapped, no soft delete).</summary>
    public static RCondition? For(EntityDef entity, string alias)
    {
        if (entity.HasDeletedAt)
        {
            var deletedAt = entity.DeletedAt;
            return new RCompare(new ResolvedField(deletedAt.Name, alias, deletedAt.Column, deletedAt, ""), Op.IsNull, true);
        }
        var soft = entity.SoftDelete;
        switch (soft.Kind)
        {
            case SoftDeleteKind.None:
                return null;
            case SoftDeleteKind.Timestamp:
                return new RCompare(Marker(soft, alias, FieldType.DateTime), Op.IsNull, true);
            case SoftDeleteKind.Flag:
                return new RNotTrue(Marker(soft, alias, FieldType.Bool));
            default:
                throw new NotSupportedException($"Soft delete kind {soft.Kind} of {entity.QualifiedName}.");
        }
    }

    /// <summary>The soft-delete column of a mapped entity as a resolved field (it is a storage property, not a field of
    /// the entity).</summary>
    private static ResolvedField Marker(SoftDeleteDef soft, string alias, FieldType type)
    {
        var column = soft.Column ?? throw new InvalidOperationException("A soft-delete column is missing.");
        var field = new FieldDef("deletedAt", type, column, new Label("deletedAt", "Deleted at"), readOnly: true,
            physicalType: soft.PhysicalType, mapped: true);
        return new ResolvedField(field.Name, alias, column, field, "");
    }
}
