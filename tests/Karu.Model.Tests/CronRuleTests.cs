using Karu.Model.Diagnostics;

namespace Karu.Model.Tests;

/// <summary>Cron schedules of infra/jobs.yaml (add-jobs-and-escalation group 4, KARU711), parsed by Quartz itself.</summary>
public class CronRuleTests
{
    [Fact]
    public void Five_field_cron()
    {
        var d = JobFixtures.Single("jobs-cron-five-field", Codes.JobSchedule, JobFixtures.Jobs, "'0 2 * * *'");
        Assert.Equal("'0 2 * * *' is not a Quartz cron expression: Quartz cron starts with a seconds field "
            + "(seconds minutes hours day-of-month month day-of-week [year]); did you mean '0 0 2 * * ?'?", d.Message);
    }

    [Fact]
    public void Five_field_cron_with_a_day_of_week_makes_day_of_month_the_question_mark()
    {
        var d = JobFixtures.Single("jobs-cron-five-field-weekday", Codes.JobSchedule, JobFixtures.Jobs, "'0 2 * * 1'");
        Assert.EndsWith("did you mean '0 0 2 ? * 1'?", d.Message);
    }

    [Fact]
    public void Invalid_field_gives_quartzs_reason()
    {
        var d = JobFixtures.Single("jobs-cron-invalid-hour", Codes.JobSchedule, JobFixtures.Jobs, "'0 0 25 * * ?'");
        Assert.Equal("'0 0 25 * * ?' is not a Quartz cron expression: Hour values must be between 0 and 23.", d.Message);
    }

    [Fact]
    public void Text_that_is_no_cron_at_all_gives_quartzs_reason()
    {
        var d = JobFixtures.Single("jobs-cron-garbage", Codes.JobSchedule, JobFixtures.Jobs, "'every night'");
        Assert.StartsWith("'every night' is not a Quartz cron expression: ", d.Message);
        Assert.DoesNotContain("seconds field", d.Message);
        Assert.False(d.Message.EndsWith(".."), d.Message);
    }

    [Theory]
    [InlineData("jobs-valid")]               // 0 0 2 * * ?
    [InlineData("jobs-cron-valid")]          // also 0 */15 * * * ?
    [InlineData("jobs-cron-seven-field")]    // 0 0 2 * * ? 2099 (with a year)
    public void Valid_expressions_pass(string fixture) => Assert.Empty(JobFixtures.Load(fixture));

    [Fact]
    public void Valid_fixtures_hold_the_expressions_the_task_names()
    {
        var text = File.ReadAllText(Path.Combine(JobFixtures.Dir("jobs-cron-valid"), JobFixtures.Jobs));
        Assert.Contains("'0 0 2 * * ?'", text);
        Assert.Contains("'0 */15 * * * ?'", text);
        Assert.Contains("'0 0 2 * * ? 2099'", File.ReadAllText(Path.Combine(JobFixtures.Dir("jobs-cron-seven-field"), JobFixtures.Jobs)));
    }

    [Fact]
    public void The_built_in_escalation_cron_is_one_quartz_accepts()
    {
        // The cron of the platform's own job must satisfy the same check a user's job does.
        Assert.Equal("0 * * * * ?", Karu.Metamodel.Infra.JobBindingDef.EscalationCron);
        var dir = Path.Combine(Path.GetTempPath(), "karu-cron-" + Guid.NewGuid().ToString("N"));
        try
        {
            foreach (var file in Directory.GetFiles(JobFixtures.Dir("jobs-valid"), "*", SearchOption.AllDirectories))
            {
                var to = Path.Combine(dir, Path.GetRelativePath(JobFixtures.Dir("jobs-valid"), file));
                Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                File.Copy(file, to);
            }
            var path = Path.Combine(dir, JobFixtures.Jobs);
            File.WriteAllText(path, File.ReadAllText(path).Replace("0 0 2 * * ?", Karu.Metamodel.Infra.JobBindingDef.EscalationCron));
            Assert.Empty(ModelLoader.Load(dir).Diagnostics);
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }
}
