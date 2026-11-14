using Karu.Data.Approvals;
using Karu.Metamodel;
using Xunit;

namespace Karu.Data.PostgreSql.Tests;

/// <summary>Group 10 (tasks 10.1, 10.2): the escalation service on the real database with a test clock.</summary>
public sealed class ApprovalEscalationTests
{
    static readonly DateTime Overdue = new(2026, 11, 15, 9, 1, 0, DateTimeKind.Utc);

    static ApprovalEscalationRunFixture Fixture(int products = 2, string? rule = null, bool adminSignedIn = true, bool escalate = true) =>
        new([ApprovalEscalationRunFixture.Step("ManagerReview", ApprovalRuleDef.Any, escalate)], products, rule, adminSignedIn);

    [PostgresFact]
    public void Overdue_step_escalates()
    {
        using var h = Fixture();
        var request = h.Start();
        var step = h.Steps(request).Single();
        h.Clock.Set(Overdue);

        var run = h.Service.EscalateDue();

        Assert.Equal((1, 0), (run.Escalated, run.Waiting));
        Assert.Empty(run.Failed);
        var assignments = h.Assignments(step.Id);
        Assert.Equal(3, assignments.Length);
        var added = Assert.Single(assignments, a => a.Source == "Escalation");
        Assert.Equal(h.Admin!.Id, added.ApproverId);
        Assert.Equal("Pending", added.Status);
        Assert.All(assignments.Where(a => a.Source == "Approver"), a => Assert.Equal("Pending", a.Status));
        var after = h.Steps(request).Single();
        Assert.Equal("Active", after.Status);
        Assert.Equal(Overdue, after.EscalatedAt);
        Assert.Equal(1, h.Signal.Wakes);
    }

    [PostgresFact]
    public void A_step_that_is_not_yet_due_is_left_alone()
    {
        using var h = Fixture();
        var request = h.Start();
        h.Clock.Set(new DateTime(2026, 11, 15, 8, 59, 0, DateTimeKind.Utc));
        Assert.Equal(0, h.Service.EscalateDue().Escalated);
        Assert.Null(h.Steps(request).Single().EscalatedAt);
        Assert.Equal(0, h.EscalatedAudits(request));
    }

    [PostgresFact]
    public void A_step_without_escalate_never_escalates()
    {
        using var h = Fixture(escalate: false);
        var request = h.Start();
        h.Clock.Set(Overdue.AddDays(30));
        var run = h.Service.EscalateDue();
        Assert.Equal(0, run.Escalated + run.Waiting + run.Failed.Count);
        Assert.Equal(0, h.EscalatedAudits(request));
    }

    [PostgresFact]
    public void Second_run_does_nothing()
    {
        using var h = Fixture(rule: "approvers");
        var request = h.Start();
        var step = h.Steps(request).Single();
        h.Clock.Set(Overdue);
        Assert.Equal(1, h.Service.EscalateDue().Escalated);
        var assignments = h.Assignments(step.Id).Length;
        var audits = h.AuditRows(request).Length;
        var notifications = h.Count("karu_notification");
        var wakes = h.Signal.Wakes;

        h.Clock.Advance(TimeSpan.FromMinutes(1));
        var second = h.Service.EscalateDue();

        Assert.Equal(0, second.Escalated + second.Waiting + second.Failed.Count);
        Assert.Equal(assignments, h.Assignments(step.Id).Length);
        Assert.Equal(audits, h.AuditRows(request).Length);
        Assert.Equal(notifications, h.Count("karu_notification"));
        Assert.Equal(wakes, h.Signal.Wakes);
    }

    [PostgresFact]
    public void Step_decided_in_time_is_not_escalated_audited_or_notified()
    {
        using var h = Fixture(rule: "approvers");
        var request = h.Start();
        var step = h.Steps(request).Single();
        h.Clock.Set(new DateTime(2026, 11, 14, 10, 0, 0, DateTimeKind.Utc));
        var mine = h.Assignments(step.Id).Single(a => a.ApproverId == h.Manager.Id);
        Assert.Equal(ApprovalDecisionStatus.Approved, h.Decisions.Decide(mine.Id, "Approved", "ok", h.CallerFor("Manager")).Status);
        var audits = h.AuditRows(request).Length;
        var wakes = h.Signal.Wakes; // the decision itself woke the signal

        h.Clock.Set(new DateTime(2026, 11, 16, 0, 0, 0, DateTimeKind.Utc));
        var run = h.Service.EscalateDue();

        Assert.Equal(0, run.Escalated + run.Waiting + run.Failed.Count);
        Assert.Empty(h.EscalationAssignments(step.Id));
        Assert.Equal(0, h.EscalatedAudits(request));
        Assert.Equal(audits, h.AuditRows(request).Length);
        Assert.Equal(0, h.Count("karu_notification"));
        Assert.Equal(wakes, h.Signal.Wakes);
    }

