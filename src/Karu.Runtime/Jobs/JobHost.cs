using Karu.Data.Jobs;
using Quartz;

namespace Karu.Runtime.Jobs;

/// <summary>
/// The one Quartz job class (design D12): reads its job name from the <see cref="JobDataMap"/> and calls the
/// <see cref="JobDispatcher"/>. Quartz allows one running instance per <see cref="JobKey"/> (the key survives rescheduling),
/// and the <see cref="JobRunner"/> refuses a second run of a name; together a job never overlaps itself.
/// </summary>
[DisallowConcurrentExecution]
public sealed class KaruQuartzJob(JobDispatcher dispatcher) : IJob
{
    internal const string JobNameKey = "job";
    internal const string TicketKey = "ticket";

    public async ValueTask Execute(IJobExecutionContext context, CancellationToken cancellationToken)
    {
        var map = context.MergedJobDataMap;
        var name = map.GetString(JobNameKey) ?? context.JobDetail.Key.Name;
        var ticket = map.GetString(TicketKey);
        await dispatcher.Dispatch(name, context.ScheduledFireTimeUtc, ticket, cancellationToken).ConfigureAwait(false);
    }
}

/// <summary>
/// The scheduler of a host that has jobs (or escalation). <see cref="TriggerNow"/> is the test seam of group 12: it runs one job
/// at once through Quartz (so the no-overlap rules apply) and completes when that run is done.
/// </summary>
public sealed class JobHost(ISchedulerFactory factory, JobDispatcher dispatcher, JobPlan plan)
{
    /// <summary>The plan the host started with.</summary>
    public JobPlan Plan { get; } = plan;

    public JobDispatcher Dispatcher { get; } = dispatcher;

    /// <summary>The Quartz scheduler.</summary>
    public async Task<IScheduler> Scheduler(CancellationToken cancellationToken = default) => await factory.GetScheduler(cancellationToken).ConfigureAwait(false);

    /// <summary>Applies <paramref name="newPlan"/> to the running scheduler (<see cref="JobScheduleApplier.Apply"/>).</summary>
    public async Task Apply(JobPlan newPlan, TimeProvider time, CancellationToken cancellationToken = default) =>
        await JobScheduleApplier.Apply(await Scheduler(cancellationToken).ConfigureAwait(false), newPlan, Dispatcher, time, cancellationToken).ConfigureAwait(false);

    /// <summary>
    /// Test seam: fires job <paramref name="name"/> now through Quartz and returns its outcome when the run is done
    /// (<see cref="JobRunState.Skipped"/> when the job was already running). The host must be started. A run in progress delays the
    /// manual run until it finishes (no overlap).
    /// </summary>
    /// <param name="timeout">How long to wait for the run; 30 seconds when null.</param>
    /// <exception cref="ArgumentException">The job is not scheduled.</exception>
    /// <exception cref="TimeoutException">The run did not finish in time.</exception>
    public async Task<JobRunOutcome> TriggerNow(string name, TimeSpan? timeout = null, CancellationToken cancellationToken = default)
    {
        var scheduler = await Scheduler(cancellationToken).ConfigureAwait(false);
        var key = JobScheduleApplier.KeyOf(name);
        if (await scheduler.GetJobDetail(key, cancellationToken).ConfigureAwait(false) is null)
            throw new ArgumentException($"Job '{name}' is not scheduled.", nameof(name));
        var (ticket, outcome) = Dispatcher.Expect();
        try
        {
            await scheduler.TriggerJob(key, new JobDataMap { [KaruQuartzJob.TicketKey] = ticket }, cancellationToken).ConfigureAwait(false);
            return await outcome.WaitAsync(timeout ?? TimeSpan.FromSeconds(30), cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            Dispatcher.Forget(ticket);
            throw;
        }
    }
}
