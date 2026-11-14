using System.Data.Common;
using Karu.Data.Jobs;
using Karu.Data.Providers;
using Karu.Runtime.Jobs;
using Karu.Tests;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Quartz;

namespace Karu.Runtime.Tests;

/// <summary>
/// A started runtime over a temp copy of fixtures/jobs (add-jobs-and-escalation group 12): built with <c>RuntimeHost.Build(...,
/// time:)</c>, started on an ephemeral port and stopped on dispose, so its Quartz threads end with the test. Cron values of the
/// fixture jobs are rewritten per test; a job a test does not use gets <see cref="Never"/>.
/// </summary>
internal sealed class JobRuntimeHost : IAsyncDisposable
{
    /// <summary>A valid Quartz cron that never fires in a test.</summary>
    public const string Never = "0 0 0 1 1 ? 2099";

    public const string EverySecond = "* * * * * ?";
    public const string Commit = RuntimeFactory.Commit;

    private JobRuntimeHost(WebApplication app, string modelFolder, CapturingLoggerProvider logs)
    {
        App = app;
        ModelFolder = modelFolder;
        Logs = logs;
    }

    public WebApplication App { get; }
    public string ModelFolder { get; }
    public CapturingLoggerProvider Logs { get; }
    public IServiceProvider Services => App.Services;
    public JobHost Jobs => Services.GetRequiredService<JobHost>();
    public JobRunStore Runs => Services.GetRequiredService<JobRunStore>();

    /// <summary>Copies the fixture (cron of Ticker, FlakyJob and SlowJob as given; the default is <see cref="Never"/>), migrates it
    /// and returns its folder. <paramref name="prepare"/> edits the copy after the cron rewrite.</summary>
    public static string Prepare(string ticker = Never, string flaky = Never, string slow = Never, Action<string>? prepare = null, string fixture = "jobs")
    {
        var folder = TestSupport.CopyFixture(fixture, m =>
        {
            ExtensionFixture.SourcesBeforeBuild(m);
            var file = Path.Combine(m, "infra", "jobs.yaml");
            if (File.Exists(file))
            {
                var lines = File.ReadAllLines(file).ToList();
                foreach (var (job, cron) in new[] { ("Ticker", ticker), ("FlakyJob", flaky), ("SlowJob", slow) })
                {
                    var at = lines.FindIndex(l => l == $"  {job}:");
                    if (at >= 0) lines[at + 1] = $"    schedule: {{ cron: '{cron}' }}";
                }
                File.WriteAllLines(file, lines);
            }
            prepare?.Invoke(m);
        });
        TestSupport.Migrate(folder);
        return folder;
    }

    /// <summary>Builds the runtime over <paramref name="modelFolder"/> (not started).</summary>
    public static JobRuntimeHost Build(string modelFolder, TimeProvider? time = null)
    {
        var logs = new CapturingLoggerProvider();
        var app = RuntimeHost.Build(new RuntimeOptions(modelFolder), ["--environment", "Development", "--urls", "http://127.0.0.1:0"],
            logging => logging.AddProvider(logs), name => name == "KARU_MODEL_COMMIT" ? Commit : null, time);
        return new JobRuntimeHost(app, modelFolder, logs);
    }

    public static async Task<JobRuntimeHost> Start(string ticker = Never, string flaky = Never, string slow = Never, TimeProvider? time = null,
        Action<string>? prepare = null, string fixture = "jobs")
    {
        var host = Build(Prepare(ticker, flaky, slow, prepare, fixture), time);
        await host.StartAsync();
        return host;
    }

    public Task StartAsync() => App.StartAsync();

    /// <summary>Inserts active products (sku, name, price 10).</summary>
    public void AddProducts(params string[] skus)
    {
        foreach (var sku in skus)
            Sql($"INSERT INTO catalogue_product (sku, name, price, status) VALUES ('{sku}', 'Product {sku}', 10, 'Active')");
    }

