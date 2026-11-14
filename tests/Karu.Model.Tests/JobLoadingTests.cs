using Karu.Metamodel;
using Karu.Metamodel.Infra;
using Karu.Model.Diagnostics;
using Karu.Model.Yaml;

namespace Karu.Model.Tests;

/// <summary>Loading and building infra/jobs.yaml and step escalation (add-jobs-and-escalation group 1). The semantic checks
/// (KARU710, KARU711, KARU821) belong to the model rules of group 4.</summary>
public class JobLoadingTests
{
    const string Catalogue = "features/catalogue/catalogue.app.yaml";
    const string Jobs = "infra/jobs.yaml";

    static string Fixture(string name) => Path.Combine(TestPaths.Fixtures, name);

    /// <summary>A temporary copy of a fixture that deletes itself.</summary>
    sealed class Temp : IDisposable
    {
        public string Dir { get; } = Path.Combine(Path.GetTempPath(), "karu-jobs-" + Guid.NewGuid().ToString("N"));

        public Temp(string fixture)
        {
            var from = Fixture(fixture);
            foreach (var file in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
            {
                var to = Path.Combine(Dir, Path.GetRelativePath(from, file));
                Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                File.Copy(file, to);
            }
        }

        public string Text(string file) => File.ReadAllText(Path.Combine(Dir, file));

        public Temp Edit(string file, string from, string to)
        {
            Assert.Contains(from, Text(file));
            File.WriteAllText(Path.Combine(Dir, file), Text(file).Replace(from, to));
            return this;
        }

        public void Dispose() { if (Directory.Exists(Dir)) Directory.Delete(Dir, true); }

        /// <summary>Builds without the model rules' verdict: the builder must cope with input that group 4's rules report.</summary>
        public BuildResult BuildIgnoringRuleErrors()
        {
            var loaded = ModelLoader.Load(Dir);
            Assert.DoesNotContain(loaded.Diagnostics, d => d.Severity == Severity.Error && d.Code is Codes.UnknownKey or Codes.WrongType
                or Codes.BadPattern or Codes.MissingRequired or Codes.NotAllowedValue or Codes.OutOfRange or Codes.SchemaOther);
            loaded.Diagnostics.RemoveAll(d => d.Severity == Severity.Error);
            return MetamodelBuilder.Build(loaded);
        }
    }

    static BuildResult BuildValid()
    {
        var result = MetamodelBuilder.Build(Fixture("jobs-valid"));
        Assert.Empty(result.Diagnostics);
        return result;
    }

    // ---- infra/jobs.yaml ----

    [Fact]
    public void Sample_jobs_file_loads()
    {
        var loaded = ModelLoader.Load(Fixture("jobs-valid"));
        Assert.Empty(loaded.Diagnostics);
        Assert.Equal("infra/jobs.yaml", loaded.Jobs!.Path);
        var jobs = BuildValid().Jobs;
        var job = Assert.Single(jobs.Jobs);
        Assert.Equal(("NightlyPremiumRefresh", "0 0 2 * * ?", "RefreshPremiumFlags"), (job.Name, job.Cron, job.Contract));
        var contract = Assert.Single(jobs.Contracts);
        Assert.Equal("RefreshPremiumFlags", contract.Name);
        Assert.Equal(["Catalogue.ActiveProducts"], contract.Queries);
        Assert.Equal(["Catalogue.RefreshPremium"], contract.Commands);
        Assert.Same(job, jobs.FindJob("NightlyPremiumRefresh"));
        Assert.Same(contract, jobs.FindContract("RefreshPremiumFlags"));
    }

    [Fact]
    public void No_jobs_file_gives_Empty_and_the_model_loads_as_before()
    {
        var loaded = ModelLoader.Load(Fixture("jobs-none"));
        Assert.Empty(loaded.Diagnostics);
        Assert.Null(loaded.Jobs);
        var result = MetamodelBuilder.Build(Fixture("jobs-none"));
        Assert.Same(JobBindingDef.Empty, result.Jobs);
        Assert.NotNull(result.Model);
        Assert.False(result.Model!.Approvals.Single().Escalates);
        // the default of a result that was never built
        Assert.Same(JobBindingDef.Empty, new BuildResult(null, []).Jobs);
    }

    [Fact]
    public void A_failed_build_has_the_Empty_binding()
    {
        using var t = new Temp("jobs-valid");
        t.Edit(Jobs, "kind: job", "kind: commandHandler");
        var result = MetamodelBuilder.Build(t.Dir);
        Assert.Null(result.Model);
        Assert.Same(JobBindingDef.Empty, result.Jobs);
    }

