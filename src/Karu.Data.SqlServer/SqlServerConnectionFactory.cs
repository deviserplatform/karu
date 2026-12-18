using System.Data.Common;
using Karu.Data.Dialect;
using Microsoft.Data.SqlClient;

namespace Karu.Data.SqlServer;

/// <summary>
/// New connection per unit of work (pooled by SqlClient). The connection string is validated once in the constructor and is
/// never logged, rethrown or shown; without one (a DDL-only probe) <see cref="Open"/> throws. <see cref="Dispose"/> clears
/// the pools of both connection strings, so a test can drop the logins afterwards.
/// </summary>
public sealed class SqlServerConnectionFactory : IConnectionFactory, IDisposable
{
    private readonly string? _connectionString;
    private readonly Func<string?>? _readOnlySource;
    private readonly object _readOnlyGate = new();
    private bool _readOnlyResolved;
    private string? _readOnlyConnectionString;

    public SqlServerConnectionFactory(string? connectionString, string? readOnlyConnectionString = null)
    {
        _connectionString = Validate(connectionString, "The SQL Server connection string is not valid.", nameof(connectionString));
        _readOnlyConnectionString = Validate(readOnlyConnectionString, ReadOnlyInvalid, nameof(readOnlyConnectionString));
        _readOnlyResolved = true;
    }

    /// <summary>Test support: the read-only connection string is asked for on first use (design D9, D12), so a test that never
    /// opens a read-only session never creates the login behind it. An invalid string throws then, not here.</summary>
    internal SqlServerConnectionFactory(string? connectionString, Func<string?> readOnlyConnectionString)
    {
        _connectionString = Validate(connectionString, "The SQL Server connection string is not valid.", nameof(connectionString));
        _readOnlySource = readOnlyConnectionString ?? throw new ArgumentNullException(nameof(readOnlyConnectionString));
    }

    private const string ReadOnlyInvalid = "The SQL Server read-only connection string is not valid.";

    private static string? Validate(string? connectionString, string message, string parameter)
    {
        if (string.IsNullOrWhiteSpace(connectionString)) return null;
        try
        {
            _ = new SqlConnectionStringBuilder(connectionString);
        }
        catch (Exception error) when (error is ArgumentException or FormatException or KeyNotFoundException)
        {
            // The driver's message may quote a keyword or a value of the connection string.
            throw new ArgumentException(message, parameter);
        }
        return connectionString;
    }

    /// <summary>The read-only connection string, or null when none was given.</summary>
    private string? ReadOnlyString()
    {
        lock (_readOnlyGate)
        {
            if (_readOnlyResolved) return _readOnlyConnectionString;
            _readOnlyConnectionString = Validate(_readOnlySource!(), ReadOnlyInvalid, "readOnlyConnectionString");
            _readOnlyResolved = true;
            return _readOnlyConnectionString;
        }
    }

    /// <summary>True when a read-only connection string was given (a lazy one is asked for here).</summary>
    internal bool HasReadOnly => ReadOnlyString() is not null;

    /// <summary>Opens a connection on the read-only string, with a pool of its own, and no transaction.</summary>
    internal DbConnection OpenReadOnlyConnection()
    {
        var connectionString = ReadOnlyString() ?? throw new InvalidOperationException("no read-only connection string");
        var connection = new SqlConnection(connectionString);
        try
        {
            connection.Open();
            SnapshotReadTransaction.ResetIfLeaked(connection);
            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    /// <summary>
    /// A read-only session (design D9): a connection from the read-only pool and a READ COMMITTED transaction that
    /// <see cref="ReadOnlySession.Dispose"/> rolls back. SQL Server has no read-only transaction: the login's permissions refuse
    /// the writes (design D10 checks them at startup).
    /// </summary>
    public ReadOnlySession OpenReadOnly()
    {
        var connection = OpenReadOnlyConnection();
        try
        {
            return new ReadOnlySession(connection, connection.BeginTransaction(System.Data.IsolationLevel.ReadCommitted));
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    public DbConnection Open()
    {
        if (_connectionString is null) throw new InvalidOperationException("no connection string");
        var connection = new SqlConnection(_connectionString);
        try
        {
            connection.Open();
            // A pooled connection that ended a snapshot read is set back to READ COMMITTED here (design D11).
            SnapshotReadTransaction.ResetIfLeaked(connection);
            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    /// <summary>The connection string with its login replaced (any integrated or token authentication removed). Test support:
    /// each test runs as a login of its own.</summary>
    internal static string WithLogin(string connectionString, string user, string password)
    {
        var builder = new SqlConnectionStringBuilder(connectionString)
        {
            IntegratedSecurity = false,
            Authentication = SqlAuthenticationMethod.NotSpecified,
            UserID = user,
            Password = password,
        };
        return builder.ConnectionString;
    }

    /// <summary>Closes the idle pooled connections of this data source and of its read-only login, and marks the busy ones to close
    /// on return.</summary>
    public void Dispose()
    {
        Clear(_connectionString);
        string? readOnly;
        lock (_readOnlyGate) readOnly = _readOnlyResolved ? _readOnlyConnectionString : null;
        Clear(readOnly);
    }

    private static void Clear(string? connectionString)
    {
        if (connectionString is null) return;
        using var connection = new SqlConnection(connectionString);
        SqlConnection.ClearPool(connection);
    }
}
