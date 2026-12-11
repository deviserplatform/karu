using System.Data.Common;
using Dapper;
using Karu.Data.Dialect;
using Karu.Data.Platform;

namespace Karu.Data.PostgreSql;

public sealed class PostgreSqlPlatformSql(PlatformNames? names = null) : IPlatformSql
{
    public PlatformNames Names { get; } = names ?? PlatformNames.Default;
    public CompiledSql Insert(PlatformInsert insert) => PlatformSqlBuilder.Insert(insert, Names);
    public string GeneratedIdExpression => "RETURNING id";
    public string InitializationLock => "SELECT pg_advisory_xact_lock(721947103)";
}

public sealed class PostgreSqlPlatformMigrationProvider(IConnectionFactory connections, PlatformNames? names = null) : IPlatformMigrationProvider
{
    private PlatformNames Names { get; } = names ?? PlatformNames.Default;

    /// <summary>Quotes a PostgreSQL identifier.</summary>
    internal static string QuoteIdentifier(string name) => "\"" + name.Replace("\"", "\"\"") + "\"";

    public IReadOnlyList<PlatformScript> Scripts { get; } = [new(1, "0001_approvals.sql", Resource("0001_approvals.sql")), new(2, "0002_audit.sql", Resource("0002_audit.sql")), new(3, "0003_notifications.sql", Resource("0003_notifications.sql")), new(4, "0004_jobs_and_escalation.sql", Resource("0004_jobs_and_escalation.sql")), new(5, "0005_user_roles.sql", Resource("0005_user_roles.sql")), new(6, "0006_command_requests.sql", Resource("0006_command_requests.sql")), new(7, "0007_record_keys.sql", Resource("0007_record_keys.sql"))];
    public string CreateJournal => $"CREATE TABLE IF NOT EXISTS {Names.Quoted(PlatformNames.PlatformJournal)} (version INTEGER PRIMARY KEY, name TEXT NOT NULL, checksum TEXT NOT NULL, applied_at TIMESTAMPTZ NOT NULL DEFAULT now());";
    public string ReadJournal => $"SELECT version,name,checksum FROM {Names.Quoted(PlatformNames.PlatformJournal)} ORDER BY version;";
    public string InsertJournal => $"INSERT INTO {Names.Quoted(PlatformNames.PlatformJournal)}(version,name,checksum) VALUES(@version,@name,@checksum);";
    public DbConnection OpenConnection() => connections.Open();
    public DbTransaction BeginInitialization(DbConnection connection)
    {
        var transaction = connection.BeginTransaction();
        connection.Execute(new PostgreSqlPlatformSql().InitializationLock, transaction: transaction);
        if (Names.Schema is { } schema)
        {
            var quoted = QuoteIdentifier(schema);
            connection.Execute($"CREATE SCHEMA IF NOT EXISTS {quoted};", transaction: transaction);
            connection.Execute($"SET LOCAL search_path TO {quoted};", transaction: transaction);
        }
        return transaction;
    }
    private static string Resource(string file)
    {
        using var stream = typeof(PostgreSqlPlatformMigrationProvider).Assembly.GetManifestResourceStream("Karu.Data.PostgreSql.migrations.postgresql." + file) ?? throw new InvalidOperationException($"Missing embedded PostgreSQL platform migration '{file}'.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
