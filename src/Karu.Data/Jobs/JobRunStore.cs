using System.Data.Common;
using Karu.Data.Dialect;
using Karu.Data.Platform;
using C = Karu.Data.Platform.PlatformColumn;
using T = Karu.Data.Platform.PlatformTable;
using static Karu.Data.Approvals.ApprovalStorage;

namespace Karu.Data.Jobs;

/// <summary>One row of <c>karu_job_run</c>; times are UTC with millisecond precision.</summary>
public sealed record JobRun(long Id, string JobName, DateTime StartedAt, DateTime? FinishedAt, string Status, string? ErrorSummary, string ModelCommit);

/// <summary>Job run history (design D7). Each method opens a connection from the provider's factory and runs in its own short
/// transaction; no write gate is taken because <c>karu_job_run</c> is written by jobs only.</summary>
public sealed class JobRunStore(IDialectProvider provider)
{
    public const string Running = "Running";
    public const string Succeeded = "Succeeded";
    public const string Failed = "Failed";
    public const int MaxSummaryLength = 1000;
    /// <summary>The summary of a run found <c>Running</c> after a host stopped.</summary>
    public const string StaleSummary = "The host stopped during the run.";

    /// <summary>Inserts a <c>Running</c> row and returns its id.</summary>
    public long Start(string job, DateTime at, string modelCommit)
    {
        if (string.IsNullOrEmpty(job)) throw new ArgumentException("A job name is required.", nameof(job));
        ArgumentNullException.ThrowIfNull(modelCommit);
        return InTransaction((connection, transaction) => Insert(provider, connection, transaction, "karu_job_run", new Dictionary<string, object?>
        {
            ["job_name"] = job, ["started_at"] = Timestamp(provider, at), ["status"] = Running, ["model_commit"] = modelCommit
        }));
    }

    /// <summary>Finishes a Running row as <c>Succeeded</c> (no summary) or <c>Failed</c> (summary of at most 1000 characters, cut by the caller).
    /// Throws <see cref="ArgumentException"/> for any other status or an over-long or misplaced summary and
    /// <see cref="InvalidOperationException"/> when the row is not Running.</summary>
    public void Finish(long id, string status, DateTime at, string? summary)
    {
        if (status is not (Succeeded or Failed)) throw new ArgumentException("A run finishes as Succeeded or Failed.", nameof(status));
        if (status == Succeeded && summary is not null) throw new ArgumentException("A succeeded run has no error summary.", nameof(summary));
        if (summary is { Length: > MaxSummaryLength }) throw new ArgumentException($"The error summary is at most {MaxSummaryLength} characters.", nameof(summary));
        var changed = InTransaction((connection, transaction) => Update(provider, connection, transaction, new PlatformUpdate(T.JobRun,
            new Dictionary<C, object?> { [C.Status] = status, [C.FinishedAt] = Timestamp(provider, at), [C.ErrorSummary] = summary },
            [(C.Id, id), (C.Status, Running)])));
        if (changed != 1) throw new InvalidOperationException($"Job run {id} is not running.");
    }

    /// <summary>Marks every <c>Running</c> row <c>Failed</c> with <see cref="StaleSummary"/> and returns how many changed.</summary>
    public int FailStale(DateTime at) => InTransaction((connection, transaction) => Update(provider, connection, transaction, new PlatformUpdate(T.JobRun,
        new Dictionary<C, object?> { [C.Status] = Failed, [C.FinishedAt] = Timestamp(provider, at), [C.ErrorSummary] = StaleSummary },
        [(C.Status, Running)])));

    /// <summary>The runs of a job, newest first (start time, then id).</summary>
    public IReadOnlyList<JobRun> Runs(string job)
    {
        using var connection = provider.Connections.Open();
        using var transaction = provider.BeginReadTransaction(connection);
        var rows = Read(provider, connection, transaction, new PlatformQuery(T.JobRun, PlatformSchema.ColumnsFor(T.JobRun),
            C.JobName, job, [(C.StartedAt, true), (C.Id, true)]));
        return Array.AsReadOnly(rows.Select(row => new JobRun(Id(row), Text(row, "job_name"), Utc(row["started_at"]!), OptionalTime(row, "finished_at"),
            Text(row, "status"), row["error_summary"] as string, Text(row, "model_commit"))).ToArray());
    }

    private TResult InTransaction<TResult>(Func<DbConnection, DbTransaction, TResult> work)
    {
        using var connection = provider.Connections.Open();
        using var transaction = connection.BeginTransaction();
        try
        {
            var result = work(connection, transaction);
            transaction.Commit();
            return result;
        }
        catch
        {
            transaction.Rollback();
            throw;
        }
    }
}
