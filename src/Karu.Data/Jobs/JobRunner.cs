using System.Collections.Concurrent;

namespace Karu.Data.Jobs;

/// <summary>How a run ended.</summary>
public enum JobRunState
{
    /// <summary>The body returned.</summary>
    Succeeded,
    /// <summary>The body threw (or the run was cancelled); <see cref="JobRunOutcome.Summary"/> says why.</summary>
    Failed,
    /// <summary>The job's previous run was still going; nothing ran and no row was written.</summary>
    Skipped,
}

/// <summary>The result of <see cref="JobRunner.RunAsync"/>. <see cref="RunId"/> is the <c>karu_job_run</c> id, 0 when no row
/// was written (skipped, or a quiet run of <c>recordAlways: false</c>).</summary>
public sealed record JobRunOutcome(string Job, JobRunState State, long RunId, string? Summary, TimeSpan Elapsed)
{
    /// <summary>True when a <c>karu_job_run</c> row was written.</summary>
    public bool Recorded => RunId != 0;
}

/// <summary>What a job body sees of its run: the job name, the run id and, for <c>recordAlways: false</c> runs,
/// <see cref="Record"/>.</summary>
public sealed class JobRunScope
{
    private readonly Func<long> _record;
    private long _runId;

    internal JobRunScope(string job, DateTime startedAt, long runId, Func<long>? record, CancellationToken cancellationToken)
    {
        Job = job;
        StartedAt = startedAt;
        _runId = runId;
        _record = record ?? (() => _runId);
        CancellationToken = cancellationToken;
    }

    public string Job { get; }
    /// <summary>When the run began (UTC), also the start time of the row a later <see cref="Record"/> writes.</summary>
    public DateTime StartedAt { get; }
    public CancellationToken CancellationToken { get; }
    /// <summary>The row's id; 0 while no row exists (only before <see cref="Record"/> in a <c>recordAlways: false</c> run).</summary>
    public long RunId => _runId;
    /// <summary>True when a row exists for this run.</summary>
    public bool IsRecorded => _runId != 0;

    /// <summary>Makes sure a <c>Running</c> row exists (written once, with <see cref="StartedAt"/>) and returns its id. A run
    /// that does not call it, and does not throw, leaves no row in <c>recordAlways: false</c> mode.</summary>
    public long Record() => _runId = _runId != 0 ? _runId : _record();
}

/// <summary>
/// Runs job bodies and keeps their history in <c>karu_job_run</c> (scheduled-jobs "Job run history", design D1.15/D1.16/D8).
/// One instance per host: it holds the per-job-name "no overlap" semaphores. A failing body is recorded and never thrown.
/// </summary>
/// <param name="store">The run history store.</param>
/// <param name="modelCommit">The running model commit, stored with each row.</param>
/// <param name="time">The platform clock; <see cref="TimeProvider.System"/> when null.</param>
/// <param name="log">Receives one line when a fire is skipped because the job is busy; null logs nothing.</param>
public sealed class JobRunner(JobRunStore store, string modelCommit, TimeProvider? time = null, Action<string>? log = null)
{
    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _busy = new(StringComparer.Ordinal);

    /// <summary>Runs <paramref name="body"/> as job <paramref name="job"/>. When the job is already running, returns
    /// <see cref="JobRunState.Skipped"/> at once: nothing runs and no row is written (the line
    /// <c>Job {job} skipped: its previous run is still going.</c> is logged). Otherwise a <c>Running</c> row is written,
    /// the body runs, and the row becomes <c>Succeeded</c> or <c>Failed</c> with <see cref="Summary"/>; an exception of the body
    /// (including cancellation) is returned as <see cref="JobRunState.Failed"/>, never thrown. With
    /// <paramref name="recordAlways"/> false a row is written only when the body calls <see cref="JobRunScope.Record"/> or
    /// throws, with the time the run began.</summary>
    public async Task<JobRunOutcome> RunAsync(string job, Func<JobRunScope, Task> body, CancellationToken cancellationToken = default, bool recordAlways = true)
    {
        ArgumentException.ThrowIfNullOrEmpty(job);
        ArgumentNullException.ThrowIfNull(body);
        var gate = _busy.GetOrAdd(job, _ => new SemaphoreSlim(1, 1));
        if (!gate.Wait(0))
        {
            log?.Invoke($"Job {job} skipped: its previous run is still going.");
            return new JobRunOutcome(job, JobRunState.Skipped, 0, null, TimeSpan.Zero);
        }
        try
        {
            var started = Now();
            var stopwatch = _time.GetTimestamp();
            long id = recordAlways ? store.Start(job, started, modelCommit) : 0;
            var scope = new JobRunScope(job, started, id, recordAlways ? null : () => store.Start(job, started, modelCommit), cancellationToken);
            try
            {
                await body(scope).ConfigureAwait(false);
            }
            catch (Exception error)
            {
                var summary = Summary(error);
                var failedId = scope.Record();
                store.Finish(failedId, JobRunStore.Failed, Now(), summary);
                return new JobRunOutcome(job, JobRunState.Failed, failedId, summary, _time.GetElapsedTime(stopwatch));
            }
            if (scope.IsRecorded) store.Finish(scope.RunId, JobRunStore.Succeeded, Now(), null);
            return new JobRunOutcome(job, JobRunState.Succeeded, scope.RunId, null, _time.GetElapsedTime(stopwatch));
        }
        finally { gate.Release(); }
    }

    /// <summary>Fails every row left <c>Running</c> by a stopped host (<see cref="JobRunStore.StaleSummary"/>) and returns
    /// how many; call it once at startup, before the scheduler starts.</summary>
    public int FailStale() => store.FailStale(Now());

    /// <summary>The error summary of a run (design D1.15): the innermost first member of nested
    /// <see cref="AggregateException"/>s, as <c>&lt;ExceptionType&gt;: &lt;message&gt;</c>, cut to
    /// <see cref="JobRunStore.MaxSummaryLength"/> characters.</summary>
    public static string Summary(Exception error)
    {
        ArgumentNullException.ThrowIfNull(error);
        var e = error;
        while (e is AggregateException a && a.InnerExceptions.Count > 0) e = a.InnerExceptions[0];
        var text = $"{e.GetType().Name}: {e.Message}";
        return text.Length > JobRunStore.MaxSummaryLength ? text[..JobRunStore.MaxSummaryLength] : text;
    }

    private DateTime Now() => _time.GetUtcNow().UtcDateTime;
}
