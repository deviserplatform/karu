using System.Data.Common;
using Karu.Data.Dialect;

namespace Karu.Data.Platform;

public sealed record PlatformScript(int Version, string Name, string Sql);

/// <summary>A safe startup diagnostic; provider details are retained only in the internal cause.</summary>
public sealed class PlatformMigrationException : DbException
{
    public PlatformMigrationException(string scriptName, Exception innerException)
        : base($"Platform migration '{scriptName}' failed.", innerException) => ScriptName = scriptName;

    private PlatformMigrationException(string scriptName, string message) : base(message) => ScriptName = scriptName;

    public string ScriptName { get; }

    /// <summary>Design D12: the script left a reference to a missing row; <paramref name="table"/> is the referencing table.</summary>
    public static PlatformMigrationException BrokenReferences(string scriptName, string table) =>
        new(scriptName, $"Platform migration {scriptName} left broken references in {table}");
}

/// <summary>Provides platform DDL and the database initialization transaction semantics.</summary>
public interface IPlatformMigrationProvider
{
    IReadOnlyList<PlatformScript> Scripts { get; }
    string CreateJournal { get; }
    string ReadJournal { get; }
    string InsertJournal { get; }
    DbConnection OpenConnection();
    DbTransaction BeginInitialization(DbConnection connection);

    /// <summary>SQL run around the initialization transaction (design D12); null, the default, runs none.</summary>
    IMigrationSessionSql? Session => null;

    /// <summary>Turns a script's text into the text that runs (design D14 of add-sqlserver-provider), for example by
    /// setting the platform schema. The default returns it unchanged. The checksum covers the text before this call.</summary>
    string Prepare(string sql) => sql;
}

/// <summary>Runs platform-owned migrations independently of application migration history.</summary>
public sealed class PlatformMigrationRunner(IPlatformMigrationProvider provider)
{
    public void Initialize(Action<DbConnection, DbTransaction>? synchronizeRegistries = null)
    {
        using var connection = provider.OpenConnection();
        var session = provider.Session;
        // Outside the transaction: SQLite ignores PRAGMA foreign_keys inside one.
        if (session?.BeforeScript is { } before) Dapper.SqlMapper.Execute(connection, before);
        try
        {
            Run(connection, session, synchronizeRegistries);
        }
        finally
        {
            if (session?.AfterScript is { } after) Dapper.SqlMapper.Execute(connection, after);
        }
    }

    private void Run(DbConnection connection, IMigrationSessionSql? session, Action<DbConnection, DbTransaction>? synchronizeRegistries)
    {
        using var transaction = provider.BeginInitialization(connection);
        try
        {
            connection.Execute(provider.CreateJournal, transaction);
            var applied = connection.Query(provider.ReadJournal, transaction)
                .ToDictionary(row => (int)row.version, row => (name: (string)row.name, checksum: (string)row.checksum));
            var scripts = provider.Scripts.OrderBy(script => script.Version).ToArray();
            if (scripts.Select(script => script.Version).Distinct().Count() != scripts.Length)
                throw new InvalidOperationException("Duplicate platform migration version.");
            var lastRun = scripts.Length > 0 ? scripts[^1].Name : "";
            foreach (var script in scripts)
            {
                var checksum = Checksum(script.Sql);
                if (applied.TryGetValue(script.Version, out var old))
                {
                    if (!StringComparer.Ordinal.Equals(old.name, script.Name) || !StringComparer.Ordinal.Equals(old.checksum, checksum))
                        throw new InvalidOperationException($"Applied platform migration '{script.Name}' was altered.");
                    continue;
                }
                if (applied.Keys.Any(version => version > script.Version))
                    throw new InvalidOperationException($"Unknown or unapplied future platform migration before '{script.Name}'.");
                try
                {
                    var prepared = provider.Prepare(script.Sql);
                    foreach (var batch in session?.Batches(prepared) ?? [prepared])
                        connection.Execute(batch, transaction);
                    connection.Execute(provider.InsertJournal, transaction, new { version = script.Version, name = script.Name, checksum });
                    lastRun = script.Name;
                }
                catch (Exception error) when (error is DbException or MigrationScriptException)
                {
                    // The public diagnostic identifies the script, never SQL or provider details.
                    // Preserve the internal cause for the host's correlated diagnostic logging.
                    throw new PlatformMigrationException(script.Name, error);
                }
            }
            if (applied.Keys.Any(version => scripts.All(script => script.Version != version)))
                throw new InvalidOperationException("Unknown future platform migration version.");
            synchronizeRegistries?.Invoke(connection, transaction);
            // Only platform tables are checked: business or legacy tables in the same database may already hold
            // dangling references, and those must not stop the runtime from starting.
            if (session?.ForeignKeyCheck is { } check
                && connection.Query(check, transaction).Cast<IDictionary<string, object>>()
                    .Select(row => Convert.ToString(row["table"])!)
                    .FirstOrDefault(table => PlatformNames.All.Contains(table, StringComparer.OrdinalIgnoreCase)) is { } broken)
                throw PlatformMigrationException.BrokenReferences(lastRun, broken);
            transaction.Commit();
        }
        catch
        {
            transaction.Rollback();
            throw;
        }
    }

