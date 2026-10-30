using System.Data.Common;
using Karu.Data.PostgreSql;

namespace Karu.Cli.Tests;

/// <summary>
/// A fresh, empty schema <c>t_&lt;guid&gt;</c> in the database named by <c>KARU_TEST_POSTGRES</c> (design D8), dropped CASCADE
/// on dispose. <see cref="ConnectionString"/> sets <c>Search Path</c> to the schema; never print it.
/// </summary>
public sealed class PgSchema : IDisposable
{
    public const string Variable = "KARU_TEST_POSTGRES";
    public const string SkipReason = Variable + " is not set; PostgreSQL server tests skipped";

    public static string? ServerConnectionString =>
        Environment.GetEnvironmentVariable(Variable) is { } cs && !string.IsNullOrWhiteSpace(cs) ? cs : null;

    public PgSchema()
    {
        var server = ServerConnectionString ?? throw new InvalidOperationException(SkipReason);
        Name = "t_" + Guid.NewGuid().ToString("N");
        var builder = new DbConnectionStringBuilder { ConnectionString = server };
        builder["Search Path"] = Name;
        ConnectionString = builder.ConnectionString;
        Admin($"CREATE SCHEMA \"{Name}\"");
    }

    public string Name { get; }

    public string ConnectionString { get; }

    /// <summary>Runs a scalar query in this schema.</summary>
    public object? Scalar(string sql)
    {
        using var provider = new PostgreSqlProvider(ConnectionString);
        using var c = provider.Connections.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        return cmd.ExecuteScalar();
    }

    public void Dispose() => Admin($"DROP SCHEMA IF EXISTS \"{Name}\" CASCADE");

    private static void Admin(string sql)
    {
        using var provider = new PostgreSqlProvider(ServerConnectionString);
        using var c = provider.Connections.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }
}
