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

    public PostgreSqlConnectionFactory(string? connectionString)
    {
        if (string.IsNullOrWhiteSpace(connectionString)) return;
        try
        {
            _dataSource = NpgsqlDataSource.Create(connectionString);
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

    public void Dispose() => _dataSource?.Dispose();
}