    private static string Checksum(string sql) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(sql)));
}

internal static class PlatformDbExtensions
{
    public static void Execute(this DbConnection connection, string sql, DbTransaction transaction, object? args = null) =>
        Dapper.SqlMapper.Execute(connection, sql, args, transaction);

    public static IEnumerable<dynamic> Query(this DbConnection connection, string sql, DbTransaction transaction) =>
        Dapper.SqlMapper.Query(connection, sql, transaction: transaction);
}

public sealed record PlatformInsert(PlatformTable Table, IReadOnlyDictionary<string, object?> Values);
public interface IPlatformSql
{
    /// <summary>The platform names this SQL writes to; the default is the connection's current schema.</summary>
    PlatformNames Names => PlatformNames.Default;
    CompiledSql Insert(PlatformInsert insert);
    /// <summary>Fixed-table registry rename; never changes an application table or a definition's binding.</summary>
    CompiledSql RenameRegistry(PlatformTable table, long id, string qualifiedName) => PlatformSqlBuilder.RenameRegistry(table, id, qualifiedName, Names);
    CompiledSql UpsertUser(string subject, string displayName, string? email, DateTime utcNow) =>
        PlatformSqlBuilder.UpsertUser(subject, displayName, email, Timestamp(utcNow), Names);
    /// <summary>The only statements that write <c>karu_user_role</c>; used by <c>PlatformUserStore.SignIn</c>.</summary>
    CompiledSql DeleteUserRoles(long userId) => PlatformSqlBuilder.DeleteUserRoles(userId, Names);
    CompiledSql InsertUserRole(long userId, string role) => PlatformSqlBuilder.InsertUserRole(userId, role, Names);
    /// <summary>Native timestamptz binding avoids process-wide SQLite DateTime handlers; SQLite overrides with text.</summary>
    object Timestamp(DateTime utc) => new DateTimeOffset(utc);
    string GeneratedIdExpression { get; }
    string InitializationLock { get; }
}

public static class PlatformSqlBuilder
{
    public static CompiledSql UpsertUser(string subject, string displayName, string? email, object timestamp, PlatformNames? names = null) => new(
        $"INSERT INTO {(names ?? PlatformNames.Default).Quoted(PlatformTable.User)} (subject, display_name, email, first_seen_at, last_seen_at) VALUES (@subject, @displayName, @email, @now, @now) " +
        "ON CONFLICT (subject) DO UPDATE SET display_name = excluded.display_name, email = excluded.email, last_seen_at = excluded.last_seen_at RETURNING id",
        new Dictionary<string, object?> { ["subject"] = subject, ["displayName"] = displayName, ["email"] = email, ["now"] = timestamp });

    public static CompiledSql DeleteUserRoles(long userId, PlatformNames? names = null) => new(
        $"DELETE FROM {(names ?? PlatformNames.Default).Quoted(PlatformTable.UserRole)} WHERE user_id = @userId",
        new Dictionary<string, object?> { ["userId"] = userId });

    public static CompiledSql InsertUserRole(long userId, string role, PlatformNames? names = null) => new(
        $"INSERT INTO {(names ?? PlatformNames.Default).Quoted(PlatformTable.UserRole)} (user_id, role) VALUES (@userId, @role)",
        new Dictionary<string, object?> { ["userId"] = userId, ["role"] = role });

