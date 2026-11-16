using System.Data.Common;
using Karu.Data.Dialect;
using Microsoft.Data.Sqlite;

namespace Karu.Data.Sqlite;

/// <summary>New connection per unit of work: foreign keys on, pooling off so the file is released on dispose.</summary>
public sealed class SqliteConnectionFactory : IConnectionFactory
{
    private readonly string _connectionString;
    private readonly string _readOnlyConnectionString;

    public SqliteConnectionFactory(string databaseFile)
    {
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = databaseFile,
            ForeignKeys = true,
            Pooling = false,
        }.ToString();
        _readOnlyConnectionString = new SqliteConnectionStringBuilder
        {
            DataSource = databaseFile,
            Mode = SqliteOpenMode.ReadOnly,
            ForeignKeys = true,
            Pooling = false,
        }.ToString();
    }

    public DbConnection Open()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        return connection;
    }

    /// <summary>
    /// A read-only session (design D10): the file opened <c>Mode=ReadOnly</c>, then <c>PRAGMA query_only = ON</c>, then a
    /// deferred transaction. The file must exist.
    /// </summary>
    public ReadOnlySession OpenReadOnly()
    {
        var connection = new SqliteConnection(_readOnlyConnectionString);
        try
        {
            connection.Open();
            using (var pragma = connection.CreateCommand())
            {
                pragma.CommandText = "PRAGMA query_only = ON";
                pragma.ExecuteNonQuery();
            }
            return new ReadOnlySession(connection, connection.BeginTransaction(deferred: true));
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }
}
