using System.Data.Common;
using Karu.Data.PostgreSql;

namespace Karu.Runtime.Tests;

/// <summary>A fact that needs a PostgreSQL server; reported as skipped when <c>KARU_TEST_POSTGRES</c> is unset (design D8).</summary>
public sealed class PostgresFactAttribute : FactAttribute
{
    public PostgresFactAttribute()
    {
        if (PgSchema.ServerConnectionString is null) Skip = PgSchema.SkipReason;
    }
}

/// <summary>
/// A fresh, empty schema <c>t_&lt;guid&gt;</c> in the database named by <c>KARU_TEST_POSTGRES</c> (design D8), copied from
/// the Karu.Data.PostgreSql.Tests pattern. <see cref="ConnectionString"/> sets <c>Search Path</c> to the schema;
/// <see cref="Dispose"/> drops the schema CASCADE. Never print the connection strings.
/// </summary>
public sealed class PgSchema : IDisposable
{
    public const string Variable = "KARU_TEST_POSTGRES";
    public const string SkipReason = Variable + " is not set; PostgreSQL server tests skipped";

    /// <summary>The test server's connection string, or null when the variable is unset or blank.</summary>
    public static string? ServerConnectionString =>
        Environment.GetEnvironmentVariable(Variable) is { } cs && !string.IsNullOrWhiteSpace(cs) ? cs : null;

    public PgSchema()
    {
        var server = ServerConnectionString ?? throw new InvalidOperationException(SkipReason);
        Name = "t_" + Guid.NewGuid().ToString("N");
        ConnectionString = With(server, "Search Path", Name);
        Exec($"CREATE SCHEMA \"{Name}\"");
    }

    public string Name { get; }

    /// <summary>The server connection string with <c>Search Path=&lt;Name&gt;</c>.</summary>
    public string ConnectionString { get; }

    /// <summary><paramref name="connectionString"/> with <paramref name="key"/> set to <paramref name="value"/>.</summary>
    public static string With(string connectionString, string key, string value)
    {
        var builder = new DbConnectionStringBuilder { ConnectionString = connectionString };
        builder[key] = value;
        return builder.ConnectionString;
    }

    /// <summary>Runs one statement in this schema.</summary>
    public void Sql(string sql) => Run(ConnectionString, sql);

    public void Dispose() => Exec($"DROP SCHEMA IF EXISTS \"{Name}\" CASCADE");

    private static void Exec(string sql) => Run(ServerConnectionString!, sql);

    private static void Run(string connectionString, string sql)
    {
        using var provider = new PostgreSqlProvider(connectionString);
        using var connection = provider.Connections.Open();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }
}
