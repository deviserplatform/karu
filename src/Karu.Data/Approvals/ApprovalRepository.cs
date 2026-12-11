using System.Data.Common;
using Karu.Data.Dialect;
using Karu.Data.Platform;
using Karu.Extensions.Sdk;
using C = Karu.Data.Platform.PlatformColumn;
using T = Karu.Data.Platform.PlatformTable;
using static Karu.Data.Approvals.ApprovalStorage;

namespace Karu.Data.Approvals;

public sealed record ApprovalRequestCreate(long DefinitionId, RecordKey RecordId, string Status, string ModelCommit, long RequestedBy, DateTime RequestedAt, string TriggerField, string TriggerState);
public sealed record ApprovalStepCreate(int StepNo, string StepName, string Rule, string ApproverKind, string? ApproverRole);
public sealed record ApprovalRequest(long Id, long DefinitionId, RecordKey RecordId, string Status, string ModelCommit, long RequestedBy, DateTime RequestedAt, DateTime? CompletedAt, string TriggerField, string TriggerState);
public sealed record ApprovalStep(long Id, long RequestId, int StepNo, string StepName, string Rule, string Status, DateTime? ActivatedAt, DateTime? CompletedAt, string ApproverKind, string? ApproverRole,
    string? EscalateAfter = null, string? EscalateRole = null, DateTime? EscalateAt = null, DateTime? EscalatedAt = null);
public sealed record ApprovalAssignment(long Id, long StepId, long ApproverId, string Status, string? Comment, DateTime? DecidedAt, string Source = "Approver");
/// <summary>The escalation snapshot a step stores when it activates: the ISO 8601 duration text, the escalation role and the due time (UTC).</summary>
public sealed record ApprovalStepEscalation(string AfterText, string Role, DateTime At);
public sealed record ApprovalDefinitionIdentity(long Id, string QualifiedName, long EntityTypeId);
public sealed record ApprovalEntityIdentity(long Id, string QualifiedName);

/// <summary>Fixed-platform facts only: no application EntityDef, implicit soft delete, own connection, commit or retry.
/// All methods require the root writer's connection/transaction. False guarded transitions are conflicts, not success.
/// Database failures propagate; the root must roll back before performing any further PostgreSQL work.</summary>
public sealed class ApprovalRepository(IDialectProvider provider)
{
    public long CreateRequest(DbConnection connection, DbTransaction transaction, ApprovalRequestCreate request, IReadOnlyList<ApprovalStepCreate> steps)
    {
        CheckScope(connection, transaction);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(steps);
        if (request.Status != "Pending") throw new ArgumentException("A new approval request must be Pending.", nameof(request));
        var timestamp = Timestamp(provider, request.RequestedAt);
        var id = Insert(provider, connection, transaction, T.ApprovalRequest, new Dictionary<string, object?>
        {
            ["definition_id"] = request.DefinitionId, ["record_key"] = KeyText(request.RecordId), ["status"] = "Pending",
            ["model_commit"] = request.ModelCommit, ["requested_by"] = request.RequestedBy, ["requested_at"] = timestamp,
            ["trigger_field"] = request.TriggerField, ["trigger_state"] = request.TriggerState
        });
        foreach (var step in steps.OrderBy(step => step.StepNo))
            Insert(provider, connection, transaction, T.ApprovalStep, new Dictionary<string, object?>
            {
                ["request_id"] = id, ["step_no"] = step.StepNo, ["step_name"] = step.StepName, ["rule"] = step.Rule,
                ["status"] = "Waiting", ["approver_kind"] = step.ApproverKind, ["approver_role"] = step.ApproverRole
            });
        return id;
    }

    public ApprovalRequest? GetRequest(DbConnection connection, DbTransaction transaction, long id) =>
        One(connection, transaction, T.ApprovalRequest, id) is { } row ? Request(row) : null;

