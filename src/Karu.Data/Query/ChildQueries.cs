using System.Globalization;
using Karu.Metamodel;

namespace Karu.Data.Query;

/// <summary>
/// Dialect-free queries over the live children of one owner (add-children-and-value-objects D6). Children are only
/// reached through their root, so these statements always filter on the owner column.
/// </summary>
public static class ChildQueries
{
    private const string RootAlias = QueryResolver.RootAlias;

    /// <summary>The ids of the live children of <paramref name="ownerId"/>, ordered by id; run the compiled <c>Data</c>
    /// statement (column <c>c0</c>).</summary>
    public static ResolvedQuery LiveIds(EntityDef child, long ownerId)
    {
        var id = Column(child, child.Id);
        return Build(child, [id], All(child, Owned(child, ownerId)), [new ResolvedSort(id, false)]);
    }

    /// <summary>How many live children of <paramref name="ownerId"/> have <paramref name="childId"/> (0 or 1): the owner
    /// check of a child id. Run the compiled <c>Count</c> statement.</summary>
    public static ResolvedQuery OwnedBy(EntityDef child, long ownerId, long childId)
    {
        var id = Column(child, child.Id);
        return Build(child, [id], All(child, Owned(child, ownerId), new RCompare(id, Op.Eq, childId)), []);
    }

    /// <summary>How many live children <paramref name="ownerId"/> has; run the compiled <c>Count</c> statement.</summary>
    public static ResolvedQuery CountOf(EntityDef child, long ownerId)
    {
        var id = Column(child, child.Id);
        return Build(child, [id], All(child, Owned(child, ownerId)), []);
    }

    /// <summary>The live condition of the child (when it has one), then <paramref name="rest"/>.</summary>
    private static RAll All(EntityDef child, params RCondition[] rest) =>
        new(LiveCondition.For(child, RootAlias) is { } live ? [live, .. rest] : rest);

    private static RCompare Owned(EntityDef child, long ownerId)
    {
        var owner = child.OwnerField ?? throw new ArgumentException($"{child.QualifiedName} is not a child entity.", nameof(child));
        return new RCompare(Column(child, owner, ""), Op.Eq, ownerId);
    }

    private static ResolvedField Column(EntityDef child, FieldDef field, string output = "") =>
        new(field.Name, RootAlias, field.Column, field, output);

    private static ResolvedQuery Build(EntityDef child, List<ResolvedField> select, RCondition where, IReadOnlyList<ResolvedSort> sort)
    {
        var named = select.Select((f, i) => f with { OutputName = "c" + i.ToString(CultureInfo.InvariantCulture) }).ToList();
        return new ResolvedQuery(child.Table, RootAlias, named, [], where, sort, null, null, child.Schema);
    }
}