    public void Sql(string sql)
    {
        using var connection = Services.GetRequiredService<ActiveDataSource>().Provider.Connections.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    public object? Scalar(string sql)
    {
        using var connection = Services.GetRequiredService<ActiveDataSource>().Provider.Connections.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        var value = command.ExecuteScalar();
        return value is DBNull ? null : value;
    }

    /// <summary>The runs of <paramref name="job"/>, oldest first.</summary>
    public IReadOnlyList<JobRun> RunsOf(string job) => [.. Runs.Runs(job).OrderBy(r => r.Id)];

    public static async Task<T> Until<T>(Func<T?> probe, string what, int seconds = 10) where T : class
    {
        var until = DateTime.UtcNow.AddSeconds(seconds);
        while (true)
        {
            if (probe() is { } found) return found;
            if (DateTime.UtcNow > until) throw new Xunit.Sdk.XunitException($"Timed out after {seconds} s waiting for {what}.");
            await Task.Delay(50);
        }
    }

    public async ValueTask DisposeAsync()
    {
        try { await App.StopAsync(); }
        finally { await App.DisposeAsync(); }
    }
}

public class JobRuntimeTests
{
    [Fact]
    public async Task Runs_on_its_schedule_through_the_normal_engines()
    {
        var host = JobRuntimeHost.Build(JobRuntimeHost.Prepare(ticker: JobRuntimeHost.EverySecond));
        await using var _ = host;
        host.AddProducts("A-1", "A-2");
        await host.StartAsync();

        var runs = await JobRuntimeHost.Until(() => host.RunsOf("Ticker").Where(r => r.Status == JobRunStore.Succeeded).ToList() is { Count: >= 2 } r ? r : null,
            "two Succeeded Ticker rows");
        Assert.All(runs, r =>
        {
            Assert.Equal(JobRunStore.Succeeded, r.Status);
            Assert.NotNull(r.FinishedAt);
            Assert.Null(r.ErrorSummary);
            Assert.Equal(JobRuntimeHost.Commit, r.ModelCommit);
            Assert.Equal(DateTimeKind.Utc, r.StartedAt.Kind);
        });
        // The job's command ran on every product (System, own transaction each).
        Assert.Equal(2L, Convert.ToInt64(host.Scalar("SELECT COUNT(*) FROM catalogue_product WHERE refreshed_at IS NOT NULL")));
        // The log line of design D12.
        await JobRuntimeHost.Until(() => host.Logs.Messages.FirstOrDefault(m => System.Text.RegularExpressions.Regex.IsMatch(m, @"^Job Ticker Succeeded in \d+ ms; run \d+$")),
            "the run log line");
        Assert.Empty(host.RunsOf("FlakyJob"));
        Assert.Empty(host.RunsOf("SlowJob"));
    }

    [Fact]
    public async Task A_job_never_overlaps_itself_and_a_fire_missed_during_a_run_is_not_run_late()
    {
        await using var host = await JobRuntimeHost.Start(slow: JobRuntimeHost.EverySecond);

        var runs = await JobRuntimeHost.Until(() => host.RunsOf("SlowJob").Where(r => r.FinishedAt is not null).ToList() is { Count: >= 2 } r ? r : null,
            "two finished SlowJob runs");
        var ordered = runs.OrderBy(r => r.StartedAt).ToList();
        for (var i = 1; i < ordered.Count; i++)
            Assert.True(ordered[i].StartedAt >= ordered[i - 1].FinishedAt, $"run {ordered[i].Id} started {ordered[i].StartedAt:O} before run {ordered[i - 1].Id} finished {ordered[i - 1].FinishedAt:O}");
        // Each run takes three seconds, a fire comes every second: no run is queued behind a running one, so in the 7 to 8 seconds
        // two runs took, there are no more than two rows.
        Assert.Equal(2, host.RunsOf("SlowJob").Count(r => r.StartedAt < ordered[1].StartedAt.AddSeconds(2)));
    }

