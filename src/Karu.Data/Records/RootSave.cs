using System.Data.Common;
using Karu.Data.Approvals;
using Karu.Data.Dialect;
using Karu.Metamodel;

namespace Karu.Data.Records;

/// <summary>One root write owner for public record/command operations. The optional runtime context selects the
/// provider gate; nested pipeline work never enters here. Finish runs only after rollback/commit and outside storage
/// error translation, so a post-commit read-back failure never falsely claims the write was rolled back.</summary>
internal static class RootSave
{
    public static T Execute<T>(IDialectProvider dialect, SavePipeline pipeline, ApprovalRuntimeContext? approvals,
        Caller caller, Func<SaveScope, WriteOutcome> write, Func<DbConnection, WriteOutcome, T> finish,
        Action<DbConnection>? beforeGate = null, Action<DbConnection, DbTransaction>? afterGate = null)
    {
        DbConnection? connection = null;
        try
        {
            WriteOutcome outcome;
            try
            {
                connection = dialect.Connections.Open();
                beforeGate?.Invoke(connection);
                using var transaction = approvals is null && !pipeline.Model.Contracts.Any(c => c.Data is not null)
                    ? connection.BeginTransaction() : dialect.BeginWriteTransaction(connection, ApprovalRuntimeContext.GateTimeout);
                afterGate?.Invoke(connection, transaction);
                var scope = approvals?.Scope(connection, transaction, caller, pipeline)
                    ?? new SaveScope(connection, transaction, caller, pipeline);
                outcome = write(scope);
                if (scope.Request.DataFailure is { } dataFailure)
                    outcome = WriteOutcome.Failed(WriteStatus.Invalid, [new FieldError(null, "handler", dataFailure)]);
                if (outcome.IsOk)
                {
                    transaction.Commit();
                    approvals?.Signal?.Wake(); // add-notifications D7: only after a successful commit
                }
                else transaction.Rollback();
            }
            catch (DbException error) when (approvals is not null)
            {
                // The using scope has unwound and rolled back first. Never inspect an aborted transaction.
                throw new ApprovalFailedException(error);
            }
            return finish(connection, outcome);
        }
        finally { connection?.Dispose(); }
    }
}
