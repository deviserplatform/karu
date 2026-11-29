using System.Data.Common;
using Karu.Data.Dialect;

namespace Karu.Data.Platform;

public sealed record PlatformScript(int Version, string Name, string Sql);

/// <summary>A safe startup diagnostic; provider details are retained only in the internal cause.</summary>
public sealed class PlatformMigrationException(string scriptName, Exception innerException)
    : DbException($"Platform migration '{scriptName}' failed.", innerException)
{
    public string ScriptName { get; } = scriptName;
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
}

/// <summary>Runs platform-owned migrations independently of application migration history.</summary>
public sealed class PlatformMigrationRunner(IPlatformMigrationProvider provider)
{
    public void Initialize(Action<DbConnection, DbTransaction>? synchronizeRegistries = null)
    {
        using var connection = provider.OpenConnection();
        using var transaction = provider.BeginInitialization(connection);
        try
        {
            connection.Execute(provider.CreateJournal, transaction);
            var applied = connection.Query(provider.ReadJournal, transaction)
                .ToDictionary(row => (int)row.version, row => (name: (string)row.name, checksum: (string)row.checksum));
            var scripts = provider.Scripts.OrderBy(script => script.Version).ToArray();
            if (scripts.Select(script => script.Version).Distinct().Count() != scripts.Length)
                throw new InvalidOperationException("Duplicate platform migration version.");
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
                    connection.Execute(script.Sql, transaction);
                    connection.Execute(provider.InsertJournal, transaction, new { version = script.Version, name = script.Name, checksum });
                }
                catch (DbException error)
                {
                    // The public diagnostic identifies the script, never SQL or provider details.
                    // Preserve the internal cause for the host's correlated diagnostic logging.
                    throw new PlatformMigrationException(script.Name, error);
                }
            }
            if (applied.Keys.Any(version => scripts.All(script => script.Version != version)))
                throw new InvalidOperationException("Unknown future platform migration version.");
            synchronizeRegistries?.Invoke(connection, transaction);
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

public sealed record PlatformInsert(string Table, IReadOnlyDictionary<string, object?> Values);
public interface IPlatformSql
{
    CompiledSql Insert(PlatformInsert insert);
    /// <summary>Fixed-table registry rename; never changes an application table or a definition's binding.</summary>
    CompiledSql RenameRegistry(PlatformTable table, long id, string qualifiedName) => PlatformSqlBuilder.RenameRegistry(table, id, qualifiedName);
    CompiledSql UpsertUser(string subject, string displayName, string? email, DateTime utcNow) =>
        PlatformSqlBuilder.UpsertUser(subject, displayName, email, Timestamp(utcNow));
    /// <summary>The only statements that write <c>karu_user_role</c>; used by <c>PlatformUserStore.SignIn</c>.</summary>
    CompiledSql DeleteUserRoles(long userId) => PlatformSqlBuilder.DeleteUserRoles(userId);
    CompiledSql InsertUserRole(long userId, string role) => PlatformSqlBuilder.InsertUserRole(userId, role);
    /// <summary>Native timestamptz binding avoids process-wide SQLite DateTime handlers; SQLite overrides with text.</summary>
    object Timestamp(DateTime utc) => new DateTimeOffset(utc);
    string GeneratedIdExpression { get; }
    string InitializationLock { get; }
}

public static class PlatformSqlBuilder
{
    public static CompiledSql UpsertUser(string subject, string displayName, string? email, object timestamp) => new(
        "INSERT INTO karu_user (subject, display_name, email, first_seen_at, last_seen_at) VALUES (@subject, @displayName, @email, @now, @now) " +
        "ON CONFLICT (subject) DO UPDATE SET display_name = excluded.display_name, email = excluded.email, last_seen_at = excluded.last_seen_at RETURNING id",
        new Dictionary<string, object?> { ["subject"] = subject, ["displayName"] = displayName, ["email"] = email, ["now"] = timestamp });

    public static CompiledSql DeleteUserRoles(long userId) => new(
        "DELETE FROM karu_user_role WHERE user_id = @userId",
        new Dictionary<string, object?> { ["userId"] = userId });

    public static CompiledSql InsertUserRole(long userId, string role) => new(
        "INSERT INTO karu_user_role (user_id, role) VALUES (@userId, @role)",
        new Dictionary<string, object?> { ["userId"] = userId, ["role"] = role });

