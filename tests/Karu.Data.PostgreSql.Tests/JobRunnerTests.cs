using Karu.Data.Jobs;
using Karu.Extensions.Sdk;
using Xunit;

namespace Karu.Data.PostgreSql.Tests;

/// <summary>Scheduled jobs "Job run history" and the runner of design D8 (group 8, task 8.4). The PostgreSQL project holds a
/// copy of these tests; keep the two in step.</summary>
public sealed class JobRunnerTests
{
    static readonly DateTime T0 = new(2026, 11, 13, 2, 0, 0, DateTimeKind.Utc);

    [PostgresFact]
    public async Task A_failing_job_records_Failed_and_the_next_run_Succeeded_with_the_test_clock()
    {
        using var f = new JobFixture();
        var runner = f.Runner();
        var first = await runner.RunAsync("NightlyRefresh", _ => { f.Clock.Advance(TimeSpan.FromSeconds(2)); throw new InvalidOperationException("stock feed missing"); });
        f.Clock.Advance(TimeSpan.FromHours(24));
        var second = await runner.RunAsync("NightlyRefresh", _ => { f.Clock.Advance(TimeSpan.FromSeconds(3)); return Task.CompletedTask; });

        Assert.Equal([JobRunState.Failed, JobRunState.Succeeded], [first.State, second.State]);
        Assert.Equal("InvalidOperationException: stock feed missing", first.Summary);
        Assert.Null(second.Summary);
        var runs = f.Store.Runs("NightlyRefresh");
        Assert.Equal([second.RunId, first.RunId], runs.Select(r => r.Id));
        Assert.Equal(new JobRun(first.RunId, "NightlyRefresh", T0, T0.AddSeconds(2), "Failed", "InvalidOperationException: stock feed missing", JobFixture.Commit), runs[1]);
        Assert.Equal(new JobRun(second.RunId, "NightlyRefresh", T0.AddSeconds(2).AddHours(24), T0.AddSeconds(5).AddHours(24), "Succeeded", null, JobFixture.Commit), runs[0]);
    }

    [PostgresFact]
    public async Task The_summary_is_cut_to_1000_characters_and_an_AggregateException_is_unwrapped()
    {
        using var f = new JobFixture();
        var runner = f.Runner();
        var long1 = await runner.RunAsync("Long", _ => throw new InvalidOperationException(new string('x', 5000)));
        Assert.Equal(1000, long1.Summary!.Length);
        Assert.StartsWith("InvalidOperationException: xxx", long1.Summary);
        Assert.Equal(long1.Summary, f.Store.Runs("Long").Single().ErrorSummary);

        var nested = new AggregateException(new AggregateException(new TimeoutException("feed timed out"), new InvalidOperationException("second")), new Exception("other"));
        Assert.Equal("TimeoutException: feed timed out", JobRunner.Summary(nested));
        var run = await runner.RunAsync("Agg", _ => throw nested);
        Assert.Equal("TimeoutException: feed timed out", run.Summary);
        Assert.Equal("Exception: x", JobRunner.Summary(new Exception("x")));
        Assert.Equal("AggregateException: ", JobRunner.Summary(new AggregateException()).Substring(0, 20));
    }

    [PostgresFact]
    public async Task A_busy_job_is_skipped_without_a_row_and_other_jobs_and_later_runs_are_not()
    {
        using var f = new JobFixture();
        var log = new List<string>();
        var runner = f.Runner(log.Add);
        var started = new TaskCompletionSource();
        var release = new TaskCompletionSource();
        var running = runner.RunAsync("Slow", async _ => { started.SetResult(); await release.Task; });
        await started.Task;

        var skipped = await runner.RunAsync("Slow", _ => throw new InvalidOperationException("must not run"));
        Assert.Equal(JobRunState.Skipped, skipped.State);
        Assert.False(skipped.Recorded);
        Assert.Equal(["Job Slow skipped: its previous run is still going."], log);
        var other = await runner.RunAsync("Other", _ => Task.CompletedTask);
        Assert.Equal(JobRunState.Succeeded, other.State);
        Assert.Equal("Running", Assert.Single(f.Store.Runs("Slow")).Status);

        release.SetResult();
        Assert.Equal(JobRunState.Succeeded, (await running).State);
        Assert.Equal(JobRunState.Succeeded, (await runner.RunAsync("Slow", _ => Task.CompletedTask)).State);
        Assert.Equal(["Succeeded", "Succeeded"], f.Store.Runs("Slow").Select(r => r.Status));
    }