    public IReadOnlyList<ApprovalRequest> Requests(DbConnection connection, DbTransaction transaction,
        long? definitionId = null, RecordKey? recordId = null, string? status = null)
    {
        var conditions = new List<(C Column, object? Value)>();
        if (definitionId is not null) conditions.Add((C.DefinitionId, definitionId));
        if (recordId is not null) conditions.Add((C.RecordId, KeyText(recordId)));
        if (status is not null) conditions.Add((C.Status, status));
        return Array.AsReadOnly(Rows(connection, transaction, T.ApprovalRequest, conditions, [(C.RequestedAt, false), (C.Id, false)]).Select(Request).ToArray());
    }

    public ApprovalStep? GetStep(DbConnection connection, DbTransaction transaction, long id) =>
        One(connection, transaction, T.ApprovalStep, id) is { } row ? Step(row) : null;

    public IReadOnlyList<ApprovalStep> Steps(DbConnection connection, DbTransaction transaction, long requestId) =>
        Array.AsReadOnly(Rows(connection, transaction, T.ApprovalStep, [(C.RequestId, requestId)], [(C.StepNo, false)]).Select(Step).ToArray());

    public ApprovalAssignment? GetAssignment(DbConnection connection, DbTransaction transaction, long id) =>
        One(connection, transaction, T.ApprovalAssignment, id) is { } row ? Assignment(row) : null;

    public IReadOnlyList<ApprovalAssignment> Assignments(DbConnection connection, DbTransaction transaction, long stepId) =>
        Array.AsReadOnly(Rows(connection, transaction, T.ApprovalAssignment, [(C.StepId, stepId)], [(C.Id, false)]).Select(Assignment).ToArray());

    public IReadOnlyList<ApprovalAssignment> AssignmentsForUser(DbConnection connection, DbTransaction transaction, long approverId, string? status = null)
    {
        var conditions = new List<(C Column, object? Value)> { (C.ApproverId, approverId) };
        if (status is not null) conditions.Add((C.Status, status));
        return Array.AsReadOnly(Rows(connection, transaction, T.ApprovalAssignment, conditions, [(C.Id, false)]).Select(Assignment).ToArray());
    }

    /// <param name="source"><c>Approver</c> (default) or <c>Escalation</c>.</param>
    public long AddAssignment(DbConnection connection, DbTransaction transaction, long stepId, long approverId, string source = "Approver")
    {
        if (source is not ("Approver" or "Escalation")) throw new ArgumentException("Assignment source must be Approver or Escalation.", nameof(source));
        return Insert(provider, connection, transaction, T.ApprovalAssignment, new Dictionary<string, object?>
        { ["step_id"] = stepId, ["approver_id"] = approverId, ["status"] = "Pending", ["source"] = source });
    }

    /// <summary>Waiting to Active, stamping the activation time and, when given, the escalation snapshot (duration text, role, due time).
    /// False when the step is not Waiting. A null escalation stores none.</summary>
    public bool ActivateStep(DbConnection connection, DbTransaction transaction, long stepId, DateTime at, ApprovalStepEscalation? escalation = null)
    {
        CheckScope(connection, transaction);
        var values = new Dictionary<C, object?> { [C.Status] = "Active", [C.ActivatedAt] = Timestamp(provider, at) };
        if (escalation is not null)
        {
            if (string.IsNullOrEmpty(escalation.AfterText) || string.IsNullOrEmpty(escalation.Role))
                throw new ArgumentException("An escalation snapshot needs a duration text and a role.", nameof(escalation));
            values[C.EscalateAfter] = escalation.AfterText;
            values[C.EscalateRole] = escalation.Role;
            values[C.EscalateAt] = Timestamp(provider, escalation.At);
        }
        return Change(connection, transaction, T.ApprovalStep, stepId, "Waiting", values);
    }

    /// <summary>Stamps <c>escalated_at</c> on an Active step that has a snapshot and has not escalated. False when it changed nothing
    /// (not Active, no snapshot, or already escalated), so a step escalates at most once.</summary>
    public bool MarkEscalated(DbConnection connection, DbTransaction transaction, long stepId, DateTime at)
    {
        CheckScope(connection, transaction);
        var stamp = Timestamp(provider, at);
        if (GetStep(connection, transaction, stepId) is not { Status: "Active", EscalatedAt: null, EscalateAt: not null }) return false;
        return Update(provider, connection, transaction, new PlatformUpdate(T.ApprovalStep, new Dictionary<C, object?> { [C.EscalatedAt] = stamp },
            [(C.Id, stepId), (C.Status, "Active"), (C.EscalatedAt, null)])) == 1;
    }