    public static CompiledSql RenameRegistry(PlatformTable table, long id, string qualifiedName, PlatformNames? names = null)
    {
        if (table is not (PlatformTable.EntityType or PlatformTable.ApprovalDefinition or PlatformTable.NotificationDefinition))
            throw new ArgumentException("Only registry tables may be renamed.", nameof(table));
        return new CompiledSql($"UPDATE {(names ?? PlatformNames.Default).Quoted(table)} SET qualified_name = @name WHERE id = @id",
            new Dictionary<string, object?> { ["name"] = qualifiedName, ["id"] = id });
    }

    public static CompiledSql Insert(PlatformInsert insert, PlatformNames? names = null)
    {
        var platformNames = names ?? PlatformNames.Default;
        var allowed = insert.Table switch
        {
            PlatformTable.User => new HashSet<string>(StringComparer.Ordinal) { "subject", "display_name", "email", "first_seen_at", "last_seen_at" },
            PlatformTable.EntityType => new HashSet<string>(StringComparer.Ordinal) { "qualified_name" },
            PlatformTable.ApprovalDefinition => new HashSet<string>(StringComparer.Ordinal) { "qualified_name", "entity_type_id" },
            PlatformTable.ApprovalRequest => new HashSet<string>(StringComparer.Ordinal) { "definition_id", "record_key", "status", "model_commit", "requested_by", "requested_at", "completed_at", "trigger_field", "trigger_state" },
            PlatformTable.ApprovalStep => new HashSet<string>(StringComparer.Ordinal) { "request_id", "step_no", "step_name", "rule", "status", "activated_at", "completed_at", "approver_kind", "approver_role", "escalate_after", "escalate_role", "escalate_at", "escalated_at" },
            PlatformTable.ApprovalAssignment => new HashSet<string>(StringComparer.Ordinal) { "step_id", "approver_id", "status", "comment", "decided_at", "source" },
            PlatformTable.ApprovalAudit => new HashSet<string>(StringComparer.Ordinal) { "request_id", "assignment_id", "action", "actor_id", "actor_kind", "command_name", "target_entity_type_id", "target_record_key", "comment", "request_model_commit", "execution_model_commit", "occurred_at" },
            PlatformTable.AuditEntry => new HashSet<string>(StringComparer.Ordinal) { "entity_type_id", "record_key", "action", "command_name", "actor_kind", "actor_id", "cause_entry_id", "model_commit", "occurred_at" },
            PlatformTable.AuditChange => new HashSet<string>(StringComparer.Ordinal) { "entry_id", "field_name", "old_value", "new_value", "erased_at" },
            PlatformTable.NotificationChannel => new HashSet<string>(StringComparer.Ordinal) { "name" },
            PlatformTable.NotificationDefinition => new HashSet<string>(StringComparer.Ordinal) { "qualified_name" },
            PlatformTable.Notification => new HashSet<string>(StringComparer.Ordinal) { "definition_id", "recipient_id", "entity_type_id", "record_key", "message_key", "message_text", "created_at", "read_at" },
            PlatformTable.NotificationDelivery => new HashSet<string>(StringComparer.Ordinal) { "notification_id", "channel_id", "status", "attempts", "last_error", "next_attempt_at", "sent_at" },
            PlatformTable.JobRun => new HashSet<string>(StringComparer.Ordinal) { "job_name", "started_at", "finished_at", "status", "error_summary", "model_commit" },
            PlatformTable.CommandRequest => new HashSet<string>(StringComparer.Ordinal) { "entity_type_id", "record_key", "command_name", "request_key", "actor_id", "input_hash", "created_at" },
            _ => throw new ArgumentException("Unknown platform table.", nameof(insert))
        };
        if (insert.Values.Count == 0) throw new ArgumentException("Platform insert requires values.", nameof(insert));
        if (insert.Values.Keys.Any(name => !allowed.Contains(name))) throw new ArgumentException("Invalid platform insert column.", nameof(insert));
        var columns = insert.Values.Keys.ToArray();
        var sql = $"INSERT INTO {platformNames.Quoted(insert.Table)} ({string.Join(", ", columns.Select(Quote))}) VALUES ({string.Join(", ", columns.Select((_, i) => "@p" + i))}) RETURNING id";
        return new CompiledSql(sql, columns.Select((name, i) => (name: "p" + i, value: insert.Values[name])).ToDictionary(x => x.name, x => x.value));
    }
    private static string Quote(string name) => "\"" + name.Replace("\"", "\"\"") + "\"";
}
