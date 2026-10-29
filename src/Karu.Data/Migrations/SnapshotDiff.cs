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
    /// <summary>Only new tables are supported; every other difference is reported by qualified name. New tables are
    /// created in reference order (design D6).</summary>
    public static SnapshotDiffResult Compare(ModelSnapshot old, ModelSnapshot @new)
    {
        var ops = new List<SchemaOperation>();
        var created = new List<string>();
        var unsupported = new List<string>();
        var oldByEntity = old.Tables.ToDictionary(t => t.Entity);
        var newEntities = @new.Tables.Select(t => t.Entity).ToHashSet();
        var added = new List<SnapshotTable>();

        foreach (var t in @new.Tables)
        {
            if (!oldByEntity.TryGetValue(t.Entity, out var o))
            {
                if (t.Source is null) throw new InvalidOperationException($"Snapshot table {t.Entity} has no source entity");
                added.Add(t);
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

        var (ordered, cycles) = CreationOrder(added);
        unsupported.AddRange(cycles);
        foreach (var t in ordered)
        {
            created.Add(t.Entity);
            ops.AddRange(SchemaOperation.ForNewEntity(t.Source!));
        }
        return new(ops, created, unsupported);
    }

    /// <summary>
    /// Stable topological order of new tables by reference target: a table comes after the new tables it references,
    /// otherwise declaration order. Self references and references to existing tables add no edge. Tables on a cycle
    /// are left out and reported as "A, B: reference cycle", one line per cycle.
    /// </summary>
    private static (List<SnapshotTable> Ordered, List<string> Cycles) CreationOrder(IReadOnlyList<SnapshotTable> added)
    {
        var byTable = added.ToDictionary(t => t.Table);
        var deps = added.ToDictionary(
            t => t.Table,
            t => t.Columns.Select(c => c.References)
                .Where(r => r is not null && r != t.Table && byTable.ContainsKey(r))
                .Select(r => r!).ToHashSet());

        var ordered = new List<SnapshotTable>();
        var done = new HashSet<string>();
        while (true)
        {
            var next = added.FirstOrDefault(t => !done.Contains(t.Table) && deps[t.Table].All(done.Contains));
            if (next is null) break;
            ordered.Add(next);
            done.Add(next.Table);
        }

        var cycles = new List<string>();
        var reported = new HashSet<string>();
        foreach (var t in added.Where(t => !done.Contains(t.Table) && !reported.Contains(t.Table)))
        {
            // Members of t's cycle: tables reachable from t that also reach t.
            var reach = Reachable(t.Table, deps);
            if (!reach.Contains(t.Table)) continue; // only depends on a cycle; not part of one
            var members = added.Where(u => u.Table == t.Table || (reach.Contains(u.Table) && Reachable(u.Table, deps).Contains(t.Table))).ToList();
            foreach (var m in members) reported.Add(m.Table);
            cycles.Add($"{string.Join(", ", members.Select(m => m.Entity))}: reference cycle");
        }
        return (ordered, cycles);
    }

    private static HashSet<string> Reachable(string from, IReadOnlyDictionary<string, HashSet<string>> deps)
    {
        var seen = new HashSet<string>();
        var stack = new Stack<string>(deps[from]);
        while (stack.Count > 0)
        {
            var n = stack.Pop();
            if (seen.Add(n)) foreach (var d in deps[n]) stack.Push(d);
        }
        return seen;
    }
}
