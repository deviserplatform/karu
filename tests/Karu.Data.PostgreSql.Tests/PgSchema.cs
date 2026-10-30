using System.Data.Common;
using static Karu.Data.PostgreSql.Tests.TestSupport;

namespace Karu.Data.PostgreSql.Tests;

/// <summary>
/// A fresh, empty schema <c>t_&lt;guid&gt;</c> in the database named by <c>KARU_TEST_POSTGRES</c> (design D8). Use one per
/// test inside a <see cref="PostgresFactAttribute"/>: <c>using var schema = new PgSchema();</c>. <see cref="ConnectionString"/>
/// sets <c>Search Path</c> to the schema, so unqualified tables land there; <see cref="Dispose"/> disposes every provider
/// made by <see cref="Provider"/>/<see cref="NewProvider"/> (closing their pooled connections) and drops the schema CASCADE.
/// </summary>
public sealed class PgSchema : IDisposable
{
    public const string Variable = "KARU_TEST_POSTGRES";
    public const string SkipReason = Variable + " is not set; PostgreSQL server tests skipped";

    private readonly List<PostgreSqlProvider> _providers = [];
    private PostgreSqlProvider? _provider;

    /// <summary>The test server's connection string, or null when the variable is unset or empty.</summary>
    public static string? ServerConnectionString =>
        Environment.GetEnvironmentVariable(Variable) is { Length: > 0 } cs ? cs : null;

    public PgSchema()
    {
        var server = ServerConnectionString ?? throw new InvalidOperationException(SkipReason);
        Name = "t_" + Guid.NewGuid().ToString("N");
        var builder = new DbConnectionStringBuilder { ConnectionString = server };
        builder["Search Path"] = Name;
        ConnectionString = builder.ConnectionString;
        Admin(c => Exec(c, $"CREATE SCHEMA \"{Name}\""));
    }

    /// <summary>The schema name, <c>t_</c> plus 32 hex digits.</summary>
    public string Name { get; }

    /// <summary>The server connection string with <c>Search Path=&lt;Name&gt;</c>; never print it.</summary>
    public string ConnectionString { get; }

    /// <summary>A provider bound to this schema, created on first use and disposed with the fixture.</summary>
    public PostgreSqlProvider Provider => _provider ??= NewProvider();

    /// <summary>A further provider (its own data source and pool) bound to this schema, disposed with the fixture.</summary>
    public PostgreSqlProvider NewProvider()
    {
        var provider = new PostgreSqlProvider(ConnectionString);
        _providers.Add(provider);
        return provider;
    }

    /// <summary>A new open connection in this schema from <see cref="Provider"/>; the caller disposes it.</summary>
    public DbConnection Open() => Provider.Connections.Open();

    public void Dispose()
    {
        foreach (var p in _providers) p.Dispose();
        _providers.Clear();
        Admin(c => Exec(c, $"DROP SCHEMA IF EXISTS \"{Name}\" CASCADE"));
    }

    private static void Admin(Action<DbConnection> action)
    {
        using var provider = new PostgreSqlProvider(ServerConnectionString);
        using var connection = provider.Connections.Open();
        action(connection);
    }

}

/// <summary>Smoke test of the fixture itself (task 3.5).</summary>
public class PgSchemaTests
{
    [PostgresFact]
    public void Opens_a_connection_in_a_fresh_empty_schema_that_is_dropped_afterwards()
    {
        string name;
        using (var schema = new PgSchema())
        {
            name = schema.Name;
            using var c = schema.Open();
            Assert.Equal(name, Scalar(c, "SELECT current_schema()"));
            Assert.Equal(0L, Scalar(c, "SELECT COUNT(*) FROM information_schema.tables WHERE table_schema = current_schema()"));
            Exec(c, "CREATE TABLE t (id bigint)");
            Assert.Equal(1L, Scalar(c, "SELECT COUNT(*) FROM information_schema.tables WHERE table_schema = current_schema()"));
        }

        using var provider = new PostgreSqlProvider(PgSchema.ServerConnectionString);
        using var check = provider.Connections.Open();
        Assert.Equal(0L, Scalar(check, $"SELECT COUNT(*) FROM information_schema.schemata WHERE schema_name = '{name}'"));
    }
}
