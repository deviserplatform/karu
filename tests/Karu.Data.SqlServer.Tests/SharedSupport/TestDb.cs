using System.Data.Common;
using Karu.Data.SqlServer;

namespace Karu.Data.SqlServer.Tests;

/// <summary>
/// A fresh login, user and empty schema <c>t_&lt;guid&gt;</c> in the database named by <c>KARU_TEST_SQLSERVER</c> (design D16).
/// Use one per test inside a <see cref="SqlServerFactAttribute"/>: <c>using var db = new TestDb();</c>. The connection string
/// signs in as the test login, whose default schema is the test schema, so unqualified tables land there.
/// <see cref="Dispose"/> disposes every provider made by <see cref="Provider"/>/<see cref="NewProvider"/> (clearing their pools),
/// then drops everything the login owns, its user and the login.
/// </summary>
public sealed class TestDb : IDisposable
{
    public const string Variable = SqlServerTestLogin.Variable;
    public const string SkipReason = SqlServerTestLogin.SkipReason;

    private readonly SqlServerTestLogin _login = new();
    private readonly List<SqlServerProvider> _providers = [];
    private SqlServerProvider? _provider;

    /// <summary>The test server's connection string (the admin login), or null when the variable is unset or empty.</summary>
    public static string? ServerConnectionString => SqlServerTestLogin.ServerConnectionString;

    /// <summary>The login, user and schema name, <c>t_</c> plus 32 hex digits.</summary>
    public string Name => _login.Name;

    /// <summary>The server connection string with the test login; never print it.</summary>
    public string ConnectionString => _login.ConnectionString;

    /// <summary>The reader login's name, or null while no test opened a read-only session (no reader exists then).</summary>
    public string? ReaderName => _login.ReaderName;

    /// <summary>The test login's password.</summary>
    public string Password => _login.Password;

    /// <summary>A provider signed in as the test login, created on first use and disposed with the fixture.</summary>
    public SqlServerProvider Provider => _provider ??= NewProvider();

    /// <summary>A further provider (its own pool) signed in as the test login, disposed with the fixture.</summary>
    public SqlServerProvider NewProvider(string? platformSchema = null)
    {
        // The reader login (db_datareader, the same default schema) is created when a read-only session first asks for it.
        var provider = new SqlServerProvider(ConnectionString, platformSchema, () => _login.Reader().ConnectionString);
        _providers.Add(provider);
        return provider;
    }

    /// <summary>A new open connection of the test login from <see cref="Provider"/>; the caller disposes it.</summary>
    public DbConnection Open() => Provider.Connections.Open();

    /// <summary>Runs <paramref name="action"/> on an open admin connection (<c>sa</c> in development).</summary>
    public static void Admin(Action<DbConnection> action) => SqlServerTestLogin.Admin(action);

    /// <summary>A new open admin connection; the caller disposes it.</summary>
    public static DbConnection OpenAdmin() => SqlServerTestLogin.OpenAdmin();

    public void Dispose()
    {
        foreach (var p in _providers) p.Dispose();
        _providers.Clear();
        _login.Dispose();
    }
}
