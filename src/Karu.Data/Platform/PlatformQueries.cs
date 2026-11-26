namespace Karu.Data.Platform;

public enum PlatformTable { User, EntityType, ApprovalDefinition, ApprovalRequest, ApprovalStep, ApprovalAssignment, ApprovalAudit, AuditEntry, AuditChange, NotificationChannel, NotificationDefinition, Notification, NotificationDelivery, JobRun, UserRole, CommandRequest }
public enum PlatformColumn
{
    Id, Subject, DisplayName, Email, FirstSeenAt, LastSeenAt, QualifiedName, EntityTypeId, DefinitionId, RecordId, Status, ModelCommit, RequestedBy, RequestedAt, CompletedAt, TriggerField, TriggerState, RequestId, StepNo, StepName, Rule, ActivatedAt, ApproverKind, ApproverRole, StepId, ApproverId, Comment, DecidedAt, AssignmentId, Action, ActorId, ActorKind, CommandName, TargetEntityTypeId, TargetRecordId, RequestModelCommit, ExecutionModelCommit, OccurredAt, CauseEntryId, EntryId, FieldName, OldValue, NewValue, ErasedAt,
    Name, RecipientId, MessageKey, MessageText, CreatedAt, ReadAt, NotificationId, ChannelId, Attempts, LastError, NextAttemptAt, SentAt,
    JobName, StartedAt, FinishedAt, ErrorSummary, EscalateAfter, EscalateRole, EscalateAt, EscalatedAt, Source,
    UserId, Role,
    RequestKey, InputHash
}

public enum PlatformOperator { LessThan, LessOrEqual, GreaterThan, GreaterOrEqual }

/// <summary>A bound comparison of an allowlisted column (for example <c>next_attempt_at &lt;= @now</c>).</summary>
public sealed record PlatformRange(PlatformColumn Column, PlatformOperator Operator, object? Value);

/// <summary>Neutral fixed-platform equality/order operations; every identifier is allowlisted by table.
/// <paramref name="Count"/> compiles a row count of the filtered rows (columns are only validated, order and paging are ignored).</summary>
public sealed record PlatformQuery(PlatformTable Table, IReadOnlyList<PlatformColumn> Columns,
    PlatformColumn? EqualityColumn = null, object? EqualityValue = null,
    IReadOnlyList<(PlatformColumn Column, bool Descending)>? OrderBy = null, int? Limit = null,
    IReadOnlyList<(PlatformColumn Column, object? Value)>? Conditions = null,
    int? Offset = null, IReadOnlyList<PlatformRange>? Ranges = null, bool Count = false);

/// <summary>Approval lifecycle, notification/job state and the initial audit cause link are mutable. Durable snapshots remain immutable.</summary>
public sealed record PlatformUpdate(PlatformTable Table, IReadOnlyDictionary<PlatformColumn, object?> Values,
    IReadOnlyList<(PlatformColumn Column, object? Value)> Conditions, IReadOnlyList<PlatformRange>? Ranges = null);

