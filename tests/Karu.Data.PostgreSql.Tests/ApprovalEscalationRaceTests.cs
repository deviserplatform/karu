using Karu.Data.Approvals;
using Karu.Metamodel;
using Xunit;

namespace Karu.Data.PostgreSql.Tests;

/// <summary>Group 10 (task 10.3): rollback of a failed escalation, other steps continuing, and a decision racing the escalation
/// on two real connections (the database write gate serialises them).</summary>
public sealed class ApprovalEscalationRaceTests
{
    static readonly DateTime Overdue = new(2026, 11, 15, 9, 1, 0, DateTimeKind.Utc);

    static ApprovalEscalationRunFixture Fixture() =>
        new([ApprovalEscalationRunFixture.Step("ManagerReview", ApprovalRuleDef.Any)], 2, "approvers");

    [PostgresFact]
    public void Notification_insert_failure_rolls_the_whole_escalation_back_and_the_next_run_escalates()
    {
        using var h = Fixture();
        var request = h.Start(1);
        var step = h.Steps(request).Single();
        var assignments = h.Assignments(step.Id).Length;
        var audits = h.AuditRows(request).Length;
        h.InstallInsertFailure(1);
        h.Clock.Set(Overdue);

        var run = h.Service.EscalateDue();

        Assert.Equal(0, run.Escalated);
        var failure = Assert.Single(run.Failed);
        Assert.Equal(step.Id, failure.StepId);
        Assert.Contains("private injected notification", run.FailureSummary());
        Assert.StartsWith($"Escalation failed for 1 step: {step.Id}. First error: ", run.FailureSummary());
        Assert.Equal(assignments, h.Assignments(step.Id).Length);
        Assert.Empty(h.EscalationAssignments(step.Id));
        Assert.Null(h.Steps(request).Single().EscalatedAt);
        Assert.Equal(audits, h.AuditRows(request).Length);
        Assert.Equal(0, h.EscalatedAudits(request));
        Assert.Equal(0, h.Count("karu_notification"));
        Assert.Equal(0, h.Signal.Wakes);

        h.RemoveInsertFailure();
        h.Clock.Advance(TimeSpan.FromMinutes(1));
        var next = h.Service.EscalateDue();
        Assert.Equal(1, next.Escalated);
        Assert.Empty(next.Failed);
        Assert.Single(h.EscalationAssignments(step.Id));
        Assert.Equal(1, h.EscalatedAudits(request));
        Assert.Equal(1, h.Count("karu_notification"));
    }

    [PostgresFact]
    public void Other_steps_continue_when_one_escalation_fails()
    {
        using var h = Fixture();
        var first = h.Start(1);
        var second = h.Start(2);
        var firstStep = h.Steps(first).Single();
        var secondStep = h.Steps(second).Single();
        h.InstallInsertFailure(1); // the first step (lower id, same due time) fails
        h.Clock.Set(Overdue);

        var run = h.Service.EscalateDue();

        Assert.Equal(1, run.Escalated);
        Assert.Equal(firstStep.Id, Assert.Single(run.Failed).StepId);
        Assert.Empty(h.EscalationAssignments(firstStep.Id));
        Assert.Null(h.Steps(first).Single().EscalatedAt);
        Assert.Equal(0, h.EscalatedAudits(first));
        Assert.Single(h.EscalationAssignments(secondStep.Id));
        Assert.NotNull(h.Steps(second).Single().EscalatedAt);
        Assert.Equal(1, h.EscalatedAudits(second));
        Assert.Equal(1, h.Count("karu_notification"));
        Assert.Equal(1, h.Signal.Wakes); // only the committed step woke the signal
    }

