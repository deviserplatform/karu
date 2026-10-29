using Karu.Data.Query;

namespace Karu.Data.Dialect;

/// <summary>
/// A query compiled to a data statement and a count statement (no ORDER BY, LIMIT or OFFSET).
/// <see cref="Select"/> maps the data statement's output columns back to paths (design D3): a row's value for
/// <c>Select[i]</c> is in the column named <c>Select[i].OutputName</c> (<c>c0</c>, <c>c1</c>, ...).
/// </summary>
public sealed record CompiledQuery(CompiledSql Data, CompiledSql Count, IReadOnlyList<ResolvedField> Select)
{
    /// <summary>The stored values of one data row (keyed by column name) paired with their selected fields, in select order.</summary>
    public IEnumerable<(ResolvedField Field, object? Stored)> Values(IDictionary<string, object?> row) =>
        Select.Select(f => (f, row.TryGetValue(f.OutputName, out var v) ? v : null));
}