public static class PlatformSchema
{
    private static readonly IReadOnlyDictionary<PlatformTable, PlatformColumn[]> Columns = new Dictionary<PlatformTable, PlatformColumn[]>
    {
        [PlatformTable.User] = [PlatformColumn.Id, PlatformColumn.Subject, PlatformColumn.DisplayName, PlatformColumn.Email, PlatformColumn.FirstSeenAt, PlatformColumn.LastSeenAt],
        [PlatformTable.EntityType] = [PlatformColumn.Id, PlatformColumn.QualifiedName],
        [PlatformTable.ApprovalDefinition] = [PlatformColumn.Id, PlatformColumn.QualifiedName, PlatformColumn.EntityTypeId],
        [PlatformTable.ApprovalRequest] = [PlatformColumn.Id, PlatformColumn.DefinitionId, PlatformColumn.RecordId, PlatformColumn.Status, PlatformColumn.ModelCommit, PlatformColumn.RequestedBy, PlatformColumn.RequestedAt, PlatformColumn.CompletedAt, PlatformColumn.TriggerField, PlatformColumn.TriggerState],
        [PlatformTable.ApprovalStep] = [PlatformColumn.Id, PlatformColumn.RequestId, PlatformColumn.StepNo, PlatformColumn.StepName, PlatformColumn.Rule, PlatformColumn.Status, PlatformColumn.ActivatedAt, PlatformColumn.CompletedAt, PlatformColumn.ApproverKind, PlatformColumn.ApproverRole, PlatformColumn.EscalateAfter, PlatformColumn.EscalateRole, PlatformColumn.EscalateAt, PlatformColumn.EscalatedAt],
        [PlatformTable.ApprovalAssignment] = [PlatformColumn.Id, PlatformColumn.StepId, PlatformColumn.ApproverId, PlatformColumn.Status, PlatformColumn.Comment, PlatformColumn.DecidedAt, PlatformColumn.Source],
        [PlatformTable.ApprovalAudit] = [PlatformColumn.Id, PlatformColumn.RequestId, PlatformColumn.AssignmentId, PlatformColumn.Action, PlatformColumn.ActorId, PlatformColumn.ActorKind, PlatformColumn.CommandName, PlatformColumn.TargetEntityTypeId, PlatformColumn.TargetRecordId, PlatformColumn.Comment, PlatformColumn.RequestModelCommit, PlatformColumn.ExecutionModelCommit, PlatformColumn.OccurredAt],
        [PlatformTable.AuditEntry] = [PlatformColumn.Id, PlatformColumn.EntityTypeId, PlatformColumn.RecordId, PlatformColumn.Action, PlatformColumn.CommandName, PlatformColumn.ActorKind, PlatformColumn.ActorId, PlatformColumn.CauseEntryId, PlatformColumn.ModelCommit, PlatformColumn.OccurredAt],
        [PlatformTable.AuditChange] = [PlatformColumn.Id, PlatformColumn.EntryId, PlatformColumn.FieldName, PlatformColumn.OldValue, PlatformColumn.NewValue, PlatformColumn.ErasedAt],
        [PlatformTable.NotificationChannel] = [PlatformColumn.Id, PlatformColumn.Name],
        [PlatformTable.NotificationDefinition] = [PlatformColumn.Id, PlatformColumn.QualifiedName],
        [PlatformTable.Notification] = [PlatformColumn.Id, PlatformColumn.DefinitionId, PlatformColumn.RecipientId, PlatformColumn.EntityTypeId, PlatformColumn.RecordId, PlatformColumn.MessageKey, PlatformColumn.MessageText, PlatformColumn.CreatedAt, PlatformColumn.ReadAt],
        [PlatformTable.NotificationDelivery] = [PlatformColumn.Id, PlatformColumn.NotificationId, PlatformColumn.ChannelId, PlatformColumn.Status, PlatformColumn.Attempts, PlatformColumn.LastError, PlatformColumn.NextAttemptAt, PlatformColumn.SentAt],
        [PlatformTable.JobRun] = [PlatformColumn.Id, PlatformColumn.JobName, PlatformColumn.StartedAt, PlatformColumn.FinishedAt, PlatformColumn.Status, PlatformColumn.ErrorSummary, PlatformColumn.ModelCommit],
        [PlatformTable.UserRole] = [PlatformColumn.UserId, PlatformColumn.Role],
        [PlatformTable.CommandRequest] = [PlatformColumn.Id, PlatformColumn.EntityTypeId, PlatformColumn.RecordId, PlatformColumn.CommandName, PlatformColumn.RequestKey, PlatformColumn.ActorId, PlatformColumn.InputHash, PlatformColumn.CreatedAt],
    };
    public static IReadOnlyList<PlatformColumn> ColumnsFor(PlatformTable table) =>
        Columns.TryGetValue(table, out var columns) ? Array.AsReadOnly(columns) : throw new ArgumentException("Unknown platform table.", nameof(table));

