using Karu.Data.Schema;

namespace Karu.Data.Migrations;

/// <summary>Outcome of comparing two snapshots. Operations are only meaningful when Unsupported is empty.</summary>
public sealed record SnapshotDiffResult(
    IReadOnlyList<SchemaOperation> Operations,
    IReadOnlyList<string> NewEntities,
    IReadOnlyList<string> Unsupported)
{
    public bool HasChanges => Operations.Count > 0 || Unsupported.Count > 0;
}

public static class SnapshotDiff
{
    /// <summary>Only new tables are supported; every other difference is reported by qualified name.</summary>
    public static SnapshotDiffResult Compare(ModelSnapshot old, ModelSnapshot @new)
    {
        var ops = new List<SchemaOperation>();
        var created = new List<string>();
        var unsupported = new List<string>();
        var oldByEntity = old.Tables.ToDictionary(t => t.Entity);
        var newEntities = @new.Tables.Select(t => t.Entity).ToHashSet();

        foreach (var t in @new.Tables)
        {
            if (!oldByEntity.TryGetValue(t.Entity, out var o))
            {
                if (t.Source is null) throw new InvalidOperationException($"Snapshot table {t.Entity} has no source entity");
                created.Add(t.Entity);
                ops.AddRange(SchemaOperation.ForNewEntity(t.Source));
                continue;
            }
            var oldCols = o.Columns.ToDictionary(c => c.Name);
            var newCols = t.Columns.ToDictionary(c => c.Name);
            foreach (var c in t.Columns)
            {
                if (!oldCols.TryGetValue(c.Name, out var oc)) unsupported.Add($"{t.Entity}.{c.Name}: field added");
                else if (oc != c) unsupported.Add($"{t.Entity}.{c.Name}: field changed");
            }
            foreach (var c in o.Columns.Where(c => !newCols.ContainsKey(c.Name)))
                unsupported.Add($"{t.Entity}.{c.Name}: field removed");
            if (o.Table != t.Table) unsupported.Add($"{t.Entity}: table renamed from {o.Table} to {t.Table}");
        }
        foreach (var o in old.Tables.Where(o => !newEntities.Contains(o.Entity)))
            unsupported.Add($"{o.Entity}: entity removed");

        return new(ops, created, unsupported);
    }
}