    [Fact]
    public void Jobs_file_errors_are_positioned_in_that_file()
    {
        using var t = new Temp("jobs-valid");
        t.Edit(Jobs, "jobs:", "job:");
        var loaded = ModelLoader.Load(t.Dir);
        var d = Assert.Single(loaded.Diagnostics);
        Assert.Equal((Jobs, 1, 1, Codes.UnknownKey), (d.File, d.Line, d.Col, d.Code));
        Assert.Contains("Allowed keys: jobs, contracts", d.Message);
    }

    [Fact]
    public void Qualified_names_are_kept_as_written_and_unknown_names_do_not_throw()
    {
        using var t = new Temp("jobs-valid");
        t.Edit(Jobs, "queries: [Catalogue.ActiveProducts]", "queries: [ActiveProducts, ActiveProducts, Catalogue.Missing]")
            .Edit(Jobs, "contract: RefreshPremiumFlags", "contract: NoSuchContract")
            .Edit(Jobs, "'0 0 2 * * ?'", "'0 2 * * *'");
        var jobs = t.BuildIgnoringRuleErrors().Jobs;
        var job = Assert.Single(jobs.Jobs);
        Assert.Equal(("NoSuchContract", "0 2 * * *"), (job.Contract, job.Cron));
        Assert.Null(jobs.FindContract(job.Contract));
        Assert.Equal(["ActiveProducts", "ActiveProducts", "Catalogue.Missing"], jobs.FindContract("RefreshPremiumFlags")!.Queries);
    }

    [Fact]
    public void A_contract_with_only_commands_has_no_queries_and_declaration_order_is_kept()
    {
        using var t = new Temp("jobs-valid");
        File.WriteAllText(Path.Combine(t.Dir, Jobs), """
            jobs:
              Zeta: { schedule: { cron: '0 0 3 * * ?' }, contract: B }
              Alpha: { schedule: { cron: '0 0 1 * * ?' }, contract: A }
            contracts:
              B: { kind: job, commands: [Catalogue.RefreshPremium] }
              A: { kind: job, queries: [Catalogue.ActiveProducts] }
            """);
        var jobs = t.BuildIgnoringRuleErrors().Jobs;
        Assert.Equal(["Zeta", "Alpha"], jobs.Jobs.Select(j => j.Name));
        Assert.Equal(["B", "A"], jobs.Contracts.Select(c => c.Name));
        Assert.Empty(jobs.FindContract("B")!.Queries);
        Assert.Empty(jobs.FindContract("A")!.Commands);
    }

    [Fact]
    public void Positions_of_job_values_are_found_in_the_loaded_file()
    {
        var loaded = ModelLoader.Load(Fixture("jobs-valid"));
        var root = (YMap)loaded.Jobs!.Root!;
        var job = (YMap)((YMap)root["jobs"]!)["NightlyPremiumRefresh"]!;
        var cron = (YScalar)((YMap)job["schedule"]!)["cron"]!;
        var contract = (YScalar)job["contract"]!;
        Assert.Equal((3, 23), (cron.Line, cron.Col));
        Assert.Equal((4, 15), (contract.Line, contract.Col));
        var key = ((YMap)root["contracts"]!).Entries.Single().Key;
        Assert.Equal(("RefreshPremiumFlags", 7, 3), (key.Value, key.Line, key.Col));
        var item = (YScalar)((YSeq)((YMap)((YMap)root["contracts"]!)["RefreshPremiumFlags"]!)["commands"]!).Items[0];
        Assert.Equal(("Catalogue.RefreshPremium", 10), (item.Value, item.Line));
    }

    // ---- escalation ----

    [Fact]
    public void Escalation_loads()
    {
        var model = BuildValid().Model!;
        var approval = Assert.Single(model.Approvals);
        Assert.True(approval.Escalates);
        var e = Assert.Single(approval.Steps).Escalate!;
        Assert.Equal((TimeSpan.FromDays(2), "P2D", "Admin"), (e.After, e.AfterText, e.Role));
    }