    public static string TableName(PlatformTable table) => table switch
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
    public static string ColumnName(PlatformColumn column) => column switch
    {
        PlatformColumn.Id => "id",
        PlatformColumn.Subject => "subject",
        PlatformColumn.DisplayName => "display_name",
        PlatformColumn.Email => "email",
        PlatformColumn.FirstSeenAt => "first_seen_at",
        PlatformColumn.LastSeenAt => "last_seen_at",
        PlatformColumn.QualifiedName => "qualified_name",
        PlatformColumn.EntityTypeId => "entity_type_id",
        PlatformColumn.DefinitionId => "definition_id",
        PlatformColumn.RecordId => "record_id",
        PlatformColumn.Status => "status",
        PlatformColumn.ModelCommit => "model_commit",
        PlatformColumn.RequestedBy => "requested_by",
        PlatformColumn.RequestedAt => "requested_at",
        PlatformColumn.CompletedAt => "completed_at",
        PlatformColumn.TriggerField => "trigger_field",
        PlatformColumn.TriggerState => "trigger_state",
        PlatformColumn.RequestId => "request_id",
        PlatformColumn.StepNo => "step_no",
        PlatformColumn.StepName => "step_name",
        PlatformColumn.Rule => "rule",
        PlatformColumn.ActivatedAt => "activated_at",
        PlatformColumn.ApproverKind => "approver_kind",
        PlatformColumn.ApproverRole => "approver_role",
        PlatformColumn.StepId => "step_id",
        PlatformColumn.ApproverId => "approver_id",
        PlatformColumn.Comment => "comment",
        PlatformColumn.DecidedAt => "decided_at",
        PlatformColumn.AssignmentId => "assignment_id",
        PlatformColumn.Action => "action",
        PlatformColumn.ActorId => "actor_id",
        PlatformColumn.ActorKind => "actor_kind",
        PlatformColumn.CommandName => "command_name",
        PlatformColumn.TargetEntityTypeId => "target_entity_type_id",
        PlatformColumn.TargetRecordId => "target_record_id",
        PlatformColumn.RequestModelCommit => "request_model_commit",
        PlatformColumn.ExecutionModelCommit => "execution_model_commit",
        PlatformColumn.OccurredAt => "occurred_at",
        PlatformColumn.CauseEntryId => "cause_entry_id",
        PlatformColumn.EntryId => "entry_id",
        PlatformColumn.FieldName => "field_name",
        PlatformColumn.OldValue => "old_value",
        PlatformColumn.NewValue => "new_value",
        PlatformColumn.ErasedAt => "erased_at",
        PlatformColumn.Name => "name",
        PlatformColumn.RecipientId => "recipient_id",
        PlatformColumn.MessageKey => "message_key",
        PlatformColumn.MessageText => "message_text",
        PlatformColumn.CreatedAt => "created_at",
        PlatformColumn.ReadAt => "read_at",
        PlatformColumn.NotificationId => "notification_id",
        PlatformColumn.ChannelId => "channel_id",
        PlatformColumn.Attempts => "attempts",
        PlatformColumn.LastError => "last_error",
        PlatformColumn.NextAttemptAt => "next_attempt_at",
        PlatformColumn.SentAt => "sent_at",
        PlatformColumn.JobName => "job_name",
        PlatformColumn.StartedAt => "started_at",
        PlatformColumn.FinishedAt => "finished_at",
        PlatformColumn.ErrorSummary => "error_summary",
        PlatformColumn.EscalateAfter => "escalate_after",
        PlatformColumn.EscalateRole => "escalate_role",
        PlatformColumn.EscalateAt => "escalate_at",
        PlatformColumn.EscalatedAt => "escalated_at",
        PlatformColumn.Source => "source",
        PlatformColumn.UserId => "user_id",
        PlatformColumn.Role => "role",
        PlatformColumn.RequestKey => "request_key",
        PlatformColumn.InputHash => "input_hash",
        _ => throw new ArgumentException("Unknown platform column.", nameof(column))
    };
    public static void Validate(PlatformTable table, IEnumerable<PlatformColumn> columns)
    {
        var allowed = ColumnsFor(table);
        if (columns.Any(column => !allowed.Contains(column)))
            throw new ArgumentException("Platform column is not valid for the selected table.", nameof(columns));
    }
    public static void ValidateUpdate(PlatformUpdate update)
    {
        PlatformColumn[] mutable = update.Table switch
        {
            PlatformTable.ApprovalRequest => [PlatformColumn.Status, PlatformColumn.CompletedAt],
            PlatformTable.ApprovalStep => [PlatformColumn.Status, PlatformColumn.ActivatedAt, PlatformColumn.CompletedAt, PlatformColumn.EscalateAfter, PlatformColumn.EscalateRole, PlatformColumn.EscalateAt, PlatformColumn.EscalatedAt],
            PlatformTable.ApprovalAssignment => [PlatformColumn.Status, PlatformColumn.Comment, PlatformColumn.DecidedAt],
            // A notification is only ever marked read; a delivery only moves through its claim/send/retry/fail states.
            PlatformTable.Notification => [PlatformColumn.ReadAt],
            PlatformTable.NotificationDelivery => [PlatformColumn.Status, PlatformColumn.Attempts, PlatformColumn.LastError, PlatformColumn.NextAttemptAt, PlatformColumn.SentAt],
            PlatformTable.JobRun => [PlatformColumn.Status, PlatformColumn.FinishedAt, PlatformColumn.ErrorSummary],
            PlatformTable.AuditEntry => [PlatformColumn.CauseEntryId],
            _ => throw new ArgumentException("Only approval lifecycle and notification state rows may be updated.", nameof(update))
        };
        if (update.Values.Count == 0 || update.Values.Keys.Any(column => !mutable.Contains(column)))
            throw new ArgumentException("Invalid platform update column.", nameof(update));
        var guard = update.Table == PlatformTable.Notification ? PlatformColumn.ReadAt
            : update.Table == PlatformTable.AuditEntry ? PlatformColumn.CauseEntryId : PlatformColumn.Status;
        if (update.Table == PlatformTable.AuditEntry && (!update.Conditions.Any(c => c.Column == PlatformColumn.Id)
            || !update.Conditions.Any(c => c.Column == PlatformColumn.CauseEntryId && c.Value is null)))
            throw new ArgumentException("Audit cause linking requires an id and an unset cause.", nameof(update));
        if (update.Conditions.Count == 0 || !update.Conditions.Any(condition => condition.Column == guard))
            throw new ArgumentException(update.Table == PlatformTable.Notification
                ? "Notification updates require an unread (read_at IS NULL) guard."
                : "Platform updates require an expected-status guard.", nameof(update));
        if (update.Table == PlatformTable.Notification && !update.Conditions.Any(condition => condition.Column == PlatformColumn.RecipientId))
            throw new ArgumentException("Notification updates require a recipient guard.", nameof(update));
        Validate(update.Table, update.Conditions.Select(condition => condition.Column));
        if (update.Ranges is { } ranges) Validate(update.Table, ranges.Select(range => range.Column));
    }
}
