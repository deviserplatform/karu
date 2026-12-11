using System.Collections.Concurrent;
using System.Data.Common;
using Karu.Data.Dialect;
using Karu.Data.Jobs;
using Karu.Data.Records;
using Karu.Extensions.Sdk;
using Karu.Metamodel;

namespace Karu.Data.Approvals;

/// <summary>A step whose escalation failed (its transaction rolled back; the next run tries it again).</summary>
public sealed record EscalationFailure(long StepId, Exception Error);

/// <summary>What one <see cref="ApprovalEscalationService.EscalateDue"/> run did: steps escalated, steps overdue but with nobody to
/// add (not marked, tried again next run) and steps that failed.</summary>
public sealed record EscalationRun(int Escalated, int Waiting, IReadOnlyList<EscalationFailure> Failed)
{
    /// <summary>True when a job body has something to record: a step escalated or failed.</summary>
    public bool HasWork => Escalated > 0 || Failed.Count > 0;

    /// <summary>The text that fails the job run: <c>Escalation failed for N step(s): 12, 15. First error: Type: message</c>
    /// (step ids in run order, error in the D1.15 form, at most 1000 characters). Null when nothing failed.</summary>
    public string? FailureSummary()
    {
        if (Failed.Count == 0) return null;
        var text = $"Escalation failed for {Failed.Count} {(Failed.Count == 1 ? "step" : "steps")}: " +
            $"{string.Join(", ", Failed.Select(f => f.StepId.ToString(System.Globalization.CultureInfo.InvariantCulture)))}. " +
            $"First error: {JobRunner.Summary(Failed[0].Error)}";
        return text.Length > Karu.Data.Jobs.JobRunStore.MaxSummaryLength ? text[..Karu.Data.Jobs.JobRunStore.MaxSummaryLength] : text;
    }

    /// <summary>Throws <see cref="EscalationFailedException"/> carrying <see cref="FailureSummary"/> when a step failed.</summary>
    public void ThrowIfFailed()
    {
        if (FailureSummary() is { } summary) throw new EscalationFailedException(summary, Failed[0].Error);
    }
}

/// <summary>Raised by <see cref="EscalationRun.ThrowIfFailed"/>; the message is the failure summary.</summary>
public sealed class EscalationFailedException(string summary, Exception first) : Exception(summary, first);