    [PostgresFact]
    public void Decision_before_escalation_ends_the_step_and_it_is_never_escalated()
    {
        using var h = Fixture();
        var request = h.Start();
        var step = h.Steps(request).Single();
        h.Clock.Set(Overdue);
        var mine = h.Assignments(step.Id).Single(a => a.ApproverId == h.Manager.Id);
        var service = new ApprovalEscalationService(h.Provider, h.Model, h.Runtime, null, h.Clock)
        {
            // The due list was read; the step then completes before the escalation takes the gate.
            BeforeGate = _ => h.Decisions.Decide(mine.Id, "Approved", "ok", h.CallerFor("Manager"))
        };

        var run = service.EscalateDue();

        Assert.Equal(0, run.Escalated + run.Waiting + run.Failed.Count);
        AssertConsistent(h, request, step.Id);
        Assert.Equal("Approved", h.Steps(request).Single().Status);
        Assert.Empty(h.EscalationAssignments(step.Id));
    }

    [PostgresFact]
    public void Escalation_before_decision_lets_the_original_approver_complete_the_step()
    {
        using var h = Fixture();
        var request = h.Start();
        var step = h.Steps(request).Single();
        h.Clock.Set(Overdue);
        Assert.Equal(1, h.Service.EscalateDue().Escalated);
        var mine = h.Assignments(step.Id).Single(a => a.ApproverId == h.Manager.Id);

        Assert.Equal(ApprovalDecisionStatus.Approved, h.Decisions.Decide(mine.Id, "Approved", "ok", h.CallerFor("Manager")).Status);

        AssertConsistent(h, request, step.Id);
        Assert.Equal("Cancelled", Assert.Single(h.EscalationAssignments(step.Id)).Status);
    }

    [PostgresFact]
    public async Task Decision_races_escalation_on_two_connections()
    {
        for (var round = 0; round < 3; round++)
        {
            using var h = Fixture();
            var request = h.Start();
            var step = h.Steps(request).Single();
            h.Clock.Set(Overdue);
            var mine = h.Assignments(step.Id).Single(a => a.ApproverId == h.Manager.Id);
            using var barrier = new Barrier(2);
            void Meet(System.Data.Common.DbConnection _) => Assert.True(barrier.SignalAndWait(TimeSpan.FromSeconds(10)));
            var escalation = new ApprovalEscalationService(h.Provider, h.Model, h.Runtime, null, h.Clock) { BeforeGate = Meet };
            var decision = new ApprovalDecisionService(h.Provider, h.Model, h.Runtime, null, h.Clock) { BeforeGate = Meet };

            var escalating = Task.Run(() => escalation.EscalateDue());
            var deciding = Task.Run(() => decision.Decide(mine.Id, "Approved", "ok", h.CallerFor("Manager")));
            await Task.WhenAll(escalating, deciding).WaitAsync(TimeSpan.FromSeconds(30));
            var (escalated, decided) = (await escalating, await deciding);

            Assert.Empty(escalated.Failed);
            Assert.Equal(ApprovalDecisionStatus.Approved, decided.Status);
            AssertConsistent(h, request, step.Id);
            Assert.Equal(escalated.Escalated, h.EscalatedAudits(request)); // escalated first (1) or never (0)
            Assert.Equal(escalated.Escalated, h.EscalationAssignments(step.Id).Length);
        }
    }

    /// <summary>The invariants of every ordering: one decided step, the request approved once, at most one Escalated audit row,
    /// an escalation assignment only when the step escalated before it ended, and none left Pending on a step that is not Active.</summary>
    static void AssertConsistent(ApprovalEscalationRunFixture h, long request, long stepId)
    {
        var step = h.Steps(request).Single();
        Assert.Equal("Approved", step.Status);
        Assert.Equal("Approved", h.Request(request).Status);
        Assert.Equal("Active", h.ProductStatus());
        var escalations = h.EscalationAssignments(stepId);
        Assert.InRange(h.EscalatedAudits(request), 0, 1);
        Assert.Equal(h.EscalatedAudits(request) == 1, step.EscalatedAt is not null);
        Assert.Equal(step.EscalatedAt is not null ? 1 : 0, escalations.Length);
        Assert.DoesNotContain(h.Assignments(stepId), a => a.Status == "Pending");
        Assert.Equal(1, h.AuditRows(request).Count(r => r.Entry.Action == "Completed"));
    }
}
