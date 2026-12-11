using System.Data.Common;
using Karu.Data.Dialect;
using Karu.Data.Records;
using Karu.Extensions.Sdk;
using Karu.Metamodel;

namespace Karu.Data.Approvals;

public enum ApprovalDecisionStatus { Pending, Approved, Rejected }
public sealed record ApprovalDecisionResult(long AssignmentId, long RequestId, ApprovalDecisionStatus Status);
public enum ApprovalDecisionError { Unauthenticated, NotFound, Forbidden, Conflict, ModelChanged, InvalidDecision, InvalidComment }
public sealed class ApprovalDecisionException(ApprovalDecisionError error) : Exception(error switch
{
    ApprovalDecisionError.Unauthenticated => "Sign in to use this application.",
    ApprovalDecisionError.NotFound => "Approval assignment was not found.",
    ApprovalDecisionError.Forbidden => "You may not decide this approval.",
    ApprovalDecisionError.Conflict => "This approval is no longer pending.",
    ApprovalDecisionError.ModelChanged => "The model has changed since this approval was requested; cancel this run before starting another.",
    ApprovalDecisionError.InvalidDecision => "Decision must be 'Approved' or 'Rejected'.",
    _ => "Comment must be a string of at most 2000 characters."
})
{
    public ApprovalDecisionError Error { get; } = error;
    public string Code => Error switch
    {
        ApprovalDecisionError.Unauthenticated => "unauthenticated", ApprovalDecisionError.NotFound => "notFound",
        ApprovalDecisionError.Forbidden => "forbidden", ApprovalDecisionError.Conflict => "approvalNotPending",
        ApprovalDecisionError.ModelChanged => "modelChanged", ApprovalDecisionError.InvalidDecision => "invalidDecision", _ => "invalidComment"
    };
    public string? Field => Error switch { ApprovalDecisionError.InvalidDecision => "decision", ApprovalDecisionError.InvalidComment => "comment", _ => null };
}

public enum ApprovalCompletionStatus { Invalid, NotAvailable, NotFound, Referenced }
public sealed class ApprovalCompletionException(ApprovalCompletionStatus status, IReadOnlyList<FieldError> errors)
    : Exception("The approval completion command was refused.")
{
    public ApprovalCompletionStatus Status { get; } = status;
    public IReadOnlyList<FieldError> Errors { get; } = Array.AsReadOnly(errors.ToArray());
}

public sealed class ApprovalFailedException(Exception cause) : Exception("Approval work failed; nothing was committed.", cause);

/// <summary>Root decision owner. The deliberately coarse database writer gate serializes final decisions with all
/// runtime writes, including nested subscriber effects. It trades throughput for one lock order and a five-second bound.
/// No extension work is retried. Only this owner commits or rolls back; completion uses the existing pipeline core.</summary>
public sealed class ApprovalDecisionService(IDialectProvider dialect, AppModel model, ApprovalRuntimeContext runtime, IExtensionInvoker? extensions = null, TimeProvider? time = null)
{
    private readonly SavePipeline pipeline = new(dialect, model, extensions, time);
    private readonly ApprovalRepository repository = new(dialect);
    private readonly ApprovalEngine engine = new(new ApprovalRepository(dialect), new ApprovalAuditWriter(dialect));

    // Boundary observation only, like CommandService.BeforeWrite; never substitutes for the real gate or storage.
    internal Action<DbConnection>? BeforeGate { get; init; }
    internal Action<DbConnection, DbTransaction>? BeforeWrite { get; init; }

