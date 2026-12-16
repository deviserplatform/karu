using System.Data.Common;
using Karu.Data.Dialect;
using Karu.Data.PostgreSql;
using Karu.Data.PostgreSql.Tests;

namespace Karu.Tests;

/// <summary>
/// A fresh, empty database of this provider for one test (PostgreSQL: a <c>t_&lt;guid&gt;</c> schema; dropped by
/// <see cref="Dispose"/>). Two instances are two separate databases. Throws when <c>KARU_TEST_POSTGRES</c> is unset, so
/// shared test classes hold it only in <c>[DbFact]</c>/<c>[DbTheory]</c> tests.
/// </summary>
public sealed class TestDb : IDisposable
{
    private readonly PgSchema _schema = new();

    /// <summary>The provider bound to this database.</summary>
    public IDialectProvider Provider => _schema.Provider;

    /// <summary>A new open connection to this database; the caller disposes it.</summary>
    public DbConnection Open() => Provider.Connections.Open();

    /// <summary>A further provider (own connection pool) on the same database.</summary>
    public IDialectProvider NewProvider() => _schema.NewProvider();

    /// <summary>True while the schema exists; also valid after <see cref="Dispose"/>.</summary>
    public bool Exists()
    {
        using var provider = new PostgreSqlProvider(PgSchema.ServerConnectionString);
        using var connection = provider.Connections.Open();
        return Convert.ToInt64(TestSupport.Scalar(connection,
            $"SELECT COUNT(*) FROM information_schema.schemata WHERE schema_name = '{_schema.Name}'")) > 0;
    }

    public void Dispose() => _schema.Dispose();
}
