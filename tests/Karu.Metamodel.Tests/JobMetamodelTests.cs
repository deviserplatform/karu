using Karu.Metamodel;
using Karu.Metamodel.Infra;

namespace Karu.Metamodel.Tests;

/// <summary>add-jobs-and-escalation group 1: escalation, job binding and the appended notification event (design D3).</summary>
public class JobMetamodelTests
{
    static ApprovalStepDef Step(ApprovalEscalationDef? escalate = null) =>
        new("ManagerReview", ApprovalRuleDef.Any, new(ApprovalApproverKind.Role, "Manager"), null, escalate);

    static ApprovalDef Approval(params ApprovalStepDef[] steps) =>
        new("ProductApproval", "catalogue", "Catalogue.Product", "status", "Draft", steps, new("Catalogue.Publish", []), new("Catalogue.Reject", []));

    // ---- ApprovalEscalationDef ----

    [Fact]
    public void Escalation_keeps_delay_text_and_role()
    {
        var e = new ApprovalEscalationDef(TimeSpan.FromDays(2), "P2D", "Admin");
        Assert.Equal((TimeSpan.FromDays(2), "P2D", "Admin"), (e.After, e.AfterText, e.Role));
        Assert.Equal(TimeSpan.FromMinutes(1), ApprovalEscalationDef.MinAfter);
        Assert.Equal(TimeSpan.FromMinutes(1), new ApprovalEscalationDef(TimeSpan.FromMinutes(1), "PT1M", "Admin").After);
    }

    [Theory]
    [InlineData(59)]
    [InlineData(0)]
    [InlineData(-3600)]
    public void Escalation_under_one_minute_is_refused(int seconds) =>
        Assert.Throws<ArgumentOutOfRangeException>("after", () => new ApprovalEscalationDef(TimeSpan.FromSeconds(seconds), "PT1S", "Admin"));

    [Fact]
    public void Escalation_refuses_System_an_empty_role_and_empty_text()
    {
        var system = Assert.Throws<ArgumentException>("role", () => new ApprovalEscalationDef(TimeSpan.FromDays(1), "P1D", "System"));
        Assert.StartsWith("System is not a role people hold; name an application role", system.Message);
        Assert.Throws<ArgumentException>("role", () => new ApprovalEscalationDef(TimeSpan.FromDays(1), "P1D", ""));
        Assert.Throws<ArgumentException>("role", () => new ApprovalEscalationDef(TimeSpan.FromDays(1), "P1D", null!));
        Assert.Throws<ArgumentException>("afterText", () => new ApprovalEscalationDef(TimeSpan.FromDays(1), "", "Admin"));
        // an undeclared role or one that cannot read the entity is the rule's business (KARU821), not the constructor's
        Assert.Equal("Nobody", new ApprovalEscalationDef(TimeSpan.FromDays(1), "P1D", "Nobody").Role);
    }

    [Fact]
    public void Step_escalation_is_an_optional_last_parameter_and_Escalates_reads_it()
    {
        Assert.Null(Step().Escalate);
        var plain = Approval(Step(), Step());
        Assert.False(plain.Escalates);
        var e = new ApprovalEscalationDef(TimeSpan.FromHours(4), "PT4H", "Admin");
        var escalating = Approval(Step(), Step(e));
        Assert.True(escalating.Escalates);
        Assert.Same(e, escalating.Steps[1].Escalate);
        Assert.False(Approval().Escalates);
        // the positional shape used before this change still compiles and means "no escalation"
        var before = new ApprovalStepDef("A", ApprovalRuleDef.Any, new(ApprovalApproverKind.Role, "Manager"));
        Assert.Null(before.When);
        Assert.Null(before.Escalate);
    }

