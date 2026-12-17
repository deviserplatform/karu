using System.Data.Common;
using Karu.Data.Dialect;
using Microsoft.Data.SqlClient;

namespace Karu.Data.SqlServer;

/// <summary>
/// New connection per unit of work (pooled by SqlClient). The connection string is validated once in the constructor and is
/// never logged, rethrown or shown; without one (a DDL-only probe) <see cref="Open"/> throws. <see cref="Dispose"/> clears
/// the pool of the connection string, so a test can drop the login afterwards.
/// </summary>
public sealed class SqlServerConnectionFactory : IConnectionFactory, IDisposable
{
    private readonly string? _connectionString;

    public SqlServerConnectionFactory(string? connectionString)
    {
        if (string.IsNullOrWhiteSpace(connectionString)) return;
        try
        {
            _ = new SqlConnectionStringBuilder(connectionString);
        }
        catch (Exception error) when (error is ArgumentException or FormatException or KeyNotFoundException)
        {
            // The driver's message may quote a keyword or a value of the connection string.
            throw new ArgumentException("The SQL Server connection string is not valid.", nameof(connectionString));
        }
        _connectionString = connectionString;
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

    /// <summary>Closes the idle pooled connections of this data source and marks the busy ones to close on return.</summary>
    public void Dispose()
    {
        if (_connectionString is null) return;
        using var connection = new SqlConnection(_connectionString);
        SqlConnection.ClearPool(connection);
    }
}
