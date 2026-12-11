using System.Data.Common;
using Dapper;
using Karu.Data.Dialect;
using Karu.Data.Platform;
using Karu.Data.Records;
using Karu.Metamodel;
using static Karu.Data.Approvals.ApprovalStorage;

namespace Karu.Data.Approvals;

public sealed record ApprovalPendingItem(long AssignmentId, long RequestId, string Definition, string Entity,
    object RecordId, string RecordKey, string StepName, DateTime RequestedAt, string ModelCommit, string Display);
public sealed record ApprovalPendingResult(IReadOnlyList<ApprovalPendingItem> Items, long Total, int Page, int Size);

/// <summary>Read-only owned-assignment snapshots. Never provisions identities or executes old model code. Status,
/// source-role, live and readable-target filters are compiled before both count and paging; no page-then-filter leaks.</summary>
public sealed class ApprovalPendingService(IDialectProvider dialect, AppModel model, ApprovalRuntimeContext runtime, TimeProvider? time = null)
{
    /// <summary>Authenticate before parsing endpoint parameters. List independently rechecks in its own consistent
    /// read snapshot, so this preflight is not treated as durable authorization.</summary>
    public PlatformUser Authenticate(Caller caller) => Read(caller, scope => scope.InitiatingActor!);

    public ApprovalPendingResult List(Caller caller, int page = 1, int size = 25) => Read(caller, scope =>
    {
        if (page < 1 || size is < 1 or > 100) throw new ArgumentOutOfRangeException(nameof(page));
        var actor = scope.InitiatingActor!;
        var identity = runtime.Directory.Find(actor.Subject, scope.Connection, scope.Transaction) ?? throw new ApprovalDecisionException(ApprovalDecisionError.Unauthenticated);
        var current = new Caller(caller.Name, identity.Roles.ToHashSet(StringComparer.Ordinal));
        var query = new ApprovalPendingQuery(actor.Id, identity.Roles.ToArray(),
            model.Entities.Where(entity => Access.Allows(model, entity, StandardAction.Read, current)).ToArray(), page, size);
        var count = dialect.QueryCompiler.Compile(query with { Count = true });
        var total = scope.Connection.ExecuteScalar<long>(count.Sql, count.Parameters, scope.Transaction);
        var sql = dialect.QueryCompiler.Compile(query);
        var rows = scope.Connection.Query(sql.Sql, sql.Parameters, scope.Transaction).Cast<IDictionary<string, object?>>();
        var reader = new RecordReader(dialect, model);
        var items = rows.Select(row =>
        {
            var entity = model.FindEntity(Text(row, "entity"))!;
            var recordId = Typed(entity, Key(row, "record_key"));
            return new ApprovalPendingItem(Id(row, "assignment_id"), Id(row, "request_id"),
                Text(row, "definition"), Text(row, "entity"), KeyValues.ToJson(recordId), recordId.Text, Text(row, "step_name"),
                Utc(row["requested_at"]!), Text(row, "model_commit"),
                reader.Display(scope.Connection, scope.Transaction, entity, recordId));
        }).ToArray();
        return new ApprovalPendingResult(Array.AsReadOnly(items), total, page, size);
    });

    private T Read<T>(Caller caller, Func<SaveScope, T> read)
    {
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
