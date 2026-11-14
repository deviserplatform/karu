using Karu.Metamodel;
using Karu.Model.Diagnostics;

namespace Karu.Model.Tests;

/// <summary>Step escalation rules (add-jobs-and-escalation group 4, KARU821). Each escalation-* fixture's expected.txt pins
/// the exact set of diagnostics (ModelLoaderTests).</summary>
public class EscalationRuleTests
{
    const string Delay = "is not an escalation delay: write an ISO 8601 duration in days, hours and minutes of at least PT1M, for example P30D or PT4H.";

    static ApprovalEscalationDef? EscalationOf(string fixture) =>
        MetamodelBuilder.Build(JobFixtures.Dir(fixture)).Model?.Approvals.Single().Steps.Single().Escalate;

    [Fact]
    public void Escalation_loads()
    {
        Assert.Empty(JobFixtures.Load("jobs-valid"));
        var e = EscalationOf("jobs-valid")!;
        Assert.Equal((TimeSpan.FromDays(2), "P2D", "Admin"), (e.After, e.AfterText, e.Role));
    }

    [Theory]
    [InlineData("escalation-month", "P1M")]
    [InlineData("escalation-week", "P1W")]
    [InlineData("escalation-seconds", "PT30S")]
    [InlineData("escalation-zero", "PT0M")]
    public void Durations_that_are_not_days_hours_and_minutes_of_at_least_a_minute(string fixture, string after)
    {
        var d = JobFixtures.Single(fixture, Codes.ApprovalEscalation, JobFixtures.Catalogue, after);
        Assert.Equal($"'{after}' {Delay}", d.Message);
        Assert.Null(MetamodelBuilder.Build(JobFixtures.Dir(fixture)).Model);   // the model with the error is not built
    }

    [Theory]
    [InlineData("escalation-day-hours", 36 * 60, "P1DT12H")]
    [InlineData("escalation-minimum", 1, "PT1M")]
    public void Accepted_durations(string fixture, int minutes, string text)
    {
        Assert.Empty(JobFixtures.Load(fixture));
        var e = EscalationOf(fixture)!;
        Assert.Equal((TimeSpan.FromMinutes(minutes), text), (e.After, e.AfterText));
    }

    [Fact]
    public void Role_that_cannot_read_the_record()
    {
        var d = JobFixtures.Single("escalation-cannot-read", Codes.ApprovalEscalation, JobFixtures.Catalogue, "Finance");
        Assert.Equal("Finance may not read Catalogue.Product, so its approvers could not decide; add Finance to Product's read permission or escalate to another role.", d.Message);
    }

    [Fact]
    public void Entity_without_a_read_list_has_no_reader()
    {
        var d = JobFixtures.Single("escalation-no-read-entry", Codes.ApprovalEscalation, JobFixtures.Catalogue, "Admin }");
        Assert.StartsWith("Admin may not read Catalogue.Product", d.Message);
    }

    [Fact]
    public void Same_role_as_the_step()
    {
        var d = JobFixtures.Single("escalation-same-role", Codes.ApprovalEscalation, JobFixtures.Catalogue, "Manager }", occurrence: 2);
        Assert.Equal("ManagerReview already asks Manager; escalation must name another role than the step's approvers.", d.Message);
    }

    [Fact]
    public void Undeclared_role_lists_the_declared_ones()
    {
        var d = JobFixtures.Single("escalation-undeclared-role", Codes.ApprovalEscalation, JobFixtures.Catalogue, "Admn");
        Assert.Equal("Role 'Admn' is not declared in app.yaml; declared roles: Manager, Admin.", d.Message);
    }

    [Fact]
    public void System_is_not_a_role_people_hold()
    {
        var d = JobFixtures.Single("escalation-system-role", Codes.ApprovalEscalation, JobFixtures.Catalogue, "System");
        Assert.Equal("System is not a role people hold; name an application role.", d.Message);
    }

    [Fact]
    public void No_read_check_when_the_model_declares_no_roles()
    {
        var all = JobFixtures.Load("escalation-no-roles");
        // The approver role is refused (KARU815) and the escalation role is undeclared, but nobody says "may not read":
        // without roles access checks are off and every caller may read.
        Assert.DoesNotContain(all, d => d.Message.Contains("may not read"));
        var d = Assert.Single(all, d => d.Code == Codes.ApprovalEscalation);
        Assert.Equal("Role 'Admin' is not declared in app.yaml; declared roles: none.", d.Message);
    }

    [Fact]
    public void Positions_are_the_after_and_role_values()
    {
        var month = JobFixtures.Load("escalation-month").Single();
        Assert.Equal((37, 28), (month.Line, month.Col));   // same columns as the loading test pins for P2D
        var system = JobFixtures.Load("escalation-system-role").Single();
        Assert.Equal((37, 45), (system.Line, system.Col));
    }
}
