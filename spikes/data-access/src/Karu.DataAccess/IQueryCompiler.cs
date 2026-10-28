namespace Karu.DataAccess;

/// <summary>SQL text plus its bound parameters. Parameter names appear in the SQL as @name.</summary>
public sealed record CompiledSql(string Sql, IReadOnlyDictionary<string, object?> Parameters)
{
    public override string ToString() =>
        Sql + Environment.NewLine + "  -- params: " +
        string.Join(", ", Parameters.Select(p => $"@{p.Key}={Format(p.Value)}"));

    private static string Format(object? v) => v switch
    {
        null => "NULL",
        string s => $"'{s}' (TEXT)",
        double d => $"{d.ToString(System.Globalization.CultureInfo.InvariantCulture)} (REAL)",
        long l => $"{l} (INTEGER)",
        _ => $"{v} ({v.GetType().Name})",
    };
}

public sealed record CompiledQuery(CompiledSql Data, CompiledSql Count, IReadOnlyList<ResolvedField> Columns);

public enum SqlDialect { Sqlite }

/// <summary>
/// Platform-owned seam (ADR-0003). Input and output are platform types only; no SqlKata type appears here.
/// </summary>
public interface IQueryCompiler
{
    SqlDialect Dialect { get; }
    CompiledQuery Compile(ResolvedQuery query);
}

public static class QueryCompilers
{
    /// <summary>The production choice: SqlKata's SqliteCompiler.</summary>
    public static IQueryCompiler SqlKataSqlite() => new SqlKataQueryCompiler(SqlDialect.Sqlite);

    /// <summary>Proof that an own translator fits the same seam.</summary>
    public static IQueryCompiler HandWrittenSqlite() => new HandWrittenSqliteCompiler();
}
