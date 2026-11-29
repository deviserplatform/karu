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
    public IReadOnlyList<PlatformScript> Scripts { get; } = [new(1, "0001_approvals.sql", Resource("0001_approvals.sql")), new(2, "0002_audit.sql", Resource("0002_audit.sql")), new(3, "0003_notifications.sql", Resource("0003_notifications.sql")), new(4, "0004_jobs_and_escalation.sql", Resource("0004_jobs_and_escalation.sql")), new(5, "0005_user_roles.sql", Resource("0005_user_roles.sql")), new(6, "0006_command_requests.sql", Resource("0006_command_requests.sql"))];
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
    private static string Resource(string file)
    {
        using var stream = typeof(PostgreSqlPlatformMigrationProvider).Assembly.GetManifestResourceStream("Karu.Data.PostgreSql.migrations.postgresql." + file) ?? throw new InvalidOperationException($"Missing embedded PostgreSQL platform migration '{file}'.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
