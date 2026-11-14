using Karu.Data.Approvals;
using Karu.Data.Commands;
using Karu.Data.Jobs;
using Karu.Data.Providers;
using Karu.Data.Records;
using Karu.Extensions.Sdk;
using Karu.Metamodel;
using Karu.Metamodel.Infra;
using Karu.Model.Extensions;
using Karu.Runtime.Jobs;
using Quartz;

namespace Karu.Runtime;

/// <summary>
/// Startup of scheduled jobs and approval escalation (add-jobs-and-escalation design D12): a Quartz scheduler on the shared clock, the
/// job runner with its history, and one bootstrap that fails stale <c>Running</c> rows and then applies the job plan. Nothing is
/// registered for a model that declares no job and no escalating step.
/// </summary>
internal static class JobStartup
{
    /// <summary>The log line of every finished run (design D12).</summary>
    public const string RunLogTemplate = "Job {Job} {Outcome} in {Elapsed} ms; run {RunId}";

    /// <summary>True when the model has a job or an approval step with <c>escalate</c>.</summary>
    public static bool Needed(AppModel model, JobBindingDef jobs) => jobs.Jobs.Count > 0 || model.Approvals.Any(a => a.Escalates);

    public static void Configure(WebApplicationBuilder builder, AppModel model, JobBindingDef jobs, ExtensionLoadResult extensions,
        string modelCommit, TimeProvider time)
    {
        if (!Needed(model, jobs)) return;
        var escalates = model.Approvals.Any(a => a.Escalates);
        var services = builder.Services;

        services.AddSingleton(sp => new JobRunStore(sp.GetRequiredService<ActiveDataSource>().Provider));
        services.AddSingleton(sp =>
        {
            var logger = sp.GetRequiredService<ILoggerFactory>().CreateLogger(ApiEndpoints.LogCategory);
            return new JobRunner(sp.GetRequiredService<JobRunStore>(), modelCommit, time, message => logger.LogInformation("{Message}", message));
        });
        if (escalates)
        {
            // One instance for the host's lifetime: it remembers which overdue steps it already warned about.
            services.AddSingleton(sp =>
            {
                var logger = sp.GetRequiredService<ILoggerFactory>().CreateLogger(ApiEndpoints.LogCategory);
                return new ApprovalEscalationService(sp.GetRequiredService<ActiveDataSource>().Provider, model,
                    sp.GetRequiredService<ApprovalRuntimeContext>(), sp.GetRequiredService<Karu.Extensions.InProcessInvoker>(), time,
                    message => logger.LogWarning("{Warning}", message));
            });
        }
        services.AddSingleton(new JobDispatcher(time));
        services.AddSingleton(sp => BuildPlan(sp, model, jobs, extensions, escalates, time));
        services.AddSingleton(sp => new JobHost(sp.GetRequiredService<ISchedulerFactory>(), sp.GetRequiredService<JobDispatcher>(), sp.GetRequiredService<JobPlan>()));

        services.AddQuartz(q => q.UseTimeProvider(time));
        // Registered before the Quartz service, so stale rows are failed and the plan applied before the scheduler's first fire.
        services.AddHostedService(sp => new JobBootstrap(sp.GetRequiredService<JobHost>(), sp.GetRequiredService<JobRunner>(), time,
            sp.GetRequiredService<ILoggerFactory>().CreateLogger(ApiEndpoints.LogCategory)));
        services.AddQuartzHostedService(o => o.WaitForJobsToComplete = true);
    }

    private static JobPlan BuildPlan(IServiceProvider sp, AppModel model, JobBindingDef jobs, ExtensionLoadResult extensions, bool escalates, TimeProvider time)
    {
        var runner = sp.GetRequiredService<JobRunner>();
        var logger = sp.GetRequiredService<ILoggerFactory>().CreateLogger(ApiEndpoints.LogCategory);
        var entries = new List<JobPlanEntry>();

        foreach (var job in jobs.Jobs)
        {
            var contract = jobs.FindContract(job.Contract) ?? throw new InvalidOperationException($"Job {job.Name} names the unknown contract {job.Contract}.");
            if (!extensions.Jobs.TryGetValue(job.Contract, out var bound))
                throw new InvalidOperationException($"No class is bound to job contract {job.Contract}.");
            var type = bound.Type;
            entries.Add(new JobPlanEntry(job.Name, job.Cron, async ct =>
            {
                var outcome = await runner.RunAsync(job.Name, async scope =>
                {
                    // A new instance per run: a job keeps no state between runs. Both services carry the approval runtime
                    // context (audit and notifications on) and the shared clock.
                    var instance = (ScheduledJob)Activator.CreateInstance(type)!;
                    var context = new PlatformJobContext(job, contract, model, sp.GetRequiredService<RecordService>(),
                        sp.GetRequiredService<CommandService>(), scope.RunId, time, scope.CancellationToken);
                    await instance.Run(context).ConfigureAwait(false);
                }, ct).ConfigureAwait(false);
                Log(logger, outcome);
                return outcome;
            }));
        }

        if (escalates)
        {
            var service = sp.GetRequiredService<ApprovalEscalationService>();
            entries.Add(new JobPlanEntry(JobBindingDef.EscalationJob, JobBindingDef.EscalationCron, async ct =>
            {
                var outcome = await runner.RunAsync(JobBindingDef.EscalationJob, scope =>
                {
                    var run = service.EscalateDue();
                    if (run.HasWork) scope.Record();
                    run.ThrowIfFailed();
                    return Task.CompletedTask;
                }, ct, recordAlways: false).ConfigureAwait(false);
                Log(logger, outcome);
                return outcome;
            }));
        }
        return new JobPlan(entries);
    }

    /// <summary>One line per finished run; a quiet escalation run (no row) only at Debug, a failure as a warning. A skipped fire was
    /// already logged by the runner.</summary>
    private static void Log(ILogger logger, JobRunOutcome outcome)
    {
        if (outcome.State == JobRunState.Skipped) return;
        var level = outcome.State == JobRunState.Failed ? LogLevel.Warning : outcome.Recorded ? LogLevel.Information : LogLevel.Debug;
        logger.Log(level, RunLogTemplate, outcome.Job, outcome.State, (long)Math.Round(outcome.Elapsed.TotalMilliseconds), outcome.RunId);
    }
}

/// <summary>Fails the rows an earlier host left <c>Running</c>, then applies the job plan (design D1.15, D12).</summary>
internal sealed class JobBootstrap(JobHost host, JobRunner runner, TimeProvider time, ILogger logger) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        var stale = runner.FailStale();
        if (stale > 0) logger.LogWarning("{Count} job run(s) left Running by a stopped host were marked Failed.", stale);
        await host.Apply(host.Plan, time, cancellationToken).ConfigureAwait(false);
        // Task 16.2: the startup log names every scheduled job, its cron and its next fire time.
        var scheduler = await host.Scheduler(cancellationToken).ConfigureAwait(false);
        foreach (var entry in host.Plan.Entries)
        {
            var trigger = await scheduler.GetTrigger(JobScheduleApplier.TriggerKeyOf(entry.Name), cancellationToken).ConfigureAwait(false);
            logger.LogInformation(ScheduledLogTemplate, entry.Name, entry.Cron, trigger?.NextFireTimeUtc?.UtcDateTime.ToString("o"));
        }
    }

    /// <summary>Logged once per job when the plan is applied at startup.</summary>
    public const string ScheduledLogTemplate = "Job {Job} scheduled with cron '{Cron}' (UTC); next run {Next}";

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