    [Theory]
    [InlineData("P2D", 2 * 24 * 60, "P2D")]
    [InlineData("PT4H", 240, "PT4H")]
    [InlineData("PT30M", 30, "PT30M")]
    [InlineData("P1DT12H", 36 * 60, "P1DT12H")]
    [InlineData("PT1M", 1, "PT1M")]
    [InlineData("PT90M", 90, "PT1H30M")]
    [InlineData("P30D", 30 * 24 * 60, "P30D")]
    public void Accepted_durations_keep_their_canonical_text(string after, int minutes, string canonical)
    {
        using var t = new Temp("jobs-valid");
        t.Edit(Catalogue, "after: P2D", "after: " + after);
        var e = t.BuildIgnoringRuleErrors().Model!.Approvals.Single().Steps.Single().Escalate!;
        Assert.Equal((TimeSpan.FromMinutes(minutes), canonical), (e.After, e.AfterText));
    }

    [Theory]
    [InlineData("P1M")]
    [InlineData("P1W")]
    [InlineData("P1Y")]
    [InlineData("PT30S")]
    [InlineData("PT0M")]
    [InlineData("P0D")]
    [InlineData("PT")]
    [InlineData("P")]
    [InlineData("2 days")]
    [InlineData("P-1D")]
    [InlineData("pt4h")]
    [InlineData("P1DT")]
    [InlineData("PT4H30S")]
    [InlineData("P99999999999999999999D")]
    public void Invalid_after_leaves_the_step_without_escalation_and_does_not_throw(string after)
    {
        using var t = new Temp("jobs-valid");
        t.Edit(Catalogue, "after: P2D", $"after: '{after}'");
        var result = t.BuildIgnoringRuleErrors();
        var approval = result.Model!.Approvals.Single();
        Assert.Null(approval.Steps.Single().Escalate);
        Assert.False(approval.Escalates);
    }

    [Fact]
    public void The_System_role_leaves_the_step_without_escalation()
    {
        using var t = new Temp("jobs-valid");
        t.Edit(Catalogue, "to: { role: Admin }", "to: { role: System }");
        Assert.Null(t.BuildIgnoringRuleErrors().Model!.Approvals.Single().Steps.Single().Escalate);
    }

    [Fact]
    public void An_undeclared_role_is_kept_for_the_rule_to_report()
    {
        using var t = new Temp("jobs-valid");
        t.Edit(Catalogue, "to: { role: Admin }", "to: { role: Admn }");
        Assert.Equal("Admn", t.BuildIgnoringRuleErrors().Model!.Approvals.Single().Steps.Single().Escalate!.Role);
    }

    [Fact]
    public void Positions_of_after_and_role_are_found_in_the_loaded_file()
    {
        var loaded = ModelLoader.Load(Fixture("jobs-valid"));
        var root = (YMap)loaded.Features.Single().App!.Root!;
        var step = (YMap)((YSeq)((YMap)((YMap)root["approvals"]!)["ProductApproval"]!)["steps"]!).Items[0];
        var escalate = (YMap)step["escalate"]!;
        var after = (YScalar)escalate["after"]!;
        var role = (YScalar)((YMap)escalate["to"]!)["role"]!;
        Assert.Equal(("P2D", 37, 28), (after.Value, after.Line, after.Col));
        Assert.Equal(("Admin", 37, 45), (role.Value, role.Line, role.Col));
    }

    [Fact]
    public void Escalated_notification_builds_the_new_event()
    {
        using var t = new Temp("jobs-valid");
        t.Edit(Catalogue, "permissions:", """
            notifications:
              ProductEscalated:
                trigger: { approval: ProductApproval, event: escalated, step: ManagerReview }
                to: { approvers: true }
                message: { key: catalogue.notifications.productEscalated, text: 'Product {sku} is overdue' }

            permissions:
            """);
        var result = t.BuildIgnoringRuleErrors();   // KARU818 (group 5) still refuses escalated, so rule errors are ignored
        var rule = Assert.Single(result.Model!.Features.Single().Notifications);
        Assert.Equal(ApprovalNotificationEvent.Escalated, rule.Trigger.ApprovalEvent);
        Assert.Equal("ManagerReview", rule.Trigger.Step);
        Assert.Equal(3, (int)rule.Trigger.ApprovalEvent!.Value);
    }

    [Fact]
    public void A_model_without_jobs_or_escalate_builds_as_before()
    {
        var plain = MetamodelBuilder.Build(Fixture("approval-valid"));
        Assert.Empty(plain.Diagnostics);
        Assert.Same(JobBindingDef.Empty, plain.Jobs);
        var approval = Assert.Single(plain.Model!.Approvals);
        Assert.False(approval.Escalates);
        Assert.All(approval.Steps, s => Assert.Null(s.Escalate));
    }
}
