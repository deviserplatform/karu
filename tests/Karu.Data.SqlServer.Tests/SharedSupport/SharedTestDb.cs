using System.Data.Common;
using Karu.Data.Dialect;
using Karu.Data.SqlServer;
using Karu.Data.SqlServer.Tests;

namespace Karu.Tests;

/// <summary>
/// A fresh, empty database of this provider for one test of the shared suite: a login, user and schema <c>t_&lt;guid&gt;</c>,
/// dropped by <see cref="Dispose"/>. Two instances are two separate databases. Throws when <c>KARU_TEST_SQLSERVER</c> is unset, so
/// shared test classes hold it only in <c>[DbFact]</c>/<c>[DbTheory]</c> tests.
/// <para>
/// It lives in the database <c>&lt;test database&gt;_shared</c> with row versioning on, because the shared tests read on a second
/// connection while a writer is open and expect the committed state at once, as PostgreSQL and SQLite give it. The tests of this
/// project (<see cref="Karu.Data.SqlServer.Tests.TestDb"/>) stay in the test database with the default READ COMMITTED, where
/// the read snapshot of design D11 is what keeps readers from waiting. Connections from <see cref="Open"/> pass their setup SQL
/// through <see cref="SharedSqlAdapter"/>.
/// </para>
/// </summary>
public sealed class TestDb : IDisposable
{
    /// <summary>The suffix of the shared database's name.</summary>
    public const string DatabaseSuffix = "_shared";

    private readonly SqlServerTestLogin _login = new(DatabaseSuffix);
    private readonly List<SqlServerProvider> _providers = [];
    private SqlServerProvider? _provider;

    /// <summary>The provider bound to this database.</summary>
    public IDialectProvider Provider => _provider ??= NewSqlServerProvider();

    /// <summary>A new open connection to this database; the caller disposes it.</summary>
    public DbConnection Open() => new AdaptingConnection(Provider.Connections.Open());

    /// <summary>A further provider (own connection pool) on the same database.</summary>
    public IDialectProvider NewProvider() => NewSqlServerProvider();

    /// <summary>True while the schema exists; also valid after <see cref="Dispose"/>.</summary>
    public bool Exists()
    {
        var count = 0L;
        _login.AdminHere(c => count = Convert.ToInt64(TestSupport.Scalar(c, $"SELECT COUNT_BIG(*) FROM sys.schemas WHERE name = '{_login.Name}'")));
        return count > 0;
    }

    private SqlServerProvider NewSqlServerProvider()
    {
        var provider = new SqlServerProvider(_login.ConnectionString, null, () => _login.Reader().ConnectionString);
        _providers.Add(provider);
        return provider;
    }

    public void Dispose()
    {
        foreach (var p in _providers) p.Dispose();
        _providers.Clear();
        _login.Dispose();
    }
}