    /// <summary>Active steps that have a due time at or before <paramref name="now"/> and have not escalated, earliest due time first
    /// (then step id), at most <paramref name="limit"/>. The request's status and model commit are for the caller to check.</summary>
    public IReadOnlyList<ApprovalStep> DueSteps(DbConnection connection, DbTransaction transaction, DateTime now, int limit)
    {
        CheckScope(connection, transaction);
        if (limit < 1) throw new ArgumentOutOfRangeException(nameof(limit));
        var query = new PlatformQuery(T.ApprovalStep, PlatformSchema.ColumnsFor(T.ApprovalStep), OrderBy: [(C.EscalateAt, false), (C.Id, false)], Limit: limit,
            Conditions: [(C.Status, "Active"), (C.EscalatedAt, null)], Ranges: [new PlatformRange(C.EscalateAt, PlatformOperator.LessOrEqual, Timestamp(provider, now))]);
        return Array.AsReadOnly(Read(provider, connection, transaction, query).Select(Step).ToArray());
    }

    public bool TransitionRequest(DbConnection connection, DbTransaction transaction, long id, string expectedStatus, string nextStatus, DateTime? completedAt = null)
    {
        CheckScope(connection, transaction);
        if (nextStatus is not ("Approved" or "Rejected" or "Cancelled")) throw new ArgumentException("Invalid terminal request status.", nameof(nextStatus));
        if (expectedStatus != "Pending") return false; // Terminal history is immutable even if a caller guesses its current status.
        return Change(connection, transaction, T.ApprovalRequest, id, "Pending", new Dictionary<C, object?>
        { [C.Status] = nextStatus, [C.CompletedAt] = Timestamp(provider, completedAt ?? throw new ArgumentException("Completion time is required.", nameof(completedAt))) });
    }

    public bool TransitionStep(DbConnection connection, DbTransaction transaction, long id, string expectedStatus, string nextStatus, DateTime at)
    {
        CheckScope(connection, transaction);
        if (expectedStatus is not ("Waiting" or "Active")) return false;
        var valid = expectedStatus == "Waiting" ? nextStatus is "Active" or "Skipped" or "Cancelled" : nextStatus is "Approved" or "Cancelled";
        if (!valid) throw new ArgumentException("Invalid step transition.", nameof(nextStatus));
        return Change(connection, transaction, T.ApprovalStep, id, expectedStatus, new Dictionary<C, object?>
        { [C.Status] = nextStatus, [nextStatus == "Active" ? C.ActivatedAt : C.CompletedAt] = Timestamp(provider, at) });
    }

    public bool DecideAssignment(DbConnection connection, DbTransaction transaction, long id, string decision, string comment, DateTime at)
    {
        if (decision is not ("Approved" or "Rejected")) throw new ArgumentException("Decision must be Approved or Rejected.", nameof(decision));
        ArgumentNullException.ThrowIfNull(comment);
        return Change(connection, transaction, T.ApprovalAssignment, id, "Pending", new Dictionary<C, object?>
        { [C.Status] = decision, [C.Comment] = comment, [C.DecidedAt] = Timestamp(provider, at) });
    }

    /// <summary>Cancel only unsettled assignments; never overwrite an approver's comment/time or invent a decision timestamp.</summary>
    public int CancelAssignments(DbConnection connection, DbTransaction transaction, long stepId) =>
        Update(provider, connection, transaction, new PlatformUpdate(T.ApprovalAssignment,
            new Dictionary<C, object?> { [C.Status] = "Cancelled" }, [(C.StepId, stepId), (C.Status, "Pending")]));

