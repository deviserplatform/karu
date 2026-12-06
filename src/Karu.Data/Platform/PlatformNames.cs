namespace Karu.Data.Platform;

/// <summary>The names of the platform tables and both migration journals, optionally inside one schema. The only place
/// that spells them (add-platform-schema D2); other code asks this type, and a source check enforces it.</summary>
public sealed class PlatformNames(string? schema = null)
{
    public static PlatformNames Default { get; } = new();

    public const string Journal = "karu_migrations";
    public const string PlatformJournal = "karu_platform_migrations";

    /// <summary>The platform schema, or null for the connection's current schema.</summary>
    public string? Schema => schema;

    /// <summary>The 16 platform table names followed by <see cref="Journal"/> and <see cref="PlatformJournal"/>.</summary>
    public static IReadOnlyList<string> All { get; } =
        [.. Enum.GetValues<PlatformTable>().Select(Name), Journal, PlatformJournal];

    public static string Name(PlatformTable table) => table switch
    {
        PlatformTable.User => "karu_user",
        PlatformTable.EntityType => "karu_entity_type",
        PlatformTable.ApprovalDefinition => "karu_approval_definition",
        PlatformTable.ApprovalRequest => "karu_approval_request",
        PlatformTable.ApprovalStep => "karu_approval_step",
        PlatformTable.ApprovalAssignment => "karu_approval_assignment",
        PlatformTable.ApprovalAudit => "karu_approval_audit",
        PlatformTable.AuditEntry => "karu_audit_entry",
        PlatformTable.AuditChange => "karu_audit_change",
        PlatformTable.NotificationChannel => "karu_notification_channel",
        PlatformTable.NotificationDefinition => "karu_notification_definition",
        PlatformTable.Notification => "karu_notification",
        PlatformTable.NotificationDelivery => "karu_notification_delivery",
        PlatformTable.JobRun => "karu_job_run",
        PlatformTable.UserRole => "karu_user_role",
        PlatformTable.CommandRequest => "karu_command_request",
        _ => throw new ArgumentException("Unknown platform table.", nameof(table))
    };

    /// <summary>The name for a SqlKata table argument: <c>karu_user</c> or <c>karu.karu_user</c> (SqlKata quotes each part).</summary>
    public string Table(PlatformTable table) => schema is null ? Name(table) : schema + "." + Name(table);

    /// <summary>The name for raw SQL: <c>"karu_user"</c> or <c>"karu"."karu_user"</c>.</summary>
    public string Quoted(PlatformTable table) => Quoted(Name(table));

    /// <summary>The same for <see cref="Journal"/> and <see cref="PlatformJournal"/>.</summary>
    public string Quoted(string name) => schema is null ? Quote(name) : Quote(schema) + "." + Quote(name);

    private static string Quote(string name) => "\"" + name.Replace("\"", "\"\"") + "\"";
}
