using System.Data.Common;
using Karu.Data.Records;
using Karu.Extensions.Sdk;
using Karu.Metamodel;

namespace Karu.Data.Approvals;

/// <summary>Runtime-only lifecycle hooks in the existing write transaction, before the write's events. No root
/// ownership, independent connection, retries, old model code or synthesized initiating identity.</summary>
internal sealed class ApprovalStateHooks(ApprovalRepository repository, ApprovalAuditWriter audit)
{
    private readonly ApprovalEngine engine = new(repository, audit);

    public Record? Before(SaveScope scope, EntityDef entity, RecordKey id)
    {
        try { return scope.Pipeline.Reader.Read(scope.Connection, scope.Transaction, entity, id); }
        catch (DbException error) { throw new ApprovalFailedException(error); }
    }

    public void After(SaveScope scope, EntityDef entity, RecordKey id, Record? before, string? command)
    {
        try
        {
            var current = scope.Pipeline.Reader.Read(scope.Connection, scope.Transaction, entity, id);
            // Registry identity, not current approval declarations, locates historical runs. Observe actual
            // state/live changes; never synthesize an upgrade exit or execute/reconstruct old model code.
            var pending = repository.Requests(scope.Connection, scope.Transaction, recordId: id, status: "Pending");
            if (pending.Count > 0)
            {
                var identity = repository.FindEntityType(scope.Connection, scope.Transaction, entity.QualifiedName)
                    ?? throw new InvalidOperationException("The written entity is not registered.");
                foreach (var request in pending)
                {
                    var definition = repository.GetDefinition(scope.Connection, scope.Transaction, request.DefinitionId)
                        ?? throw new InvalidOperationException("The approval definition is not registered.");
                    var exited = current is null || IsIn(before, request.TriggerField, request.TriggerState) &&
                        !IsIn(current, request.TriggerField, request.TriggerState);
                    if (definition.EntityTypeId != identity.Id || !exited) continue;
                    Cancel(scope, request, definition.EntityTypeId, command);
                }
            }

            foreach (var definition in scope.Pipeline.Model.Approvals.Where(d => d.Entity == entity.QualifiedName))
            {
                // Compare the actual transition, not the command declaration or a default-filled input. An earlier
                // all-skipped completion can itself transition this target; re-read before each later declaration.
                if (IsIn(before, definition.TriggerField, definition.TriggerState)) continue;
                current = scope.Pipeline.Reader.Read(scope.Connection, scope.Transaction, entity, id);
                if (!IsIn(current, definition.TriggerField, definition.TriggerState)) continue;
                engine.Activate(scope, definition, entity, id, ApprovalDecisionService.Complete);
            }
        }
        catch (DbException error) { throw new ApprovalFailedException(error); }
    }

    private void Cancel(SaveScope scope, ApprovalRequest request, long entityId, string? command)
    {
        var now = scope.Pipeline.Now();
        if (!repository.TransitionRequest(scope.Connection, scope.Transaction, request.Id, "Pending", "Cancelled", now))
            throw new InvalidOperationException("Approval cancellation conflicted with a terminal transition.");
        foreach (var step in repository.Steps(scope.Connection, scope.Transaction, request.Id))
            repository.CancelAssignments(scope.Connection, scope.Transaction, step.Id);
        repository.CancelSteps(scope.Connection, scope.Transaction, request.Id, now);
        // Automatic lifecycle work is System work; retain the actual root initiator when present. This never
        // provisions a user, impersonates requested_by, or grants platform provenance to the business caller.
        audit.Append(scope.Connection, scope.Transaction, new ApprovalAuditEntry(request.Id, null, "Cancelled",
            scope.InitiatingActor?.Id, "System", command, entityId, request.RecordId, null, request.ModelCommit,
            scope.ModelCommit ?? throw new InvalidOperationException("Approval cancellation requires the running model commit."), now));
    }

    private static bool IsIn(Record? record, string field, string state) =>
        record is not null && record.TryGetValue(field, out var value) && value is string text &&
        string.Equals(text, state, StringComparison.Ordinal);
}
