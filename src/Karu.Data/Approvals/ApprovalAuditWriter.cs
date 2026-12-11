using System.Data.Common;
using Karu.Data.Dialect;
using Karu.Data.Platform;
using Karu.Extensions.Sdk;
using C = Karu.Data.Platform.PlatformColumn;
using T = Karu.Data.Platform.PlatformTable;
using static Karu.Data.Approvals.ApprovalStorage;

namespace Karu.Data.Approvals;

/// <summary>Only explicitly scoped audit facts; never accepts credential, full-record or unrestricted input payloads.</summary>
public sealed record ApprovalAuditEntry(long RequestId, long? AssignmentId, string Action, long? ActorId, string ActorKind,
    string? CommandName, long? TargetEntityTypeId, RecordKey? TargetRecordId, string? Comment, string RequestModelCommit,
    string ExecutionModelCommit, DateTime OccurredAt);
public sealed record ApprovalAuditRecord(long Id, ApprovalAuditEntry Entry);

/// <summary>Append-only in the caller's transaction. No update/delete/independent commit or swallowed failures.
/// The root rolls back on any error, including an audit storage failure, before further PostgreSQL reads.</summary>
public sealed class ApprovalAuditWriter(IDialectProvider provider)
{
    /// <summary>Audit action of an overdue step reaching its escalation role (D10).</summary>
    public const string Escalated = "Escalated";

    private static readonly IReadOnlySet<string> Actions = new HashSet<string>(StringComparer.Ordinal)
    { "Requested", "StepActivated", "StepSkipped", "Decided", "Completed", "Cancelled", "CommandExecuted", "RecordCreated", "RecordUpdated", "RecordDeleted", Escalated };

    public long Append(DbConnection connection, DbTransaction transaction, ApprovalAuditEntry entry)
    {
        CheckScope(connection, transaction);
        ArgumentNullException.ThrowIfNull(entry);
        if (!Actions.Contains(entry.Action)) throw new ArgumentException("Unknown approval audit action.", nameof(entry));
        if (entry.ActorKind is not ("User" or "System") || entry.ActorKind == "User" && entry.ActorId is null)
            throw new ArgumentException("User audit entries require an actor; actor kind must be User or System.", nameof(entry));
        if ((entry.TargetEntityTypeId is null) != (entry.TargetRecordId is null))
            throw new ArgumentException("Audit target entity and record must be paired.", nameof(entry));
        if (entry.Comment is not null && entry.Action is not ("Decided" or "Completed" or "CommandExecuted"))
            throw new ArgumentException("Comments are scoped to decisions and completion records.", nameof(entry));
        if (entry.AssignmentId is { } assignmentId)
        {
            var repository = new ApprovalRepository(provider);
            var assignment = repository.GetAssignment(connection, transaction, assignmentId);
            if (assignment is null || repository.GetStep(connection, transaction, assignment.StepId)?.RequestId != entry.RequestId)
                throw new ArgumentException("Audit assignment must belong to the audit request.", nameof(entry));
        }
        return Insert(provider, connection, transaction, T.ApprovalAudit, new Dictionary<string, object?>
        {
            ["request_id"] = entry.RequestId, ["assignment_id"] = entry.AssignmentId, ["action"] = entry.Action,
            ["actor_id"] = entry.ActorId, ["actor_kind"] = entry.ActorKind, ["command_name"] = entry.CommandName,
            ["target_entity_type_id"] = entry.TargetEntityTypeId, ["target_record_key"] = entry.TargetRecordId is { } target ? KeyText(target) : null,
            ["comment"] = entry.Comment, ["request_model_commit"] = entry.RequestModelCommit,
            ["execution_model_commit"] = entry.ExecutionModelCommit, ["occurred_at"] = Timestamp(provider, entry.OccurredAt)
        });
    }

    public IReadOnlyList<ApprovalAuditRecord> ReadForRequest(DbConnection connection, DbTransaction transaction, long requestId)
    {
        var rows = Read(provider, connection, transaction, new PlatformQuery(T.ApprovalAudit, PlatformSchema.ColumnsFor(T.ApprovalAudit),
            C.RequestId, requestId, [(C.Id, false)]));
        return Array.AsReadOnly(rows.Select(row => new ApprovalAuditRecord(Id(row), new ApprovalAuditEntry(
            Id(row, "request_id"), OptionalId(row, "assignment_id"), Text(row, "action"), OptionalId(row, "actor_id"), Text(row, "actor_kind"),
            row["command_name"] as string, OptionalId(row, "target_entity_type_id"), row["target_record_key"] is null ? null : Key(row, "target_record_key"), row["comment"] as string,
            Text(row, "request_model_commit"), Text(row, "execution_model_commit"), Utc(row["occurred_at"]!)))).ToArray());
    }

    private static long? OptionalId(IDictionary<string, object?> row, string column) => row[column] is null ? null : Id(row, column);
}
