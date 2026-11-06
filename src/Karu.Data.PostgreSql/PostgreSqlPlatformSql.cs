using System.Data.Common;
using Dapper;
using Karu.Data.Dialect;
using Karu.Data.Platform;

namespace Karu.Data.PostgreSql;

public sealed class PostgreSqlPlatformSql : IPlatformSql
{
    public CompiledSql Insert(PlatformInsert insert) => PlatformSqlBuilder.Insert(insert);
    public string GeneratedIdExpression => "RETURNING id";
    public string InitializationLock => "SELECT pg_advisory_xact_lock(721947103)";
}

public sealed class PostgreSqlPlatformMigrationProvider(IConnectionFactory connections) : IPlatformMigrationProvider
{
    public IReadOnlyList<PlatformScript> Scripts { get; } = [new(1, "0001_approvals.sql", ReadScript())];
    public string CreateJournal => "CREATE TABLE IF NOT EXISTS karu_platform_migrations (version INTEGER PRIMARY KEY, name TEXT NOT NULL, checksum TEXT NOT NULL, applied_at TIMESTAMPTZ NOT NULL DEFAULT now());";
    public string ReadJournal => "SELECT version,name,checksum FROM karu_platform_migrations ORDER BY version;";
    public string InsertJournal => "INSERT INTO karu_platform_migrations(version,name,checksum) VALUES(@version,@name,@checksum);";
    public DbConnection OpenConnection() => connections.Open();
    public DbTransaction BeginInitialization(DbConnection connection)
    {
        var transaction = connection.BeginTransaction();
        connection.Execute(new PostgreSqlPlatformSql().InitializationLock, transaction: transaction);
        return transaction;
    }
    private static string ReadScript()
    {
        using var stream = typeof(PostgreSqlPlatformMigrationProvider).Assembly.GetManifestResourceStream("Karu.Data.PostgreSql.migrations.postgresql.0001_approvals.sql") ?? throw new InvalidOperationException("Missing embedded PostgreSQL platform migration '0001_approvals.sql'.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