/// <summary>Escalates overdue approval steps (add-jobs-and-escalation D10): per step one root write transaction under the
/// database write gate adds the escalation role's users as assignments, marks the step escalated, audits it and fires the
/// <c>escalated</c> notifications; the delivery signal wakes after the commit. A step escalates at most once.</summary>
public sealed class ApprovalEscalationService(IDialectProvider dialect, AppModel model, ApprovalRuntimeContext runtime,
    IExtensionInvoker? extensions = null, TimeProvider? time = null, Action<string>? warn = null)
{
    /// <summary>The most due steps one run takes, oldest due first.</summary>
    public const int Limit = 100;

    private readonly SavePipeline _pipeline = new(dialect, model, extensions, time);
    private readonly ApprovalRepository _repository = new(dialect);
    private readonly ApprovalAuditWriter _audit = new(dialect);
    private readonly ConcurrentDictionary<long, byte> _warned = new();

    // Boundary observation for tests only (like ApprovalDecisionService.BeforeWrite).
    internal Action<DbConnection, DbTransaction>? BeforeCommit { get; init; }
    internal Action<DbConnection>? BeforeGate { get; init; }

    public EscalationRun EscalateDue()
    {
        IReadOnlyList<ApprovalStep> due;
        using (var connection = dialect.Connections.Open())
        using (var read = dialect.BeginReadTransaction(connection))
            due = _repository.DueSteps(connection, read, _pipeline.Now(), Limit);

        int escalated = 0, waiting = 0;
        var failed = new List<EscalationFailure>();
        foreach (var step in due)
        {
            try
            {
                switch (EscalateOne(step.Id))
                {
                    case Outcome.Escalated: escalated++; break;
                    case Outcome.Waiting: waiting++; break;
                }
            }
            catch (Exception error)
            {
                failed.Add(new EscalationFailure(step.Id, error));
            }
        }
        return new EscalationRun(escalated, waiting, failed);
    }

    private enum Outcome { Skipped, Waiting, Escalated }

    private Outcome EscalateOne(long stepId)
    {
        using var connection = dialect.Connections.Open();
        BeforeGate?.Invoke(connection);
        using var transaction = dialect.BeginWriteTransaction(connection, ApprovalRuntimeContext.GateTimeout);
        Outcome outcome;
        try
        {
            outcome = Escalate(connection, transaction, stepId);
            if (outcome == Outcome.Escalated)
            {
                BeforeCommit?.Invoke(connection, transaction);
                transaction.Commit();
            }
            else transaction.Rollback();
        }
        catch (Exception failure)
        {
            try { transaction.Rollback(); }
            catch (Exception rollbackFailure) { throw new AggregateException(failure, rollbackFailure); }
            throw;
        }
        if (outcome == Outcome.Escalated) runtime.Signal?.Wake(); // only after a successful commit
        return outcome;
    }

    private Outcome Escalate(DbConnection connection, DbTransaction transaction, long stepId)
    {
        var at = _pipeline.Now();
        var step = _repository.GetStep(connection, transaction, stepId);
        if (step is not { Status: "Active", EscalatedAt: null, EscalateAt: { } dueAt, EscalateRole: { } role } || dueAt > at) return Outcome.Skipped;
        var request = _repository.GetRequest(connection, transaction, step.RequestId);
        if (request is not { Status: "Pending" } || !StringComparer.Ordinal.Equals(request.ModelCommit, runtime.ModelCommit)) return Outcome.Skipped;
        var registered = _repository.GetDefinition(connection, transaction, request.DefinitionId);
        var definition = registered is null ? null : model.Approvals.SingleOrDefault(d => d.QualifiedName == registered.QualifiedName);
        var entityIdentity = registered is null ? null : _repository.GetEntityType(connection, transaction, registered.EntityTypeId);
        var entity = entityIdentity is null ? null : model.FindEntity(entityIdentity.QualifiedName);
        if (definition is null || entity is null) return Outcome.Skipped;

        var held = _repository.Assignments(connection, transaction, step.Id).Select(a => a.ApproverId).ToHashSet();
        var users = runtime.Users.ForRole(role, runtime.Directory, connection, transaction)
            .Where(user => !held.Contains(user.Id)).OrderBy(user => user.Id).ToArray();
        if (users.Length == 0)
        {
            if (_warned.TryAdd(step.Id, 0))
                warn?.Invoke($"Step {step.Id} ({definition.Name}.{step.StepName}) is overdue, but no signed-in user with role {role} can be added; escalation is tried again on the next run.");
            return Outcome.Waiting;
        }

        foreach (var user in users) _repository.AddAssignment(connection, transaction, step.Id, user.Id, "Escalation");
        if (!_repository.MarkEscalated(connection, transaction, step.Id, at)) return Outcome.Skipped; // caller rolls back
        _pipeline.ApprovalAudit ??= _audit;
        var scope = runtime.Scope(connection, transaction, PlatformJobContext.JobCaller, _pipeline);
        _audit.Append(connection, transaction, new ApprovalAuditEntry(request.Id, null, ApprovalAuditWriter.Escalated, null, "System",
            null, null, null, null, request.ModelCommit, runtime.ModelCommit, at));
        ApprovalEngine.Notify(scope, definition, entity, ApprovalStorage.Typed(entity, request.RecordId), ApprovalNotificationEvent.Escalated, step.StepName, users, request.RequestedBy);
        return Outcome.Escalated;
    }
}
