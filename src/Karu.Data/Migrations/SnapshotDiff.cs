using Karu.Data.Schema;

namespace Karu.Data.Migrations;

/// <summary>Outcome of comparing two snapshots (add-alter-migrations D5). When <see cref="Unsupported"/> is not empty
/// the plan is refused as a whole: every other list is empty.</summary>
/// <param name="Operations">New tables in reference order (<see cref="CreateTable"/> and its indexes), then one
/// <see cref="AlterTable"/> per changed entity in model declaration order.</param>
/// <param name="NewEntities">Qualified names of the created entities, in creation order.</param>
/// <param name="Unsupported">Refused changes, one line each.</param>
/// <param name="AlteredEntities">Qualified names of the altered entities, in operation order.</param>
/// <param name="Review">Values a reviewer must supply, <c>Catalogue.Product.category: enum to ref</c>, one line each.</param>
/// <param name="Warnings">Dropped fields and possible renames (D9), one line each.</param>
public sealed record SnapshotDiffResult(
    IReadOnlyList<SchemaOperation> Operations,
    IReadOnlyList<string> NewEntities,
    IReadOnlyList<string> Unsupported,
    IReadOnlyList<string> AlteredEntities,
    IReadOnlyList<string> Review,
    IReadOnlyList<string> Warnings)
{
    public bool HasChanges => Operations.Count > 0 || Unsupported.Count > 0;
}

public static class SnapshotDiff
{
    /// <summary>New tables are created in reference order; entities on both sides (matched by qualified name) get one
    /// <see cref="AlterTable"/> each when anything differs (<see cref="AlterDiff"/>). A removed entity, a changed table
    /// name, a reference cycle between new tables and a too-long foreign-key name are refused.</summary>
    public static SnapshotDiffResult Compare(ModelSnapshot old, ModelSnapshot @new)
    {
        var ops = new List<SchemaOperation>();
        var created = new List<string>();
        var unsupported = new List<string>();
        var alters = new List<AlterTable>();
        var review = new List<string>();
        var warnings = new List<string>();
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
            if (o.Table != t.Table)
            {
                unsupported.Add($"{t.Entity}: table renamed from {o.Table} to {t.Table}");
                continue;
            }
            if (t.Source is null)
            {
                if (o.Columns.SequenceEqual(t.Columns)) continue;
                throw new InvalidOperationException($"Snapshot table {t.Entity} has no source entity");
            }
            var r = AlterDiff.Compare(o, t.Source, old);
            unsupported.AddRange(r.Unsupported);
            if (r.Alter is null) continue;
            alters.Add(r.Alter);
            review.AddRange(r.Review);
            warnings.AddRange(r.Warnings);
        }
        foreach (var o in old.Tables.Where(o => !newEntities.Contains(o.Entity)))
            unsupported.Add($"{o.Entity}: entity removed");

        var (ordered, cycles) = CreationOrder(added);
        unsupported.AddRange(cycles);
        if (unsupported.Count > 0) return new([], [], unsupported, [], [], []);

        foreach (var t in ordered)
        {
            created.Add(t.Entity);
            ops.AddRange(SchemaOperation.ForNewEntity(t.Source!));
        }
        ops.AddRange(alters);
        return new(ops, created, unsupported, [.. alters.Select(a => a.Entity.QualifiedName)], review, warnings);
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