    [PostgresFact]
    public void Run_of_an_older_model_is_not_escalated()
    {
        using var h = Fixture();
        var request = h.Start();
        var step = h.Steps(request).Single();
        h.Clock.Set(Overdue);

        var newer = h.ServiceFor("another-commit").EscalateDue();

        Assert.Equal(0, newer.Escalated + newer.Waiting + newer.Failed.Count);
        Assert.Empty(h.EscalationAssignments(step.Id));
        Assert.Null(h.Steps(request).Single().EscalatedAt);
        Assert.Equal(0, h.EscalatedAudits(request));
        Assert.Empty(h.Warnings);
        Assert.Equal(1, h.Service.EscalateDue().Escalated); // the matching commit still escalates it
    }

    [PostgresTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_cancelled_request_is_not_escalated(bool stepsCancelledToo)
    {
        using var h = Fixture();
        var request = h.Start();
        var step = h.Steps(request).Single();
        h.Cancel(request, stepsCancelledToo);
        h.Clock.Set(Overdue);

        var run = h.Service.EscalateDue();

        Assert.Equal(0, run.Escalated + run.Waiting + run.Failed.Count);
        Assert.Empty(h.EscalationAssignments(step.Id));
        Assert.Equal(0, h.EscalatedAudits(request));
        Assert.Empty(h.Warnings);
    }

    [PostgresFact]
    public void One_run_takes_at_most_100_steps_oldest_due_first()
    {
        using var h = Fixture(products: 101);
        var requests = new List<long>();
        for (var i = 1; i <= 101; i++)
        {
            requests.Add(h.Start(i));
            h.Clock.Advance(TimeSpan.FromMinutes(1)); // each step falls due one minute after the previous one
        }
        h.Clock.Set(Overdue.AddDays(10));

        var first = h.Service.EscalateDue();

        Assert.Equal(100, first.Escalated);
        Assert.Empty(first.Failed);
        Assert.All(requests.Take(100), r => Assert.NotNull(h.Steps(r).Single().EscalatedAt));
        Assert.Null(h.Steps(requests[100]).Single().EscalatedAt); // the newest due step waits one run
        Assert.Equal(0, h.EscalatedAudits(requests[100]));

        var second = h.Service.EscalateDue();
        Assert.Equal(1, second.Escalated);
        Assert.NotNull(h.Steps(requests[100]).Single().EscalatedAt);
        Assert.Equal(0, h.Service.EscalateDue().Escalated);
    }

    [PostgresFact]
    public void Escalated_audit_row_is_a_System_entry_without_user_or_assignment()
    {
        using var h = Fixture();
        var request = h.Start();
        h.Clock.Set(Overdue);
        h.Service.EscalateDue();

        var entry = Assert.Single(h.AuditRows(request), r => r.Entry.Action == "Escalated").Entry;
        Assert.Equal(request, entry.RequestId);
        Assert.Null(entry.AssignmentId);
        Assert.Null(entry.ActorId);
        Assert.Equal("System", entry.ActorKind);
        Assert.Null(entry.Comment);
        Assert.Null(entry.CommandName);
        Assert.Equal("escalation-commit", entry.RequestModelCommit);
        Assert.Equal("escalation-commit", entry.ExecutionModelCommit);
        Assert.Equal(Overdue, entry.OccurredAt);
    }

    [PostgresFact]
    public void No_Admin_has_signed_in_warns_once_then_escalates_when_one_does()
    {
        using var h = Fixture(adminSignedIn: false);
        var request = h.Start();
        var step = h.Steps(request).Single();
        h.Clock.Set(Overdue);
        var assignments = h.Assignments(step.Id).Length;
        var audits = h.AuditRows(request).Length;

        var first = h.Service.EscalateDue();
        h.Clock.Advance(TimeSpan.FromMinutes(1));
        var second = h.Service.EscalateDue();

        Assert.Equal((0, 1), (first.Escalated, first.Waiting));
        Assert.Equal((0, 1), (second.Escalated, second.Waiting));
        Assert.Equal(assignments, h.Assignments(step.Id).Length);
        Assert.Equal(audits, h.AuditRows(request).Length);
        Assert.Null(h.Steps(request).Single().EscalatedAt);
        Assert.Equal(0, h.Signal.Wakes);
        Assert.Equal([$"Step {step.Id} (Review.ManagerReview) is overdue, but no signed-in user with role Admin can be added; escalation is tried again on the next run."], h.Warnings);

        var owner = h.SignIn("owner", "Admin");
        h.Clock.Advance(TimeSpan.FromMinutes(1));
        var third = h.Service.EscalateDue();

        Assert.Equal((1, 0), (third.Escalated, third.Waiting));
        Assert.Equal(owner.Id, Assert.Single(h.EscalationAssignments(step.Id)).ApproverId);
        Assert.Single(h.Warnings);
    }

    [PostgresFact]
    public void Admin_already_an_approver_keeps_the_original_assignment_and_only_new_users_are_added()
    {
        using var h = Fixture();
        h.Configure("dev:Admin", "Admin", "Manager", "Reader"); // Admin is also a Manager: an original approver
        var request = h.Start();
        var step = h.Steps(request).Single();
        var original = h.Assignments(step.Id).Single(a => a.ApproverId == h.Admin!.Id);
        Assert.Equal("Approver", original.Source);
        var owner = h.SignIn("owner", "Admin");
        h.Clock.Set(Overdue);

        var run = h.Service.EscalateDue();

        Assert.Equal(1, run.Escalated);
        var added = Assert.Single(h.EscalationAssignments(step.Id));
        Assert.Equal(owner.Id, added.ApproverId);
        Assert.Equal(original, h.Assignments(step.Id).Single(a => a.Id == original.Id));
    }

    [PostgresFact]
    public void When_every_escalation_candidate_already_holds_an_assignment_the_step_waits()
    {
        using var h = Fixture();
        h.Configure("dev:Admin", "Admin", "Manager", "Reader");
        var request = h.Start();
        h.Clock.Set(Overdue);

        var run = h.Service.EscalateDue();

        Assert.Equal((0, 1), (run.Escalated, run.Waiting));
        Assert.Empty(h.EscalationAssignments(h.Steps(request).Single().Id));
        Assert.Null(h.Steps(request).Single().EscalatedAt);
    }

    [PostgresFact]
    public void Failure_summary_lists_the_failed_step_ids_and_the_first_error()
    {
        var run = new EscalationRun(1, 0,
        [
            new EscalationFailure(12, new InvalidOperationException("boom")),
            new EscalationFailure(15, new ArgumentException("later")),
        ]);

        Assert.True(run.HasWork);
        Assert.Equal("Escalation failed for 2 steps: 12, 15. First error: InvalidOperationException: boom", run.FailureSummary());
        var thrown = Assert.Throws<EscalationFailedException>(run.ThrowIfFailed);
        Assert.Equal(run.FailureSummary(), thrown.Message);
        Assert.IsType<InvalidOperationException>(thrown.InnerException);
    }

    [PostgresFact]
    public void Failure_summary_for_one_step_unwraps_aggregates_and_stays_within_1000_characters()
    {
        var one = new EscalationRun(0, 0, [new EscalationFailure(7, new AggregateException(new InvalidOperationException("inner"), new Exception("other")))]);
        Assert.Equal("Escalation failed for 1 step: 7. First error: InvalidOperationException: inner", one.FailureSummary());
        var long_ = new EscalationRun(0, 0, [new EscalationFailure(7, new InvalidOperationException(new string('x', 3000)))]);
        Assert.Equal(1000, long_.FailureSummary()!.Length);
    }

    [PostgresFact]
    public void A_run_without_failures_has_no_summary_and_work_only_when_something_escalated()
    {
        Assert.Null(new EscalationRun(0, 3, []).FailureSummary());
        new EscalationRun(0, 3, []).ThrowIfFailed();
        Assert.False(new EscalationRun(0, 3, []).HasWork);
        Assert.True(new EscalationRun(1, 0, []).HasWork);
    }
}
