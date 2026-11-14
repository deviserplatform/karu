using Karu.Data.Approvals;
using Karu.Data.Jobs;
using Karu.Metamodel.Infra;
using Karu.Runtime.Jobs;
using Microsoft.Extensions.DependencyInjection;
using Quartz;

namespace Karu.Runtime.Tests;

/// <summary>Scheduled-jobs "Scheduler only when needed", stale rows at startup, and job classes refused at startup (KARU933).</summary>
public class JobStartupTests
{
    [Fact]
    public async Task Model_without_jobs_or_escalation_registers_no_scheduler_and_writes_no_row()
    {
        await using var host = await JobRuntimeHost.Start(fixture: "handlers");

        Assert.Null(host.Services.GetService<JobHost>());
        Assert.Null(host.Services.GetService<ISchedulerFactory>());
        Assert.Null(host.Services.GetService<JobRunner>());
        Assert.Null(host.Services.GetService<ApprovalEscalationService>());
        Assert.Equal(0L, Convert.ToInt64(host.Scalar("SELECT COUNT(*) FROM karu_job_run")));
        // The clock is still registered: the system one when the caller gave none.
        Assert.Same(TimeProvider.System, host.Services.GetRequiredService<TimeProvider>());
    }

    [Fact]
    public async Task Row_left_Running_by_a_stopped_host_is_failed_before_the_first_fire()
    {
        var folder = JobRuntimeHost.Prepare(ticker: JobRuntimeHost.EverySecond);
        long staleId;
        await using (var first = JobRuntimeHost.Build(folder))
            staleId = first.Runs.Start("Ticker", new DateTime(2026, 11, 13, 8, 0, 0, DateTimeKind.Utc), "an-older-commit");

        await using var host = JobRuntimeHost.Build(folder);
        await host.StartAsync();

        var stale = host.Runs.Runs("Ticker").Single(r => r.Id == staleId);
        Assert.Equal(JobRunStore.Failed, stale.Status);
        Assert.Equal(JobRunStore.StaleSummary, stale.ErrorSummary);
        Assert.NotNull(stale.FinishedAt);
        var fresh = await JobRuntimeHost.Until(() => host.Runs.Runs("Ticker").Where(r => r.Id != staleId).OrderBy(r => r.Id).FirstOrDefault(), "a new Ticker run");
        Assert.True(stale.FinishedAt <= fresh.StartedAt, "the stale row was failed before the scheduler's first fire");
    }

    [Fact]
    public void Job_class_that_is_missing_stops_the_start_with_exit_2_and_KARU933()
    {
        var folder = JobRuntimeHost.Prepare(prepare: m =>
        {
            var file = Path.Combine(m, "infra", "jobs.yaml");
            File.WriteAllText(file, File.ReadAllText(file).Replace("FailsOnce", "FailsOnceMissing"));
        });

        var error = Assert.Throws<RuntimeStartupException>(() => JobRuntimeHost.Build(folder));

        Assert.Equal(2, error.ExitCode);
        Assert.Contains(error.Messages, m => m.Contains("KARU933") && m.Contains("FailsOnceMissing") && m.Contains("infra/jobs.yaml"));
        Assert.Contains(error.Messages, m => m.Contains("fix them"));
    }

    [Fact]
    public void The_job_fixture_passes_karu_validate()
    {
        var folder = JobRuntimeHost.Prepare();
        using var output = new StringWriter();
        using var errors = new StringWriter();

        var code = Karu.Cli.Program.Run(["validate", folder], output, errors);

        Assert.True(code == 0, output + errors.ToString());
    }

    [Fact]
    public async Task Escalating_step_schedules_the_escalation_job_with_one_service_and_quiet_runs_leave_no_row()
    {
        await using var host = await JobRuntimeHost.Start(prepare: EscalatingModelWithoutJobs, fixture: "jobs");

        var entry = Assert.Single(host.Jobs.Plan.Entries);
        Assert.Equal(JobBindingDef.EscalationJob, entry.Name);
        Assert.Equal("karu.ApprovalEscalation", entry.Name);
        Assert.Equal("0 * * * * ?", entry.Cron);
        Assert.Same(host.Services.GetRequiredService<ApprovalEscalationService>(), host.Services.GetRequiredService<ApprovalEscalationService>());
        var trigger = Assert.IsAssignableFrom<ICronTrigger>(await (await host.Jobs.Scheduler()).GetTrigger(JobScheduleApplier.TriggerKeyOf(entry.Name)));
        Assert.Equal("0 * * * * ?", trigger.CronExpressionString);
        Assert.Contains(host.Logs.Messages, m => System.Text.RegularExpressions.Regex.IsMatch(m,
            @"^Job karu\.ApprovalEscalation scheduled with cron '0 \* \* \* \* \?' \(UTC\); next run \d{4}-\d\d-\d\dT\d\d:\d\d:00\.0000000Z$"));

        for (var i = 0; i < 3; i++)
        {
            var outcome = await host.Jobs.TriggerNow(entry.Name, TimeSpan.FromSeconds(10));
            Assert.Equal(JobRunState.Succeeded, outcome.State);
            Assert.False(outcome.Recorded);
        }
        Assert.Empty(host.Runs.Runs(entry.Name));
        Assert.Equal(0L, Convert.ToInt64(host.Scalar("SELECT COUNT(*) FROM karu_job_run")));
    }

    /// <summary>Replaces the fixture's feature with Product, a state machine, PublishProduct and an approval whose step escalates to
    /// Admin (who may read Product), and removes infra/jobs.yaml and the job classes' contracts.</summary>
    private static void EscalatingModelWithoutJobs(string model)
    {
        File.Delete(Path.Combine(model, "infra", "jobs.yaml"));
        File.WriteAllText(Path.Combine(model, "app.yaml"), "schemaVersion: 1\nname: jobs\nfeatures: [catalogue]\nroles: [Manager, Admin]\n");
        File.WriteAllText(Path.Combine(model, "infra", "identity.yaml"),
            "devIdentity: { users: [{ name: manager.dev, roles: [Manager] }, { name: owner.dev, roles: [Admin] }] }\n");
        File.WriteAllText(Path.Combine(model, "features", "catalogue", "catalogue.app.yaml"), """
            entities:
              Product:
                fields:
                  sku:    { type: string, required: true, unique: true, max: 32 }
                  name:   { type: string, required: true, max: 200 }
                  price:  { type: decimal, required: true, min: 0, precision: 12, scale: 2 }
                  status: { type: enum, required: true, values: [Draft, Active], default: Draft }

            stateMachines:
              Product.status:
                Draft: [Active]

            commands:
              PublishProduct:
                on: Product
                transition: { from: Draft, to: Active }

            approvals:
              ProductApproval:
                on: Product
                trigger: { enters: Draft }
                steps:
                  - name: ManagerReview
                    approvers: { role: Manager }
                    rule: any
                    escalate: { after: P2D, to: { role: Admin } }
                onApproved: PublishProduct
                onRejected: PublishProduct

            permissions:
              Product:        { read: [Manager, Admin], create: [Manager], update: [Manager] }
              PublishProduct: [System]
            """);
    }
}