    public ApprovalDecisionResult Decide(long assignmentId, string decision, string? comment, Caller caller)
    {
        ArgumentNullException.ThrowIfNull(caller);
        if (caller.IsUnrestricted || caller.Name is null) throw new ApprovalDecisionException(ApprovalDecisionError.Unauthenticated);
        try
        {
            using var connection = dialect.Connections.Open();
            BeforeGate?.Invoke(connection);
            using var transaction = dialect.BeginWriteTransaction(connection, ApprovalRuntimeContext.GateTimeout);
            try
            {
                pipeline.BeforeWrite = BeforeWrite;
                var scope = runtime.Scope(connection, transaction, caller, pipeline);
                var authorized = RequireAuthorization(scope, assignmentId);
                var (assignment, step, request, registered, entity) = authorized;

                // Authorization precedes input/state/model errors; a non-owner learns nothing about another run.
                if (decision is not ("Approved" or "Rejected")) throw new ApprovalDecisionException(ApprovalDecisionError.InvalidDecision);
                if (comment is null || comment.Length > 2000) throw new ApprovalDecisionException(ApprovalDecisionError.InvalidComment);
                if (assignment.Status != "Pending" || step.Status != "Active" || request.Status != "Pending")
                    throw new ApprovalDecisionException(ApprovalDecisionError.Conflict);
                var target = pipeline.Reader.Read(connection, transaction, entity, ApprovalStorage.Typed(entity, request.RecordId));
                if (target is null) throw new ApprovalDecisionException(ApprovalDecisionError.Conflict);
                var trigger = entity.Field(request.TriggerField);
                if (trigger is not null && (!target.TryGetValue(trigger.Name, out var state) ||
                    !StringComparer.Ordinal.Equals(Convert.ToString(state, System.Globalization.CultureInfo.InvariantCulture), request.TriggerState)))
                    throw new ApprovalDecisionException(ApprovalDecisionError.Conflict);
                if (!StringComparer.Ordinal.Equals(request.ModelCommit, runtime.ModelCommit))
                    throw new ApprovalDecisionException(ApprovalDecisionError.ModelChanged);
                if (trigger is null) throw new ApprovalDecisionException(ApprovalDecisionError.Conflict);
                var definition = model.Approvals.SingleOrDefault(d => d.QualifiedName == registered!.QualifiedName);
                if (definition is null) throw new ApprovalDecisionException(ApprovalDecisionError.ModelChanged);

                engine.Decide(scope, request, step, assignment, definition, entity, decision, comment, Complete);
                var final = repository.GetRequest(connection, transaction, request.Id)!;
                var result = new ApprovalDecisionResult(assignmentId, request.Id, Enum.Parse<ApprovalDecisionStatus>(final.Status));
                transaction.Commit();
                runtime.Signal?.Wake(); // add-notifications D7: only after a successful commit
                return result; // No status is exposed until the whole root commit succeeds.
            }
            catch (Exception failure)
            {
                try { transaction.Rollback(); }
                catch (Exception rollbackFailure) { throw new ApprovalFailedException(new AggregateException(failure, rollbackFailure)); }
                throw;
            }
        }
        catch (DbException failure) { throw new ApprovalFailedException(failure); }
    }

    /// <summary>Read-only HTTP preflight before body parsing. Never settles work or substitutes for the full
    /// authorization/state recheck inside Decide's writer transaction.</summary>
    public void Authorize(long assignmentId, Caller caller)
    {
        ArgumentNullException.ThrowIfNull(caller);
        if (caller.IsUnrestricted || caller.Name is null) throw new ApprovalDecisionException(ApprovalDecisionError.Unauthenticated);
        try
        {
            using var connection = dialect.Connections.Open(); using var transaction = dialect.BeginReadTransaction(connection);
            var scope = runtime.Scope(connection, transaction, caller, new SavePipeline(dialect, model, time: time));
            _ = RequireAuthorization(scope, assignmentId);
        }
        catch (DbException failure) { throw new ApprovalFailedException(failure); }
    }

    private sealed record Authorization(ApprovalAssignment Assignment, ApprovalStep Step, ApprovalRequest Request,
        ApprovalDefinitionIdentity Registration, EntityDef Entity);

