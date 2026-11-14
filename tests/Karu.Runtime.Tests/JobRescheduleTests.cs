using Karu.Data.Jobs;
using Karu.Runtime.Jobs;
using Microsoft.Extensions.DependencyInjection;
using Quartz;

namespace Karu.Runtime.Tests;

/// <summary>Scheduled-jobs "One job set applied by rescheduling", against a running scheduler: <see cref="JobHost.Apply"/> with plans
/// whose bodies the test controls (the fixture jobs are set to never fire).</summary>
public class JobRescheduleTests
{
    private const string EveryTwoSeconds = "0/2 * * * * ?";

    /// <summary>A job body that counts its starts, notes overlap and, when <see cref="Gate"/> is set, waits for it.</summary>
    private sealed class Probe(string name)
    {
        private int _running;
        private int _started;
        public TaskCompletionSource? Gate { get; set; }
        public int Started => Volatile.Read(ref _started);
        public int MaxConcurrent { get; private set; }
        public List<DateTime> Starts { get; } = [];

        public JobPlanEntry Entry(string cron) => new(name, cron, async ct =>
        {
            var now = Interlocked.Increment(ref _running);
            lock (Starts) { MaxConcurrent = Math.Max(MaxConcurrent, now); Starts.Add(DateTime.UtcNow); }
            Interlocked.Increment(ref _started);
            try
            {
                if (Gate is { } gate) await gate.Task.WaitAsync(ct);
                return new JobRunOutcome(name, JobRunState.Succeeded, 0, null, TimeSpan.Zero);
            }
            finally { Interlocked.Decrement(ref _running); }
        });
    }

    [Fact]
    public async Task Changed_schedule_keeps_the_job_and_a_run_in_progress_and_adds_the_new_job()
    {
        await using var host = await JobRuntimeHost.Start();
        var time = host.Services.GetRequiredService<TimeProvider>();
        var a = new Probe("JobA") { Gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously) };
        var b = new Probe("JobB");
        await host.Jobs.Apply(new JobPlan([a.Entry(JobRuntimeHost.EverySecond)]), time);
        await JobRuntimeHost.Until(() => a.Started >= 1 ? a : null, "the first run of A");

        // A's run is in progress (its gate is closed) when the new set arrives: A every two seconds, B added.
        await host.Jobs.Apply(new JobPlan([a.Entry(EveryTwoSeconds), b.Entry(JobRuntimeHost.EverySecond)]), time);

        var scheduler = await host.Jobs.Scheduler();
        var trigger = Assert.IsAssignableFrom<ICronTrigger>(await scheduler.GetTrigger(JobScheduleApplier.TriggerKeyOf("JobA")));
        Assert.Equal(EveryTwoSeconds, trigger.CronExpressionString);
        Assert.Equal(TimeZoneInfo.Utc, trigger.TimeZone);
        Assert.NotNull(await scheduler.GetJobDetail(JobScheduleApplier.KeyOf("JobA")));

        // B fires (the scheduler works) while A's run is still the only one of A: no second run started.
        await JobRuntimeHost.Until(() => b.Started >= 2 ? b : null, "two runs of B");
        Assert.Equal(1, a.Started);
        Assert.Equal(1, a.MaxConcurrent);

        a.Gate.SetResult(); // the run in progress finishes
        await JobRuntimeHost.Until(() => a.Started >= 3 ? a : null, "two more runs of A", seconds: 10);
        Assert.Equal(1, a.MaxConcurrent);
        // Every two seconds: later runs start on even seconds, so their gap is at least a second even allowing for jitter.
        lock (a.Starts) Assert.True((a.Starts[^1] - a.Starts[^2]).TotalSeconds >= 1.5, string.Join(", ", a.Starts.Select(s => s.ToString("HH:mm:ss.fff"))));
    }

    [Fact]
    public async Task Removed_job_has_no_later_run()
    {
        await using var host = await JobRuntimeHost.Start();
        var time = host.Services.GetRequiredService<TimeProvider>();
        var a = new Probe("JobA");
        var b = new Probe("JobB");
        await host.Jobs.Apply(new JobPlan([a.Entry(JobRuntimeHost.EverySecond)]), time);
        await JobRuntimeHost.Until(() => a.Started >= 1 ? a : null, "a run of A");

        await host.Jobs.Apply(new JobPlan([b.Entry(JobRuntimeHost.EverySecond)]), time);
        var scheduler = await host.Jobs.Scheduler();
        Assert.Null(await scheduler.GetJobDetail(JobScheduleApplier.KeyOf("JobA")));
        Assert.False(host.Jobs.Dispatcher.Has("JobA"));
        var keys = await scheduler.GetJobKeys(GroupMatcher<JobKey>.GroupEquals(JobScheduleApplier.Group));
        Assert.Equal(["JobB"], keys.Select(k => k.Name));
        var seen = a.Started;

        await JobRuntimeHost.Until(() => b.Started >= 2 ? b : null, "two runs of B"); // at least a second of schedule after the removal
        Assert.Equal(seen, a.Started);
        await Assert.ThrowsAsync<ArgumentException>(() => host.Jobs.TriggerNow("JobA"));
    }

    [Fact]
    public async Task Same_set_applied_twice_changes_nothing()
    {
        await using var host = await JobRuntimeHost.Start();
        var time = host.Services.GetRequiredService<TimeProvider>();
        var a = new Probe("JobA");
        var plan = new JobPlan([a.Entry(JobRuntimeHost.EverySecond)]);
        await host.Jobs.Apply(plan, time);
        var scheduler = await host.Jobs.Scheduler();
        var first = await scheduler.GetTrigger(JobScheduleApplier.TriggerKeyOf("JobA"));

        await host.Jobs.Apply(plan, time);

        var second = await scheduler.GetTrigger(JobScheduleApplier.TriggerKeyOf("JobA"));
        Assert.Equal(first!.StartTimeUtc, second!.StartTimeUtc);
    }
}
