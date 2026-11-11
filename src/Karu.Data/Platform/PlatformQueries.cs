namespace Karu.Data.Platform;

public enum PlatformTable { User, EntityType, ApprovalDefinition, ApprovalRequest, ApprovalStep, ApprovalAssignment, ApprovalAudit, AuditEntry, AuditChange }
public enum PlatformColumn
{
    Id, Subject, DisplayName, Email, FirstSeenAt, LastSeenAt, QualifiedName, EntityTypeId, DefinitionId, RecordId, Status, ModelCommit, RequestedBy, RequestedAt, CompletedAt, TriggerField, TriggerState, RequestId, StepNo, StepName, Rule, ActivatedAt, ApproverKind, ApproverRole, StepId, ApproverId, Comment, DecidedAt, AssignmentId, Action, ActorId, ActorKind, CommandName, TargetEntityTypeId, TargetRecordId, RequestModelCommit, ExecutionModelCommit, OccurredAt, CauseEntryId, EntryId, FieldName, OldValue, NewValue, ErasedAt
}

/// <summary>Neutral fixed-platform equality/order operations; every identifier is allowlisted by table.</summary>
public sealed record PlatformQuery(PlatformTable Table, IReadOnlyList<PlatformColumn> Columns,
    PlatformColumn? EqualityColumn = null, object? EqualityValue = null,
    IReadOnlyList<(PlatformColumn Column, bool Descending)>? OrderBy = null, int? Limit = null,
    IReadOnlyList<(PlatformColumn Column, object? Value)>? Conditions = null);

/// <summary>Only approval lifecycle fields are mutable; audit and durable snapshots have no update operation.</summary>
public sealed record PlatformUpdate(PlatformTable Table, IReadOnlyDictionary<PlatformColumn, object?> Values,
    IReadOnlyList<(PlatformColumn Column, object? Value)> Conditions);

public static class PlatformSchema
{
    private static readonly IReadOnlyDictionary<PlatformTable, PlatformColumn[]> Columns = new Dictionary<PlatformTable, PlatformColumn[]>
    {
        [PlatformTable.User] = [PlatformColumn.Id, PlatformColumn.Subject, PlatformColumn.DisplayName, PlatformColumn.Email, PlatformColumn.FirstSeenAt, PlatformColumn.LastSeenAt],
        [PlatformTable.EntityType] = [PlatformColumn.Id, PlatformColumn.QualifiedName],
        [PlatformTable.ApprovalDefinition] = [PlatformColumn.Id, PlatformColumn.QualifiedName, PlatformColumn.EntityTypeId],
        [PlatformTable.ApprovalRequest] = [PlatformColumn.Id, PlatformColumn.DefinitionId, PlatformColumn.RecordId, PlatformColumn.Status, PlatformColumn.ModelCommit, PlatformColumn.RequestedBy, PlatformColumn.RequestedAt, PlatformColumn.CompletedAt, PlatformColumn.TriggerField, PlatformColumn.TriggerState],
        [PlatformTable.ApprovalStep] = [PlatformColumn.Id, PlatformColumn.RequestId, PlatformColumn.StepNo, PlatformColumn.StepName, PlatformColumn.Rule, PlatformColumn.Status, PlatformColumn.ActivatedAt, PlatformColumn.CompletedAt, PlatformColumn.ApproverKind, PlatformColumn.ApproverRole],
        [PlatformTable.ApprovalAssignment] = [PlatformColumn.Id, PlatformColumn.StepId, PlatformColumn.ApproverId, PlatformColumn.Status, PlatformColumn.Comment, PlatformColumn.DecidedAt],
        [PlatformTable.ApprovalAudit] = [PlatformColumn.Id, PlatformColumn.RequestId, PlatformColumn.AssignmentId, PlatformColumn.Action, PlatformColumn.ActorId, PlatformColumn.ActorKind, PlatformColumn.CommandName, PlatformColumn.TargetEntityTypeId, PlatformColumn.TargetRecordId, PlatformColumn.Comment, PlatformColumn.RequestModelCommit, PlatformColumn.ExecutionModelCommit, PlatformColumn.OccurredAt],
        [PlatformTable.AuditEntry] = [PlatformColumn.Id, PlatformColumn.EntityTypeId, PlatformColumn.RecordId, PlatformColumn.Action, PlatformColumn.CommandName, PlatformColumn.ActorKind, PlatformColumn.ActorId, PlatformColumn.CauseEntryId, PlatformColumn.ModelCommit, PlatformColumn.OccurredAt],
        [PlatformTable.AuditChange] = [PlatformColumn.Id, PlatformColumn.EntryId, PlatformColumn.FieldName, PlatformColumn.OldValue, PlatformColumn.NewValue, PlatformColumn.ErasedAt],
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
            PlatformTable.ApprovalStep => [PlatformColumn.Status, PlatformColumn.ActivatedAt, PlatformColumn.CompletedAt],
            PlatformTable.ApprovalAssignment => [PlatformColumn.Status, PlatformColumn.Comment, PlatformColumn.DecidedAt],
            _ => throw new ArgumentException("Only approval lifecycle rows may be updated.", nameof(update))
        };
        if (update.Values.Count == 0 || update.Values.Keys.Any(column => !mutable.Contains(column)))
            throw new ArgumentException("Invalid approval update column.", nameof(update));
        if (update.Conditions.Count == 0 || !update.Conditions.Any(condition => condition.Column == PlatformColumn.Status))
            throw new ArgumentException("Approval updates require an expected-status guard.", nameof(update));
        Validate(update.Table, update.Conditions.Select(condition => condition.Column));
    }
}
