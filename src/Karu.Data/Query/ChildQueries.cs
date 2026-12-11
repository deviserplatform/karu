using System.Globalization;
using Karu.Data.Dialect;
using Karu.Data.Records;
using Karu.Extensions.Sdk;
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

    /// <summary>As <see cref="LiveIds(EntityDef, long)"/> for owner keys of any type (<paramref name="values"/> converts a
    /// uuid or string key).</summary>
    public static ResolvedQuery LiveIdsOfKey(EntityDef child, RecordKey ownerId, IValueConverter? values)
    {
        var keys = KeyColumns(child);
        return Build(child, keys, All(child, Owned(child, Stored(child.OwnerField, ownerId, values))), [.. keys.Select(k => new ResolvedSort(k, false))]);
    }

    /// <summary>As <see cref="OwnedBy(EntityDef, long, long)"/> for keys of any type.</summary>
    public static ResolvedQuery OwnedByKey(EntityDef child, RecordKey ownerId, RecordKey childId, IValueConverter? values)
    {
        // A composite child's owner is one of its key parts (design D5): one multi-column match binds it from the owner.
        if (child.Key.Parts.Count > 1)
            return Build(child, KeyColumns(child), All(child, KeyMatch.Match(f => Column(child, f), child,
                child.OwnerField ?? throw new ArgumentException($"{child.QualifiedName} is not a child entity.", nameof(child)),
                Stored(child.OwnerField, ownerId, values), childId, values)), []);
        var id = Column(child, child.Id);
        return Build(child, [id], All(child, Owned(child, Stored(child.OwnerField, ownerId, values)),
            KeyMatch.Match(f => Column(child, f), child, childId, values)), []);
    }

    /// <summary>As <see cref="CountOf(EntityDef, long)"/> for an owner key of any type.</summary>
    public static ResolvedQuery CountOfKey(EntityDef child, RecordKey ownerId, IValueConverter? values)
    {
        return Build(child, KeyColumns(child), All(child, Owned(child, Stored(child.OwnerField, ownerId, values))), []);
    }

    /// <summary>The key columns of the child, in key order (the id column for a single-part key).</summary>
    private static List<ResolvedField> KeyColumns(EntityDef child) => child.Key.Parts.Select(p => Column(child, p)).ToList();

    /// <summary>The storage form of a key held by <paramref name="field"/> (an id or a reference): the raw
    /// <see cref="long"/> of an integer key, else the converter's value.</summary>
    private static object Stored(FieldDef? field, RecordKey key, IValueConverter? values)
    {
        ArgumentNullException.ThrowIfNull(field);
        var type = KeyValues.KeyTypeOf(field) ?? throw new ArgumentException($"{field.Name} holds no key.", nameof(field));
        var raw = KeyValues.Raw(type, key);
        if (type == KeyType.Int) return raw;
        if (values is null) throw new ArgumentNullException(nameof(values), $"A {type.ToString().ToLowerInvariant()} key needs the value converter.");
        return values.ToDb(field, raw)!;
    }

    /// <summary>The live condition of the child (when it has one), then <paramref name="rest"/>.</summary>
    private static RAll All(EntityDef child, params RCondition[] rest) =>
        new(LiveCondition.For(child, RootAlias) is { } live ? [live, .. rest] : rest);

    private static RCompare Owned(EntityDef child, long ownerId) => Owned(child, (object)ownerId);

    private static RCompare Owned(EntityDef child, object ownerId)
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
