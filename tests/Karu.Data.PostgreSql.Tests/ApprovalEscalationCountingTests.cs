using Dapper;
using Karu.Data.Approvals;
using Karu.Data.Records;
using Karu.Metamodel;
using Karu.Tests;
using Xunit;

namespace Karu.Data.PostgreSql.Tests;

/// <summary>Counting with escalation assignments. The escalation assignee is Admin, who decides through the escalation role.</summary>
public sealed class ApprovalEscalationCountingTests
{
    static (ApprovalEscalationFixture H, long Request, ApprovalStep Step, long EscalationAssignment) Escalated(ApprovalRuleDef rule)
    {
        var h = new ApprovalEscalationFixture(ApprovalEscalationFixture.Step("ManagerReview", rule, "P2D", TimeSpan.FromDays(2)));
        var id = h.Start();
        var step = h.Steps(id).Single();
        h.Clock.Advance(TimeSpan.FromDays(3));
        var escalation = h.Escalate(step.Id, h.Admin);
        return (h, id, step, escalation);
    }

    static string Status(ApprovalEscalationFixture h, long assignment, long step) => h.Assignments(step).Single(a => a.Id == assignment).Status;

    [PostgresFact]
    public void All_rule_after_escalation_needs_the_original_assignees_only()
    {
        var (h, id, step, escalation) = Escalated(ApprovalRuleDef.All);
        using var _ = h;
        Assert.Equal(3, h.Assignments(step.Id).Length);
        h.Service.Decide(h.AssignmentOf(step.Id, h.Manager).Id, "Approved", "one", h.CallerFor("Manager"));
        Assert.Equal("Active", h.Steps(id).Single().Status); // the escalation assignee does not shrink or grow the 'all' set
        Assert.Equal(ApprovalDecisionStatus.Approved, h.Service.Decide(h.AssignmentOf(step.Id, h.Manager2).Id, "Approved", "two", h.CallerFor("manager")).Status);
        Assert.Equal("Approved", h.Steps(id).Single().Status);
        Assert.Equal("Cancelled", Status(h, escalation, step.Id));
        Assert.Equal("Approved", h.Request(id).Status);
        Assert.Equal("Active", h.ProductStatus());
    }

    [PostgresFact]
    public void Escalation_approval_completes_the_run()
    {
        var (h, id, step, escalation) = Escalated(ApprovalRuleDef.All);
        using var _ = h;
        var result = h.Service.Decide(escalation, "Approved", "from admin", h.CallerFor("Admin"));
        Assert.Equal(ApprovalDecisionStatus.Approved, result.Status);
        Assert.Equal("Approved", h.Steps(id).Single().Status);
        Assert.Equal("Approved", Status(h, escalation, step.Id));
        Assert.Equal("Cancelled", h.AssignmentOf(step.Id, h.Manager).Status);
        Assert.Equal("Cancelled", h.AssignmentOf(step.Id, h.Manager2).Status);
        Assert.Equal("Approved", h.Request(id).Status);
        Assert.Equal("Active", h.ProductStatus());
        var audit = h.AuditRows(id).Select(r => r.Entry.Action).ToArray();
        Assert.Equal(1, audit.Count(a => a == "Completed"));
        Assert.Equal(1, h.AuditRows(id).Count(r => r.Entry.Action == "CommandExecuted" && r.Entry.CommandName == "Catalogue.Finish"));
    }

    [PostgresFact]
    public void Original_approver_after_escalation_cancels_the_escalation_assignment()
    {
        var (h, id, step, escalation) = Escalated(ApprovalRuleDef.Any);
        using var _ = h;
        h.Service.Decide(h.AssignmentOf(step.Id, h.Manager).Id, "Approved", "ok", h.CallerFor("Manager"));
        Assert.Equal("Approved", h.Steps(id).Single().Status);
        Assert.Equal("Cancelled", Status(h, escalation, step.Id));
        Assert.Equal("Cancelled", h.AssignmentOf(step.Id, h.Manager2).Status);
        Assert.Equal("Approved", h.Request(id).Status);
        Assert.Equal("Active", h.ProductStatus());
    }

    [PostgresFact]
    public void Escalation_rejection_ends_the_run_and_runs_onRejected_once()
    {
        var (h, id, step, escalation) = Escalated(ApprovalRuleDef.All);
        using var _ = h;
        var result = h.Service.Decide(escalation, "Rejected", "no", h.CallerFor("Admin"));
        Assert.Equal(ApprovalDecisionStatus.Rejected, result.Status);
        Assert.Equal("Rejected", h.Request(id).Status);
        Assert.Equal("Cancelled", h.Steps(id).Single().Status);
        Assert.Equal("Rejected", Status(h, escalation, step.Id));
        Assert.All(h.Assignments(step.Id).Where(a => a.Id != escalation), a => Assert.Equal("Cancelled", a.Status));
        Assert.Equal("Draft", h.ProductStatus());
        var rows = h.AuditRows(id);
        Assert.Equal(1, rows.Count(r => r.Entry.Action == "CommandExecuted" && r.Entry.CommandName == "Catalogue.Reject"));
        Assert.Equal(0, rows.Count(r => r.Entry.Action == "CommandExecuted" && r.Entry.CommandName == "Catalogue.Finish"));
        Assert.Equal(1, rows.Count(r => r.Entry.Action == "Completed"));
    }

    [PostgresFact]
    public void AtLeast_two_with_one_original_approval_and_a_pending_escalation_stays_active()
    {
        var (h, id, step, escalation) = Escalated(ApprovalRuleDef.AtLeastCount(2));
        using var _ = h;
        h.Service.Decide(h.AssignmentOf(step.Id, h.Manager).Id, "Approved", "one", h.CallerFor("Manager"));
        Assert.Equal("Active", h.Steps(id).Single().Status);
        Assert.Equal("Pending", h.Request(id).Status);
        Assert.Equal("Pending", Status(h, escalation, step.Id)); // never counted as an approval
        Assert.Equal("Pending", h.AssignmentOf(step.Id, h.Manager2).Status);
        h.Service.Decide(h.AssignmentOf(step.Id, h.Manager2).Id, "Approved", "two", h.CallerFor("manager"));
        Assert.Equal("Approved", h.Steps(id).Single().Status);
        Assert.Equal("Cancelled", Status(h, escalation, step.Id));
    }
}
