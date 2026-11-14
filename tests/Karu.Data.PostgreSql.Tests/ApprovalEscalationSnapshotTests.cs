using Dapper;
using Karu.Data.Approvals;
using Karu.Data.Records;
using Karu.Metamodel;
using Karu.Tests;
using Xunit;

namespace Karu.Data.PostgreSql.Tests;

public sealed class ApprovalEscalationSnapshotTests
{
    static readonly DateTime T0 = ApprovalEscalationFixture.Start0;

    [PostgresFact]
    public void Due_time_is_activation_plus_the_duration_with_the_role()
    {
        using var h = new ApprovalEscalationFixture(ApprovalEscalationFixture.Step("ManagerReview", ApprovalRuleDef.Any, "P2D", TimeSpan.FromDays(2)));
        var step = h.Steps(h.Start()).Single();
        Assert.Equal("Active", step.Status);
        Assert.Equal("P2D", step.EscalateAfter);
        Assert.Equal("Admin", step.EscalateRole);
        Assert.Equal(new DateTime(2026, 11, 15, 9, 0, 0, DateTimeKind.Utc), step.EscalateAt);
        Assert.Equal(T0, step.ActivatedAt);
        Assert.Null(step.EscalatedAt);
    }

    [PostgresFact]
    public void A_step_without_escalate_stores_nothing()
    {
        using var h = new ApprovalEscalationFixture(ApprovalEscalationFixture.Step("ManagerReview", ApprovalRuleDef.Any));
        var step = h.Steps(h.Start()).Single();
        Assert.Equal("Active", step.Status);
        Assert.Null(step.EscalateAfter); Assert.Null(step.EscalateRole); Assert.Null(step.EscalateAt); Assert.Null(step.EscalatedAt);
    }

    [PostgresFact]
    public void The_second_step_snapshots_at_its_own_activation_during_progression()
    {
        using var h = new ApprovalEscalationFixture(
            ApprovalEscalationFixture.Step("First", ApprovalRuleDef.Any, "P1D", TimeSpan.FromDays(1)),
            ApprovalEscalationFixture.Step("Second", ApprovalRuleDef.Any, "PT4H", TimeSpan.FromHours(4)));
        var id = h.Start();
        var first = h.Steps(id)[0];
        Assert.Equal(T0.AddDays(1), first.EscalateAt);
        Assert.Equal("Waiting", h.Steps(id)[1].Status);
        Assert.Null(h.Steps(id)[1].EscalateAt); // a Waiting step has no snapshot yet
        h.Clock.Advance(TimeSpan.FromHours(3));
        h.Service.Decide(h.AssignmentOf(first.Id, h.Manager).Id, "Approved", "ok", h.CallerFor("Manager"));
        var steps = h.Steps(id);
        Assert.Equal("Approved", steps[0].Status);
        Assert.Equal(T0.AddDays(1), steps[0].EscalateAt); // unchanged
        Assert.Equal("Active", steps[1].Status);
        Assert.Equal(T0.AddHours(3), steps[1].ActivatedAt);
        Assert.Equal("PT4H", steps[1].EscalateAfter);
        Assert.Equal("Admin", steps[1].EscalateRole);
        Assert.Equal(T0.AddHours(7), steps[1].EscalateAt);
    }

    [PostgresFact]
    public void A_decision_is_refused_when_an_active_steps_snapshot_differs_from_the_definition()
    {
        using var h = new ApprovalEscalationFixture(ApprovalEscalationFixture.Step("ManagerReview", ApprovalRuleDef.Any, "P2D", TimeSpan.FromDays(2)));
        var id = h.Start();
        var step = h.Steps(id).Single();
        var assignment = h.AssignmentOf(step.Id, h.Manager);

        // Same commit, but a model whose step escalates after P3D: the stored P2D no longer matches the definition.
        var (changed, _, _) = ApprovalEscalationFixture.BuildModel([ApprovalEscalationFixture.Step("ManagerReview", ApprovalRuleDef.Any, "P3D", TimeSpan.FromDays(3))]);
        var error = Assert.Throws<InvalidOperationException>(() =>
            h.CreateService(changed).Decide(assignment.Id, "Approved", "ok", h.CallerFor("Manager")));
        Assert.Contains("escalation snapshot", error.Message);

        // A definition that no longer escalates also differs from the stored snapshot.
        var (plain, _, _) = ApprovalEscalationFixture.BuildModel([ApprovalEscalationFixture.Step("ManagerReview", ApprovalRuleDef.Any)]);
        Assert.Throws<InvalidOperationException>(() => h.CreateService(plain).Decide(assignment.Id, "Approved", "ok", h.CallerFor("Manager")));

        // A tampered stored role differs from the unchanged definition.
        using (var c = h.Open()) c.Execute("UPDATE karu_approval_step SET escalate_role = 'Other' WHERE id = @id", new { id = step.Id });
        Assert.Throws<InvalidOperationException>(() => h.Service.Decide(assignment.Id, "Approved", "ok", h.CallerFor("Manager")));

        Assert.Equal("Pending", h.AssignmentOf(step.Id, h.Manager).Status);
        Assert.Equal("Pending", h.Request(id).Status);
        Assert.Equal("Draft", h.ProductStatus());
    }

    [PostgresFact]
    public void A_matching_snapshot_decides_normally()
    {
        using var h = new ApprovalEscalationFixture(ApprovalEscalationFixture.Step("ManagerReview", ApprovalRuleDef.Any, "P2D", TimeSpan.FromDays(2)));
        var id = h.Start();
        var step = h.Steps(id).Single();
        var result = h.Service.Decide(h.AssignmentOf(step.Id, h.Manager).Id, "Approved", "ok", h.CallerFor("Manager"));
        Assert.Equal(ApprovalDecisionStatus.Approved, result.Status);
        Assert.Equal("Active", h.ProductStatus());
    }
}
