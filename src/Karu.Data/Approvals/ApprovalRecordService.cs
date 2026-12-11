using System.Data.Common;
using Karu.Data.Dialect;
using Karu.Data.Platform;
using Karu.Data.Records;
using Karu.Extensions.Sdk;
using Karu.Metamodel;
using static Karu.Data.Approvals.ApprovalStorage;

namespace Karu.Data.Approvals;

public sealed record ApprovalRecordAssignment(long AssignmentId, string Approver, string Status, string? Comment,
    DateTime? DecidedAt, bool CanDecide);
public sealed record ApprovalRecordStep(int StepNo, string StepName, string Status, string Rule, DateTime? ActivatedAt,
    DateTime? CompletedAt, IReadOnlyList<ApprovalRecordAssignment> Assignments);
public sealed record ApprovalRecordRequest(long RequestId, string Definition, string Status, DateTime RequestedAt,
    DateTime? CompletedAt, string RequestedBy, string ModelCommit, IReadOnlyList<ApprovalRecordStep> Steps);
public sealed record ApprovalRecordResult(IReadOnlyList<ApprovalRecordRequest> Items);

/// <summary>Read-only approval history of one live record (design D4), in one read snapshot. Every request of every
/// definition registered for the entity type is listed, including definitions no longer in the model, newest first;
/// steps by number, assignments by id. Never provisions identities, writes or executes model code.</summary>
public sealed class ApprovalRecordService(IDialectProvider dialect, AppModel model, ApprovalRuntimeContext runtime, TimeProvider? time = null)
{
    private readonly ApprovalRepository repository = new(dialect);

    /// <summary>Authenticate before checking permissions or parameters; <see cref="For"/> rechecks in its own snapshot.</summary>
    public PlatformUser Authenticate(Caller caller) => Read(caller, scope => scope.InitiatingActor!);

    /// <summary>The record's approval runs, or null when the record is missing or soft-deleted. The caller's read
    /// permission on <paramref name="entity"/> is checked by the endpoint before this is called.</summary>
    public ApprovalRecordResult? For(Caller caller, EntityDef entity, RecordKey id) => Read(caller, scope =>
    {
        var (connection, transaction) = (scope.Connection, scope.Transaction);
        if (new RecordReader(dialect, model).Read(connection, transaction, entity, id) is null) return null;
        var actor = scope.InitiatingActor!;
        var identity = runtime.Directory.Find(actor.Subject, scope.Connection, scope.Transaction) ?? throw new ApprovalDecisionException(ApprovalDecisionError.Unauthenticated);
        var roles = identity.Roles.ToHashSet(StringComparer.Ordinal);
        var readable = Access.Allows(model, entity, StandardAction.Read, new Caller(caller.Name, roles));
        var type = repository.FindEntityType(connection, transaction, entity.QualifiedName);
        if (type is null) return new ApprovalRecordResult([]);

        var names = new Dictionary<long, string>();
        string Name(long userId)
        {
            if (names.TryGetValue(userId, out var known)) return known;
            var row = ApprovalStorage.Read(dialect, connection, transaction, new PlatformQuery(PlatformTable.User,
                [PlatformColumn.Id, PlatformColumn.DisplayName], Conditions: [(PlatformColumn.Id, userId)])).Single();
            return names[userId] = Text(row, "display_name");
        }

        var requests = repository.DefinitionsForEntityType(connection, transaction, type.Id)
            .SelectMany(definition => repository.Requests(connection, transaction, definition.Id, id)
                .Select(request => (Definition: definition.QualifiedName, Request: request)))
            .OrderByDescending(run => run.Request.RequestedAt).ThenByDescending(run => run.Request.Id)
            .Select(run => new ApprovalRecordRequest(run.Request.Id, run.Definition, run.Request.Status,
                run.Request.RequestedAt, run.Request.CompletedAt, Name(run.Request.RequestedBy), run.Request.ModelCommit,
                Array.AsReadOnly(repository.Steps(connection, transaction, run.Request.Id).Select(step =>
                    new ApprovalRecordStep(step.StepNo, step.StepName, step.Status, step.Rule, step.ActivatedAt, step.CompletedAt,
                        Array.AsReadOnly(repository.Assignments(connection, transaction, step.Id).Select(assignment =>
                            new ApprovalRecordAssignment(assignment.Id, Name(assignment.ApproverId), assignment.Status,
                                assignment.Comment, assignment.DecidedAt,
                                ApprovalEligibility.CanDecide(assignment, step, run.Request, actor.Id, roles, readable))).ToArray())))
                    .ToArray())))
            .ToArray();
        return new ApprovalRecordResult(Array.AsReadOnly(requests));
    });

    private T Read<T>(Caller caller, Func<SaveScope, T> read)
    {
        ArgumentNullException.ThrowIfNull(caller);
        if (caller.IsUnrestricted || caller.Name is null) throw new ApprovalDecisionException(ApprovalDecisionError.Unauthenticated);
        try
        {
            using var connection = dialect.Connections.Open();
            using var transaction = dialect.BeginReadTransaction(connection);
            var scope = runtime.Scope(connection, transaction, caller, new SavePipeline(dialect, model, time: time));
            if (scope.InitiatingActor is null) throw new ApprovalDecisionException(ApprovalDecisionError.Unauthenticated);
            return read(scope);
        }
        catch (DbException error) { throw new ApprovalFailedException(error); }
    }
}
