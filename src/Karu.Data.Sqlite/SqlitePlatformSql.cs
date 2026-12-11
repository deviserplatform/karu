using System.Data.Common;
using Karu.Data.Dialect;
using Karu.Data.Platform;
using Microsoft.Data.Sqlite;

namespace Karu.Data.Sqlite;

public sealed class SqlitePlatformSql : IPlatformSql
{
    public CompiledSql Insert(PlatformInsert insert) => PlatformSqlBuilder.Insert(insert);
    public object Timestamp(DateTime utc) => utc.ToString("yyyy-MM-dd HH:mm:ss.fff", System.Globalization.CultureInfo.InvariantCulture);
    public string GeneratedIdExpression => "last_insert_rowid()";
    public string InitializationLock => "BEGIN IMMEDIATE";
}

public sealed class SqlitePlatformMigrationProvider(IConnectionFactory connections) : IPlatformMigrationProvider
{
    public IReadOnlyList<PlatformScript> Scripts { get; } = [new(1, "0001_approvals.sql", Resource("Karu.Data.Sqlite.migrations.sqlite.0001_approvals.sql")), new(2, "0002_audit.sql", Resource("Karu.Data.Sqlite.migrations.sqlite.0002_audit.sql")), new(3, "0003_notifications.sql", Resource("Karu.Data.Sqlite.migrations.sqlite.0003_notifications.sql")), new(4, "0004_jobs_and_escalation.sql", Resource("Karu.Data.Sqlite.migrations.sqlite.0004_jobs_and_escalation.sql")), new(5, "0005_user_roles.sql", Resource("Karu.Data.Sqlite.migrations.sqlite.0005_user_roles.sql")), new(6, "0006_command_requests.sql", Resource("Karu.Data.Sqlite.migrations.sqlite.0006_command_requests.sql")), new(7, "0007_record_keys.sql", Resource("Karu.Data.Sqlite.migrations.sqlite.0007_record_keys.sql"))];
    public string CreateJournal => $"CREATE TABLE IF NOT EXISTS {PlatformNames.PlatformJournal} (version INTEGER PRIMARY KEY, name TEXT NOT NULL, checksum TEXT NOT NULL, applied_at TEXT NOT NULL DEFAULT (strftime('%Y-%m-%d %H:%M:%f','now')));";
    public string ReadJournal => $"SELECT version,name,checksum FROM {PlatformNames.PlatformJournal} ORDER BY version;";
    public string InsertJournal => $"INSERT INTO {PlatformNames.PlatformJournal}(version,name,checksum) VALUES(@version,@name,@checksum);";
    public IMigrationSessionSql? Session { get; } = new SqlitePlatformSessionSql();
    public DbConnection OpenConnection() => connections.Open();
    public DbTransaction BeginInitialization(DbConnection connection) => ((SqliteConnection)connection).BeginTransaction(deferred: false);
    private static string Resource(string name)
    {
        using var stream = typeof(SqlitePlatformMigrationProvider).Assembly.GetManifestResourceStream(name) ?? throw new InvalidOperationException($"Missing embedded platform migration '{name}'.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}

/// <summary>Design D12's session hook for platform migrations on SQLite: foreign keys off around the script's transaction,
/// checked before commit, on again afterwards. <c>legacy_alter_table</c> is on for the same span: a rebuild's
/// <c>ALTER TABLE ... RENAME</c> then does not re-parse the database's views, which SQLite can refuse for a business view
/// (for example one over a parenthesized join, as in samples/legacy-orders). Platform tables are never named in a view or
/// trigger, and the rebuild pattern drops the old table before renaming, so nothing needs rewriting.</summary>
public sealed class SqlitePlatformSessionSql : IMigrationSessionSql
{
    public string? BeforeScript => "PRAGMA foreign_keys = OFF; PRAGMA legacy_alter_table = ON;";
    public string? ForeignKeyCheck => "PRAGMA foreign_key_check;";
    public string? AfterScript => "PRAGMA legacy_alter_table = OFF; PRAGMA foreign_keys = ON;";
}