    [PostgresFact]
    public async Task Without_recordAlways_a_quiet_run_writes_no_row_and_a_recording_or_failing_run_does_with_its_start_time()
    {
        using var f = new JobFixture();
        var runner = f.Runner();

        var quiet = await runner.RunAsync("Quiet", _ => { f.Clock.Advance(TimeSpan.FromSeconds(1)); return Task.CompletedTask; }, recordAlways: false);
        Assert.Equal((JobRunState.Succeeded, false, 0L), (quiet.State, quiet.Recorded, quiet.RunId));
        Assert.Empty(f.Store.Runs("Quiet"));

        var recorded = await runner.RunAsync("Quiet", scope =>
        {
            Assert.False(scope.IsRecorded);
            f.Clock.Advance(TimeSpan.FromSeconds(2));
            var id = scope.Record();
            Assert.Equal(id, scope.Record()); // once
            Assert.Equal("Running", f.Store.Runs("Quiet").Single().Status);
            f.Clock.Advance(TimeSpan.FromSeconds(1));
            return Task.CompletedTask;
        }, recordAlways: false);
        var row = Assert.Single(f.Store.Runs("Quiet"));
        Assert.Equal(new JobRun(recorded.RunId, "Quiet", T0.AddSeconds(1), T0.AddSeconds(4), "Succeeded", null, JobFixture.Commit), row);

        f.Clock.Advance(TimeSpan.FromMinutes(1));
        var failedAt = f.Clock.UtcNow;
        var failed = await runner.RunAsync("Quiet", _ => { f.Clock.Advance(TimeSpan.FromSeconds(5)); throw new InvalidOperationException("late failure"); }, recordAlways: false);
        Assert.Equal((JobRunState.Failed, true), (failed.State, failed.Recorded));
        var failedRow = f.Store.Runs("Quiet").Single(r => r.Id == failed.RunId);
        Assert.Equal(("Failed", "InvalidOperationException: late failure", failedAt, failedAt.AddSeconds(5)), (failedRow.Status, failedRow.ErrorSummary, failedRow.StartedAt, failedRow.FinishedAt));
        Assert.Equal(2, f.Store.Runs("Quiet").Count);
    }

    [PostgresFact]
    public async Task FailStale_fails_the_rows_a_stopped_host_left_Running()
    {
        using var f = new JobFixture();
        var stale = f.Store.Start("Old", T0.AddHours(-1), JobFixture.Commit);
        var done = f.Store.Start("Done", T0.AddHours(-1), JobFixture.Commit);
        f.Store.Finish(done, "Succeeded", T0.AddMinutes(-59), null);

        Assert.Equal(1, f.Runner().FailStale());
        var row = f.Store.Runs("Old").Single();
        Assert.Equal((stale, "Failed", JobRunStore.StaleSummary, (DateTime?)T0), (row.Id, row.Status, row.ErrorSummary, row.FinishedAt));
        Assert.Equal("Succeeded", f.Store.Runs("Done").Single().Status);
        Assert.Equal(0, f.Runner().FailStale());
        await Task.CompletedTask;
    }

    [PostgresFact]
    public async Task A_job_that_runs_an_unlisted_command_is_Failed_with_the_contract_message_and_changes_nothing()
    {
        using var f = new JobFixture();
        var id = f.Seed("A-1", "Lamp", status: "Draft");
        var audit = f.Count("karu_audit_entry");
        var outcome = await f.Runner().RunAsync("NightlyRefresh", scope =>
        {
            var context = f.Context(runId: scope.RunId);
            context.Run("Catalogue.Finish", id, new Dictionary<string, object?> { ["reason"] = "go" });
            return Task.CompletedTask;
        });
        Assert.Equal(JobRunState.Failed, outcome.State);
        Assert.Equal("JobUsageException: RefreshFlags may not run Catalogue.Finish; its contract lists the commands Catalogue.Refresh, Catalogue.SetStock.", outcome.Summary);
        Assert.Equal("Failed", f.Store.Runs("NightlyRefresh").Single().Status);
        Assert.Equal("Draft", f.Business(id).Status);
        Assert.Equal(audit, f.Count("karu_audit_entry"));
    }

    [PostgresFact]
    public async Task A_refused_command_is_a_result_not_a_failure_and_the_run_Succeeds()
    {
        using var f = new JobFixture();
        var good = f.Seed("A-1", "Lamp");
        var blocked = f.Seed("A-2", "Blocked");
        var refused = 0;
        var outcome = await f.Runner().RunAsync("NightlyRefresh", scope =>
        {
            var context = f.Context(runId: scope.RunId, token: scope.CancellationToken);
            foreach (var row in context.Query("Catalogue.ActiveProducts").Rows)
                if (!context.Run("Catalogue.Refresh", row.Id).Ok) refused++;
            return Task.CompletedTask;
        });
        Assert.Equal((JobRunState.Succeeded, 1), (outcome.State, refused));
        Assert.Equal("Succeeded", f.Store.Runs("NightlyRefresh").Single().Status);
        Assert.NotNull(f.Business(good).RefreshedAt);
        Assert.Null(f.Business(blocked).RefreshedAt);
    }

    [PostgresFact]
    public async Task Cancellation_fails_the_run_instead_of_throwing()
    {
        using var f = new JobFixture();
        using var cts = new CancellationTokenSource();
        var outcome = await f.Runner().RunAsync("Stopper", scope =>
        {
            cts.Cancel();
            scope.CancellationToken.ThrowIfCancellationRequested();
            return Task.CompletedTask;
        }, cts.Token);
        Assert.Equal(JobRunState.Failed, outcome.State);
        Assert.StartsWith("OperationCanceledException:", outcome.Summary);
        Assert.Equal("Failed", f.Store.Runs("Stopper").Single().Status);
    }
}