    [Fact]
    public async Task Dispatcher_drops_a_fire_that_was_due_while_the_previous_run_was_going()
    {
        var clock = new TestClock(new DateTime(2026, 11, 13, 9, 0, 0, DateTimeKind.Utc));
        var dispatcher = new JobDispatcher(clock);
        var runs = 0;
        dispatcher.Replace(new JobPlan([new JobPlanEntry("A", "* * * * * ?", _ =>
        {
            runs++;
            clock.Advance(TimeSpan.FromSeconds(3)); // the run takes three seconds: fires due at +1 and +2 s are missed
            return Task.FromResult(new JobRunOutcome("A", JobRunState.Succeeded, 1, null, TimeSpan.Zero));
        })]));

        var first = clock.GetUtcNow();
        Assert.NotNull(await dispatcher.Dispatch("A", first, null, default));
        Assert.Null(await dispatcher.Dispatch("A", first.AddSeconds(1), null, default));
        Assert.Null(await dispatcher.Dispatch("A", first.AddSeconds(2), null, default));
        Assert.Equal(1, runs);
        // The first fire after the run ended runs again.
        Assert.NotNull(await dispatcher.Dispatch("A", first.AddSeconds(4), null, default));
        Assert.Equal(2, runs);
    }

    [Fact]
    public void Trigger_is_in_UTC_whatever_the_local_zone_of_the_clock_is()
    {
        var clock = new OffsetClock(new DateTimeOffset(2026, 11, 13, 0, 0, 0, TimeSpan.Zero), TimeSpan.FromHours(1));
        Assert.Equal(TimeSpan.FromHours(1), clock.LocalTimeZone.BaseUtcOffset);

        var trigger = (ICronTrigger)JobScheduleApplier.BuildTrigger("NightlyPremiumRefresh", "0 0 2 * * ?", clock);

        Assert.Equal(TimeZoneInfo.Utc, trigger.TimeZone);
        Assert.Equal(CronTriggerMisfireInstruction.DoNothing, trigger.MisfireInstruction);
        var next = trigger.GetFireTimeAfter(new DateTimeOffset(2026, 11, 13, 0, 0, 0, TimeSpan.Zero));
        Assert.Equal(new DateTimeOffset(2026, 11, 13, 2, 0, 0, TimeSpan.Zero), next);
    }

    [Fact]
    public async Task Failing_job_records_Failed_and_the_next_run_succeeds()
    {
        await using var host = await JobRuntimeHost.Start(flaky: JobRuntimeHost.EverySecond);

        var runs = await JobRuntimeHost.Until(() => host.RunsOf("FlakyJob").Where(r => r.FinishedAt is not null).ToList() is { Count: >= 2 } r ? r : null,
            "two finished FlakyJob runs");
        Assert.Equal(JobRunStore.Failed, runs[0].Status);
        Assert.Equal("InvalidOperationException: stock feed missing", runs[0].ErrorSummary);
        Assert.Equal(JobRunStore.Succeeded, runs[1].Status);
        Assert.Null(runs[1].ErrorSummary);
    }

    [Fact]
    public async Task TriggerNow_runs_the_job_with_the_shared_clock_and_returns_when_it_is_done()
    {
        var clock = new TestClock(new DateTime(2026, 11, 13, 9, 0, 0, DateTimeKind.Utc));
        await using var host = await JobRuntimeHost.Start(time: clock);
        host.AddProducts("C-1");

        var outcome = await host.Jobs.TriggerNow("Ticker", TimeSpan.FromSeconds(10));

        Assert.True(outcome.State == JobRunState.Succeeded, outcome.Summary);
        Assert.True(outcome.Recorded);
        var row = Assert.Single(host.RunsOf("Ticker"));
        Assert.Equal(outcome.RunId, row.Id);
        Assert.Equal(JobRunStore.Succeeded, row.Status);
        Assert.Equal(clock.UtcNow, row.StartedAt);
        Assert.Equal(clock.UtcNow, row.FinishedAt);
        // The command inside the job read the same clock ($now).
        Assert.Equal(clock.UtcNow.ToString("yyyy-MM-dd HH:mm:ss"), Convert.ToDateTime(host.Scalar("SELECT refreshed_at FROM catalogue_product")).ToString("yyyy-MM-dd HH:mm:ss"));
        Assert.Same(clock, host.Services.GetRequiredService<TimeProvider>());
        await Assert.ThrowsAsync<ArgumentException>(() => host.Jobs.TriggerNow("Nope"));
    }

    private sealed class OffsetClock(DateTimeOffset now, TimeSpan local) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
        public override TimeZoneInfo LocalTimeZone { get; } = TimeZoneInfo.CreateCustomTimeZone("test+" + local, local, "test", "test");
    }
}