    public int CancelSteps(DbConnection connection, DbTransaction transaction, long requestId, DateTime at)
    {
        var changed = 0;
        foreach (var step in Steps(connection, transaction, requestId))
            if (step.Status is "Waiting" or "Active" && TransitionStep(connection, transaction, step.Id, step.Status, "Cancelled", at)) ++changed;
        return changed;
    }

    public ApprovalDefinitionIdentity? FindDefinition(DbConnection connection, DbTransaction transaction, string qualifiedName) =>
        Rows(connection, transaction, T.ApprovalDefinition, [(C.QualifiedName, qualifiedName)], null).SingleOrDefault() is { } row ? Definition(row) : null;
    public ApprovalDefinitionIdentity? GetDefinition(DbConnection connection, DbTransaction transaction, long id) =>
        One(connection, transaction, T.ApprovalDefinition, id) is { } row ? Definition(row) : null;
    /// <summary>Every registered definition on an entity type, current or removed from the model, ordered by ID.</summary>
    public IReadOnlyList<ApprovalDefinitionIdentity> DefinitionsForEntityType(DbConnection connection, DbTransaction transaction, long entityTypeId) =>
        Array.AsReadOnly(Rows(connection, transaction, T.ApprovalDefinition, [(C.EntityTypeId, entityTypeId)], [(C.Id, false)]).Select(Definition).ToArray());
    public ApprovalEntityIdentity? FindEntityType(DbConnection connection, DbTransaction transaction, string qualifiedName) =>
        Rows(connection, transaction, T.EntityType, [(C.QualifiedName, qualifiedName)], null).SingleOrDefault() is { } row
            ? new(Id(row), Text(row, "qualified_name")) : null;
    public ApprovalEntityIdentity? GetEntityType(DbConnection connection, DbTransaction transaction, long id) =>
        One(connection, transaction, T.EntityType, id) is { } row ? new(Id(row), Text(row, "qualified_name")) : null;

    private bool Change(DbConnection connection, DbTransaction transaction, T table, long id, string expectedStatus, IReadOnlyDictionary<C, object?> values) =>
        Update(provider, connection, transaction, new PlatformUpdate(table, values, [(C.Id, id), (C.Status, expectedStatus)])) == 1;
    private IDictionary<string, object?>? One(DbConnection connection, DbTransaction transaction, T table, long id) =>
        Rows(connection, transaction, table, [(C.Id, id)], null).SingleOrDefault();
    private IReadOnlyList<IDictionary<string, object?>> Rows(DbConnection connection, DbTransaction transaction, T table,
        IReadOnlyList<(C Column, object? Value)> conditions, IReadOnlyList<(C Column, bool Descending)>? order) =>
        Read(provider, connection, transaction, new PlatformQuery(table, PlatformSchema.ColumnsFor(table), OrderBy: order, Conditions: conditions));

    private static ApprovalRequest Request(IDictionary<string, object?> row) => new(Id(row), Id(row, "definition_id"), Key(row, "record_key"),
        Text(row, "status"), Text(row, "model_commit"), Id(row, "requested_by"), Utc(row["requested_at"]!), OptionalTime(row, "completed_at"), Text(row, "trigger_field"), Text(row, "trigger_state"));
    private static ApprovalStep Step(IDictionary<string, object?> row) => new(Id(row), Id(row, "request_id"), checked((int)Id(row, "step_no")),
        Text(row, "step_name"), Text(row, "rule"), Text(row, "status"), OptionalTime(row, "activated_at"), OptionalTime(row, "completed_at"), Text(row, "approver_kind"), row["approver_role"] as string,
        row["escalate_after"] as string, row["escalate_role"] as string, OptionalTime(row, "escalate_at"), OptionalTime(row, "escalated_at"));
    private static ApprovalAssignment Assignment(IDictionary<string, object?> row) => new(Id(row), Id(row, "step_id"), Id(row, "approver_id"), Text(row, "status"), row["comment"] as string, OptionalTime(row, "decided_at"), Text(row, "source"));
    private static ApprovalDefinitionIdentity Definition(IDictionary<string, object?> row) => new(Id(row), Text(row, "qualified_name"), Id(row, "entity_type_id"));
}
