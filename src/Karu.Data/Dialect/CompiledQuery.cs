using Karu.Data.Query;

namespace Karu.Data.Dialect;

/// <summary>A list query compiled to a data statement and a count statement (no ORDER BY, LIMIT or OFFSET).</summary>
public sealed record CompiledQuery(CompiledSql Data, CompiledSql Count, IReadOnlyList<ResolvedField> Columns);
