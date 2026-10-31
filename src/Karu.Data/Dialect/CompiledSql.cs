namespace Karu.Data.Dialect;

/// <summary>SQL text plus its bound parameters. Parameter names appear in the SQL as @name.</summary>
public sealed record CompiledSql(string Sql, IReadOnlyDictionary<string, object?> Parameters)
{
    public override string ToString() =>
        Sql + Environment.NewLine + "  -- params: " +
        string.Join(", ", Parameters.Select(p => $"@{p.Key}={p.Value ?? "NULL"}"));
}
