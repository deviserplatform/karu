using Karu.Data.Approvals;
using Xunit;

namespace Karu.Data.PostgreSql.Tests;

[Collection("Approval writer gate")]
/// <summary>add-oidc-sign-in 5.3: escalation adds the signed-in users whose stored roles include the escalation role.</summary>
public sealed class StoredRoleEscalationTests
{
    [Fact]
    public void No_Admin_has_signed_in_two_runs_write_nothing_and_warn_once_then_a_new_Admin_is_escalated_to()
    {
        using var h = new StoredRoleFixture();
        var manager = h.SignIn("manager1", "Manager", "Reader");
        var request = h.Start();
        var step = h.Steps(request).Single();
        h.Clock.Advance(TimeSpan.FromDays(3));
        h.SignIn("manager2", "Manager", "Sales");                           // not an Admin
        var before = h.Count("karu_approval_assignment");
        Assert.Equal(1, h.Escalation.EscalateDue().Waiting);
        Assert.Equal(1, h.Escalation.EscalateDue().Waiting);
        Assert.Equal(before, h.Count("karu_approval_assignment"));
        Assert.Null(h.Steps(request).Single().EscalatedAt);
        var warning = Assert.Single(h.Warnings);
        Assert.Contains("no signed-in user with role Admin", warning);
        var owner = h.SignIn("owner", "Admin", "Reader");
        var run = h.Escalation.EscalateDue();
        Assert.Equal(1, run.Escalated);
        Assert.Equal([owner.Id], h.Assignments(step.Id).Where(a => a.Source == "Escalation").Select(a => a.ApproverId));
        Assert.NotNull(h.Steps(request).Single().EscalatedAt);
        Assert.Equal("Approver", h.AssignmentOf(step.Id, manager).Source);
        Assert.Single(h.Warnings);
    }

    [Fact]
    public void Admin_already_an_approver_only_the_other_Admin_gets_an_escalation_assignment()
    {
        using var h = new StoredRoleFixture();
        var admin = h.SignIn("admin", "Admin", "Manager", "Reader");
        var request = h.Start();
        var step = h.Steps(request).Single();
        var original = h.AssignmentOf(step.Id, admin);
        var owner = h.SignIn("owner", "Admin", "Reader");
        h.Clock.Advance(TimeSpan.FromDays(3));
        Assert.Equal(1, h.Escalation.EscalateDue().Escalated);
        var escalation = Assert.Single(h.Assignments(step.Id), a => a.Source == "Escalation");
        Assert.Equal(owner.Id, escalation.ApproverId);
        Assert.Equal(original, h.AssignmentOf(step.Id, admin));
        Assert.Equal(2, h.Assignments(step.Id).Length);
    }

    [Fact]
    public void An_Admin_by_configuration_only_is_not_escalated_to_before_the_role_is_stored()
    {
        using var h = new StoredRoleFixture();
        h.SignIn("manager1", "Manager", "Reader");
        var request = h.Start();
        h.SignIn("owner", "Reader");                                        // the identity file may now say Admin; the stored roles do not
        h.Clock.Advance(TimeSpan.FromDays(3));
        Assert.Equal(1, h.Escalation.EscalateDue().Waiting);
        Assert.Single(h.Assignments(h.Steps(request).Single().Id));
        h.SignIn("owner", "Admin", "Reader");
        Assert.Equal(1, h.Escalation.EscalateDue().Escalated);
    }

    [Fact]
    public void Escalation_approver_with_only_the_Admin_role_lists_sees_canDecide_and_decides()
    {
        using var h = new StoredRoleFixture();
        h.SignIn("manager1", "Manager", "Reader");
        var request = h.Start();
        var step = h.Steps(request).Single();
        var owner = h.SignIn("owner", "Admin");
        h.Clock.Advance(TimeSpan.FromDays(3));
        Assert.Equal(1, h.Escalation.EscalateDue().Escalated);
        var escalation = h.AssignmentOf(step.Id, owner, "Escalation");
        Assert.Equal(escalation.Id, Assert.Single(h.Pending.List(h.CallerFor("owner")).Items).AssignmentId);
        Assert.True(h.Records.For(h.CallerFor("owner"), h.Product, 1)!.Items.Single().Steps.Single().Assignments
            .Single(a => a.AssignmentId == escalation.Id).CanDecide);
        Assert.Equal(ApprovalDecisionStatus.Approved, h.Decisions.Decide(escalation.Id, "Approved", "late", h.CallerFor("owner")).Status);
        Assert.Equal("Active", h.ProductStatus());
    }

    [Fact]
    public void Escalation_role_revoked_the_list_omits_the_assignment_and_the_decision_is_forbidden()
    {
        using var h = new StoredRoleFixture();
        h.SignIn("manager1", "Manager", "Reader");
        var request = h.Start();
        var step = h.Steps(request).Single();
        var owner = h.SignIn("owner", "Admin");
        h.Clock.Advance(TimeSpan.FromDays(3));
        h.Escalation.EscalateDue();
        var escalation = h.AssignmentOf(step.Id, owner, "Escalation");
        h.SignIn("owner", "Reader");                                        // signs in again without Admin
        Assert.Empty(h.Pending.List(h.CallerFor("owner")).Items);
        Assert.False(h.Records.For(h.CallerFor("owner"), h.Product, 1)!.Items.Single().Steps.Single().Assignments
            .Single(a => a.AssignmentId == escalation.Id).CanDecide);
        Assert.Equal(ApprovalDecisionError.Forbidden, Assert.Throws<ApprovalDecisionException>(() =>
            h.Decisions.Decide(escalation.Id, "Approved", "x", h.CallerFor("owner"))).Error);
        Assert.Equal("Pending", h.Request(request).Status);
    }
}
