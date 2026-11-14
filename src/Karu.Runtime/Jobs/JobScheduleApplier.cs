using Quartz;

namespace Karu.Runtime.Jobs;

/// <summary>
/// The one reschedule operation (design D1.1, D12): makes a running scheduler hold exactly a <see cref="JobPlan"/>. Jobs no
/// longer declared are removed, new ones added, and a job whose cron changed gets a new trigger under the same
/// <see cref="JobKey"/>, so a run in progress finishes and the job still never overlaps itself. Startup uses it; the Development
/// hot reload will call it later.
/// </summary>
public static class JobScheduleApplier
{
    /// <summary>The Quartz group of every job of the host.</summary>
    public const string Group = "karu";

    public static JobKey KeyOf(string name) => new(name, Group);

    public static TriggerKey TriggerKeyOf(string name) => new(name, Group);

    /// <summary>The trigger of a job: cron in UTC whatever the host's local zone, misfire instruction "do nothing" (a fire missed
    /// while the host or the job was busy is not run late), start time from <paramref name="time"/>.</summary>
    public static ITrigger BuildTrigger(string name, string cron, TimeProvider time) =>
        TriggerBuilder.Create(time)
            .WithIdentity(TriggerKeyOf(name))
            .ForJob(KeyOf(name))
            .WithSchedule(CronScheduleBuilder.Create(cron).InTimeZone(TimeZoneInfo.Utc).WithMisfireInstruction(CronTriggerMisfireInstruction.DoNothing))
            .Build();

    /// <summary>Applies <paramref name="plan"/>: the dispatcher takes the new bodies, then the scheduler's jobs and triggers follow.</summary>
    public static async Task Apply(IScheduler scheduler, JobPlan plan, JobDispatcher dispatcher, TimeProvider time, CancellationToken cancellationToken = default)
    {
        dispatcher.Replace(plan);
        var wanted = plan.Entries.ToDictionary(e => e.Name, StringComparer.Ordinal);

        var existing = await scheduler.GetJobKeys(GroupMatcher<JobKey>.GroupEquals(Group), cancellationToken).ConfigureAwait(false);
        foreach (var key in existing.Where(k => !wanted.ContainsKey(k.Name)))
            await scheduler.DeleteJob(key, cancellationToken).ConfigureAwait(false);

        foreach (var entry in plan.Entries)
        {
            var key = KeyOf(entry.Name);
            var trigger = BuildTrigger(entry.Name, entry.Cron, time);
            if (await scheduler.GetJobDetail(key, cancellationToken).ConfigureAwait(false) is null)
            {
                var job = JobBuilder.Create<KaruQuartzJob>().WithIdentity(key).UsingJobData(KaruQuartzJob.JobNameKey, entry.Name).Build();
                await scheduler.ScheduleJob(job, trigger, cancellationToken: cancellationToken).ConfigureAwait(false);
                continue;
            }
            var current = await scheduler.GetTrigger(TriggerKeyOf(entry.Name), cancellationToken).ConfigureAwait(false);
            if (current is null)
                await scheduler.ScheduleJob(trigger, cancellationToken: cancellationToken).ConfigureAwait(false);
            else if (current is not ICronTrigger cron || cron.CronExpressionString != entry.Cron)
                await scheduler.RescheduleJob(current.Key, trigger, cancellationToken).ConfigureAwait(false);
        }
    }
}
