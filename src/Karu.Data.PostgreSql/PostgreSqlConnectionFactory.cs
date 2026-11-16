using System.Data.Common;
using Karu.Data.Dialect;
using Npgsql;

namespace Karu.Data.PostgreSql;

/// <summary>
/// New connection per unit of work from one <see cref="NpgsqlDataSource"/> (pooled by Npgsql). The connection string
/// is never logged, rethrown or shown; without one (a DDL-only probe) <see cref="Open"/> throws.
/// </summary>
public sealed class PostgreSqlConnectionFactory : IConnectionFactory, IDisposable
{
    private readonly NpgsqlDataSource? _dataSource;
    private readonly Lazy<NpgsqlDataSource>? _readOnlySource;

    public PostgreSqlConnectionFactory(string? connectionString)
    {
        if (string.IsNullOrWhiteSpace(connectionString)) return;
        try
        {
            _dataSource = NpgsqlDataSource.Create(connectionString);
            _readOnlySource = new Lazy<NpgsqlDataSource>(() => NpgsqlDataSource.Create(ReadOnlyConnectionString(connectionString)));
        }
        catch (ArgumentException)
        {
            // The driver's message or inner exception may quote a value of the connection string.
            throw new ArgumentException("The PostgreSQL connection string is not valid.", nameof(connectionString));
        }
    }

    public DbConnection Open()
    {
        if (_dataSource is null) throw new InvalidOperationException("no connection string");
        return _dataSource.OpenConnection();
    }

    /// <summary>The same connection with the startup option <c>default_transaction_read_only=on</c>: a statement that ends
    /// the session's transaction (<c>COMMIT</c>, <c>ROLLBACK</c>) and writes after it still finds the database read-only.
    /// It has its own pool, created on first use.</summary>
    private static string ReadOnlyConnectionString(string connectionString)
    {
        var builder = new NpgsqlConnectionStringBuilder(connectionString);
        builder.Options = string.IsNullOrWhiteSpace(builder.Options)
            ? "-c default_transaction_read_only=on"
            : builder.Options + " -c default_transaction_read_only=on";
        return builder.ConnectionString;
    }

    /// <summary>
    /// A read-only session (design D10): a connection from the read-only pool, a transaction, and <c>SET TRANSACTION READ ONLY</c> as its
    /// first statement, then <c>SELECT 1</c> so the read-only mode can no longer be switched off.
    /// </summary>
    public ReadOnlySession OpenReadOnly()
    {
        var connection = (_readOnlySource ?? throw new InvalidOperationException("no connection string")).Value.OpenConnection();
        try
        {
            var transaction = connection.BeginTransaction();
            try
            {
                using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = "SET TRANSACTION READ ONLY";
                command.ExecuteNonQuery();
                // PostgreSQL lets a statement switch a transaction back to read-write until its first snapshot is taken
                // (SET TRANSACTION READ WRITE, SET transaction_read_only = off); any query takes it, so take it here.
                command.CommandText = "SELECT 1";
                command.ExecuteNonQuery();
                return new ReadOnlySession(connection, transaction);
            }
            catch
            {
                transaction.Dispose();
                throw;
            }
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        _dataSource?.Dispose();
        if (_readOnlySource is { IsValueCreated: true }) _readOnlySource.Value.Dispose();
    }
}