    private Authorization RequireAuthorization(SaveScope scope, long assignmentId)
    {
        var (connection, transaction) = (scope.Connection, scope.Transaction);
        var actor = scope.InitiatingActor ?? throw new ApprovalDecisionException(ApprovalDecisionError.Unauthenticated);
        var assignment = assignmentId > 0 ? repository.GetAssignment(connection, transaction, assignmentId) : null;
        if (assignment is null || assignment.ApproverId != actor.Id) throw new ApprovalDecisionException(ApprovalDecisionError.NotFound);
        var step = repository.GetStep(connection, transaction, assignment.StepId);
        var request = step is null ? null : repository.GetRequest(connection, transaction, step.RequestId);
        if (step is null || request is null) throw new ApprovalDecisionException(ApprovalDecisionError.NotFound);
        var identity = runtime.Directory.Find(actor.Subject, scope.Connection, scope.Transaction);
        var registered = repository.GetDefinition(connection, transaction, request.DefinitionId);
        var entityIdentity = registered is null ? null : repository.GetEntityType(connection, transaction, registered.EntityTypeId);
        var entity = entityIdentity is null ? null : model.FindEntity(entityIdentity.QualifiedName);
        var currentCaller = identity is null ? null : new Caller(scope.Caller.Name, identity.Roles.ToHashSet(StringComparer.Ordinal));
        // Design D9: an escalation assignment needs the step's snapshotted escalation role (any approver kind);
        // an original assignment keeps the step's own approver rule.
        var roleDenied = identity is null || (assignment.Source == "Escalation"
            ? step.EscalateRole is null || !identity.Roles.Contains(step.EscalateRole, StringComparer.Ordinal)
            : step.ApproverKind == "Role" && !identity.Roles.Contains(step.ApproverRole!, StringComparer.Ordinal) ||
              step.ApproverKind is not ("Role" or "Resolver"));
        if (roleDenied || entity is null || currentCaller is null || !Access.Allows(model, entity, StandardAction.Read, currentCaller))
            throw new ApprovalDecisionException(ApprovalDecisionError.Forbidden);
        return new(assignment, step, request, registered!, entity);
    }

    /// <summary>Reusable by state-entry hooks: already-terminal request, exact root transaction and trusted provenance.
    /// Preserve normal pipeline refusals rather than turning a business/input error into a generic extension failure.</summary>
    internal static void Complete(SaveScope scope, ApprovalRequest request, ApprovalCompletionDef completion, string? comment)
    {
        var command = scope.Pipeline.Model.Commands.SingleOrDefault(c => c.QualifiedName == completion.Command);
        var repository = new ApprovalRepository(scope.Pipeline.Dialect);
        var registered = repository.GetDefinition(scope.Connection, scope.Transaction, request.DefinitionId);
        var target = registered is null ? null : repository.GetEntityType(scope.Connection, scope.Transaction, registered.EntityTypeId);
        if (scope.PlatformOrigin?.AuditCorrelation != request.Id || command is null || command.Kind != CommandKind.Custom ||
            !(command.SystemOnly || command.Roles.SequenceEqual(["System"])) || command.Entity != target?.QualifiedName)
            throw new InvalidOperationException("Approval completion requires a correlated platform-only command on its target entity.");
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var binding in completion.Inputs)
        {
            if (binding.Source.Kind != ApprovalInputSourceKind.Comment) throw new InvalidOperationException("Unsupported approval input binding.");
            values.Add(binding.Input, comment ?? string.Empty);
        }
        var outcome = scope.Pipeline.Run(scope, command, request.RecordId, System.Text.Json.JsonSerializer.SerializeToElement(values));
        if (!outcome.IsOk)
            throw new ApprovalCompletionException(outcome.Status switch
            {
                WriteStatus.NotAvailable => ApprovalCompletionStatus.NotAvailable,
                WriteStatus.NotFound => ApprovalCompletionStatus.NotFound,
                WriteStatus.Referenced => ApprovalCompletionStatus.Referenced,
                _ => ApprovalCompletionStatus.Invalid
            }, outcome.Errors);
    }
}
