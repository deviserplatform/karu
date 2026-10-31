using System.Data.Common;
using Karu.Data.Dialect;
using Microsoft.Data.Sqlite;

namespace Karu.Data.Sqlite;

/// <summary>New connection per unit of work: foreign keys on, pooling off so the file is released on dispose.</summary>
public sealed class SqliteConnectionFactory : IConnectionFactory
{
    private readonly string _connectionString;

    public SqliteConnectionFactory(string databaseFile)
    {
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = databaseFile,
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
}
