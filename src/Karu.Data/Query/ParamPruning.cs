using Karu.Metamodel;

namespace Karu.Data.Query;

/// <summary>Leaves out the comparisons of parameters the request did not supply (add-sql-queries design D1.1, D9).</summary>
public static class ParamPruning
{
    /// <summary>
    /// <paramref name="condition"/> without every comparison whose value is a <see cref="ParamRef"/> that is not in
    /// <paramref name="supplied"/>; an <c>all</c>, <c>any</c> or <c>not</c> left empty is removed in turn. Null means no
    /// condition is left. A condition without an omitted parameter is returned unchanged (same instance). Callers put
    /// every required parameter into <paramref name="supplied"/>: a required parameter is never pruned.
    /// </summary>
    public static ConditionDef? Prune(ConditionDef? condition, IReadOnlySet<string> supplied)
    {
        switch (condition)
        {
            case null:
                return null;
            case CondCompare { Value: ParamRef p }:
                return supplied.Contains(p.Name) ? condition : null;
            case CondAll a:
                var all = Items(a.Items, supplied);
                return all is null ? null : ReferenceEquals(all, a.Items) ? a : new CondAll(all);
            case CondAny a:
                var any = Items(a.Items, supplied);
                return any is null ? null : ReferenceEquals(any, a.Items) ? a : new CondAny(any);
            case CondNot n:
                var inner = Prune(n.Inner, supplied);
                return inner is null ? null : ReferenceEquals(inner, n.Inner) ? n : new CondNot(inner);
            default:
                return condition;
        }
    }

    /// <summary>The remaining items (the same list when none changed); null when none remain.</summary>
    private static IReadOnlyList<ConditionDef>? Items(IReadOnlyList<ConditionDef> items, IReadOnlySet<string> supplied)
    {
        var kept = new List<ConditionDef>();
        var changed = false;
        foreach (var item in items)
        {
            var pruned = Prune(item, supplied);
            if (!ReferenceEquals(pruned, item)) changed = true;
            if (pruned is not null) kept.Add(pruned);
        }
        if (kept.Count == 0) return null;
        return changed ? kept : items;
    }
}