    public static CompiledSql RenameRegistry(PlatformTable table, long id, string qualifiedName)
    {
        var name = table switch
        {
            PlatformTable.EntityType => "karu_entity_type",
            PlatformTable.ApprovalDefinition => "karu_approval_definition",
            PlatformTable.NotificationDefinition => "karu_notification_definition",
            PlatformTable.User or PlatformTable.ApprovalRequest or PlatformTable.ApprovalStep or PlatformTable.ApprovalAssignment
                or PlatformTable.ApprovalAudit or PlatformTable.AuditEntry or PlatformTable.AuditChange
                or PlatformTable.NotificationChannel or PlatformTable.Notification or PlatformTable.NotificationDelivery
                or PlatformTable.JobRun or PlatformTable.UserRole or PlatformTable.CommandRequest
                => throw new ArgumentException("Only registry tables may be renamed.", nameof(table)),
            _ => throw new ArgumentException("Only registry tables may be renamed.", nameof(table))
        };
        return new CompiledSql($"UPDATE {Quote(name)} SET qualified_name = @name WHERE id = @id",
            new Dictionary<string, object?> { ["name"] = qualifiedName, ["id"] = id });
    }

    public static CompiledSql Insert(PlatformInsert insert)
    {
        var allowed = insert.Table switch
        {
            "karu_user" => new HashSet<string>(StringComparer.Ordinal) { "subject", "display_name", "email", "first_seen_at", "last_seen_at" },
            "karu_entity_type" => new HashSet<string>(StringComparer.Ordinal) { "qualified_name" },
            "karu_approval_definition" => new HashSet<string>(StringComparer.Ordinal) { "qualified_name", "entity_type_id" },
            "karu_approval_request" => new HashSet<string>(StringComparer.Ordinal) { "definition_id", "record_id", "status", "model_commit", "requested_by", "requested_at", "completed_at", "trigger_field", "trigger_state" },
            "karu_approval_step" => new HashSet<string>(StringComparer.Ordinal) { "request_id", "step_no", "step_name", "rule", "status", "activated_at", "completed_at", "approver_kind", "approver_role", "escalate_after", "escalate_role", "escalate_at", "escalated_at" },
            "karu_approval_assignment" => new HashSet<string>(StringComparer.Ordinal) { "step_id", "approver_id", "status", "comment", "decided_at", "source" },
            "karu_approval_audit" => new HashSet<string>(StringComparer.Ordinal) { "request_id", "assignment_id", "action", "actor_id", "actor_kind", "command_name", "target_entity_type_id", "target_record_id", "comment", "request_model_commit", "execution_model_commit", "occurred_at" },
            "karu_audit_entry" => new HashSet<string>(StringComparer.Ordinal) { "entity_type_id", "record_id", "action", "command_name", "actor_kind", "actor_id", "cause_entry_id", "model_commit", "occurred_at" },
            "karu_audit_change" => new HashSet<string>(StringComparer.Ordinal) { "entry_id", "field_name", "old_value", "new_value", "erased_at" },
            "karu_notification_channel" => new HashSet<string>(StringComparer.Ordinal) { "name" },
            "karu_notification_definition" => new HashSet<string>(StringComparer.Ordinal) { "qualified_name" },
            "karu_notification" => new HashSet<string>(StringComparer.Ordinal) { "definition_id", "recipient_id", "entity_type_id", "record_id", "message_key", "message_text", "created_at", "read_at" },
            "karu_notification_delivery" => new HashSet<string>(StringComparer.Ordinal) { "notification_id", "channel_id", "status", "attempts", "last_error", "next_attempt_at", "sent_at" },
            "karu_job_run" => new HashSet<string>(StringComparer.Ordinal) { "job_name", "started_at", "finished_at", "status", "error_summary", "model_commit" },
            "karu_command_request" => new HashSet<string>(StringComparer.Ordinal) { "entity_type_id", "record_id", "command_name", "request_key", "actor_id", "input_hash", "created_at" },
            _ => throw new ArgumentException("Unknown platform table.", nameof(insert))
        };
        if (insert.Values.Count == 0) throw new ArgumentException("Platform insert requires values.", nameof(insert));
        if (insert.Values.Keys.Any(name => !allowed.Contains(name))) throw new ArgumentException("Invalid platform insert column.", nameof(insert));
        var names = insert.Values.Keys.ToArray();
        var sql = $"INSERT INTO {Quote(insert.Table)} ({string.Join(", ", names.Select(Quote))}) VALUES ({string.Join(", ", names.Select((_, i) => "@p" + i))}) RETURNING id";
        return new CompiledSql(sql, names.Select((name, i) => (name: "p" + i, value: insert.Values[name])).ToDictionary(x => x.name, x => x.value));
    }
    private static string Quote(string name) => "\"" + name.Replace("\"", "\"\"") + "\"";
}