    [Fact]
    public void Escalated_is_appended_so_existing_event_values_do_not_shift()
    {
        Assert.Equal(0, (int)ApprovalNotificationEvent.Requested);
        Assert.Equal(1, (int)ApprovalNotificationEvent.Decided);
        Assert.Equal(2, (int)ApprovalNotificationEvent.Completed);
        Assert.Equal(3, (int)ApprovalNotificationEvent.Escalated);
        Assert.Equal(4, Enum.GetValues<ApprovalNotificationEvent>().Length);
        var t = new NotificationTriggerDef(NotificationTriggerKind.Approval, "Catalogue.ProductApproval", ApprovalNotificationEvent.Escalated, "ManagerReview");
        Assert.Equal(ApprovalNotificationEvent.Escalated, t.ApprovalEvent);
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new NotificationTriggerDef(NotificationTriggerKind.Approval, "A.B", (ApprovalNotificationEvent)4));
    }

    // ---- JobBindingDef ----

    [Fact]
    public void Empty_binding_has_no_jobs_and_no_contracts()
    {
        Assert.Empty(JobBindingDef.Empty.Jobs);
        Assert.Empty(JobBindingDef.Empty.Contracts);
        Assert.Null(JobBindingDef.Empty.FindJob("NightlyPremiumRefresh"));
        Assert.Null(JobBindingDef.Empty.FindContract("RefreshPremiumFlags"));
        Assert.Same(JobBindingDef.Empty, JobBindingDef.Empty);
    }

    [Fact]
    public void Built_in_escalation_job_names_are_fixed()
    {
        Assert.Equal("karu.ApprovalEscalation", JobBindingDef.EscalationJob);
        Assert.Equal("0 * * * * ?", JobBindingDef.EscalationCron);
    }

    [Fact]
    public void Binding_finds_jobs_and_contracts_by_name_and_keeps_declaration_order()
    {
        var binding = new JobBindingDef(
            [new JobDef("NightlyPremiumRefresh", "0 0 2 * * ?", "RefreshPremiumFlags"), new JobDef("Hourly", "0 0 * * * ?", "RefreshPremiumFlags")],
            [new JobContractDef("RefreshPremiumFlags", ["Catalogue.ActiveProducts", "Catalogue.AllProducts"], ["Catalogue.RefreshPremium"]),
             new JobContractDef("Cleanup", [], ["Catalogue.Cleanup"])]);
        var job = binding.FindJob("Hourly")!;
        Assert.Equal(("Hourly", "0 0 * * * ?", "RefreshPremiumFlags"), (job.Name, job.Cron, job.Contract));
        var contract = binding.FindContract("RefreshPremiumFlags")!;
        Assert.Equal(["Catalogue.ActiveProducts", "Catalogue.AllProducts"], contract.Queries);
        Assert.Equal(["Catalogue.RefreshPremium"], contract.Commands);
        Assert.Empty(binding.FindContract("Cleanup")!.Queries);
        Assert.Equal(["NightlyPremiumRefresh", "Hourly"], binding.Jobs.Select(j => j.Name));
        Assert.Equal(["RefreshPremiumFlags", "Cleanup"], binding.Contracts.Select(c => c.Name));
        Assert.Null(binding.FindJob("hourly"));
        Assert.Null(binding.FindContract("Missing"));
    }

    [Fact]
    public void Binding_copies_its_lists()
    {
        var queries = new List<string> { "Catalogue.ActiveProducts" };
        var contract = new JobContractDef("C", queries, []);
        queries.Add("Catalogue.Other");
        Assert.Single(contract.Queries);
        var jobs = new List<JobDef> { new("J", "0 0 2 * * ?", "C") };
        var binding = new JobBindingDef(jobs, [contract]);
        jobs.Clear();
        Assert.Single(binding.Jobs);
    }

    [Fact]
    public void Constructors_refuse_nulls_and_empty_names_but_not_semantic_errors()
    {
        Assert.Throws<ArgumentNullException>(() => new JobBindingDef(null!, []));
        Assert.Throws<ArgumentNullException>(() => new JobBindingDef([], null!));
        Assert.Throws<ArgumentNullException>(() => new JobContractDef("C", null!, []));
        Assert.Throws<ArgumentNullException>(() => new JobContractDef("C", [], null!));
        Assert.Throws<ArgumentException>("name", () => new JobDef("", "0 0 2 * * ?", "C"));
        Assert.Throws<ArgumentException>("cron", () => new JobDef("J", "", "C"));
        Assert.Throws<ArgumentException>("contract", () => new JobDef("J", "0 0 2 * * ?", ""));
        Assert.Throws<ArgumentException>("name", () => new JobContractDef("", [], []));
        // a bad cron, an undeclared contract and unqualified names are the rules' business (KARU710, KARU711)
        var odd = new JobDef("lower", "0 2 * * *", "Missing");
        Assert.Equal("0 2 * * *", odd.Cron);
        Assert.Equal(["ActiveProducts", "ActiveProducts"], new JobContractDef("C", ["ActiveProducts", "ActiveProducts"], []).Queries);
    }

    [Fact]
    public void The_application_model_holds_no_job_binding()
    {
        Assert.DoesNotContain(typeof(AppModel).GetProperties(), p => p.PropertyType.Namespace == "Karu.Metamodel.Infra");
        Assert.DoesNotContain(typeof(FeatureDef).GetProperties(), p => p.PropertyType.FullName!.Contains("JobBindingDef"));
    }
}
