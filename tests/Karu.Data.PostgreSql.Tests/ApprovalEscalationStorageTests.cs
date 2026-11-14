using Dapper;
using Karu.Data.Approvals;
using Xunit;

namespace Karu.Data.PostgreSql.Tests;

public sealed class ApprovalEscalationStorageTests
{
    static readonly DateTime Now = new(2026, 11, 13, 9, 0, 0, 0, DateTimeKind.Utc);
    static readonly ApprovalStepCreate[] Steps = [new(1, "Manager", "any", "Role", "Manager"), new(2, "Finance", "any", "Role", "Finance")];

    static (ApprovalRepository Repo, long Request, IReadOnlyList<ApprovalStep> Steps) Create(ApprovalRepositoryFixture db, System.Data.Common.DbConnection c, System.Data.Common.DbTransaction t, long record = 1)
    {
        var repo = new ApprovalRepository(db.Provider);
        var id = repo.CreateRequest(c, t, new(db.DefinitionId, record, "Pending", "commit-A", db.UserId, Now, "status", "Draft"), Steps);
        return (repo, id, repo.Steps(c, t, id));
    }

    [PostgresFact]
    public void New_steps_and_assignments_have_no_escalation_and_the_approver_source()
    {
        using var db = new ApprovalRepositoryFixture();
        using var c = db.Open();
        using var t = c.BeginTransaction();
        var (repo, _, steps) = Create(db, c, t);
        Assert.All(steps, s => { Assert.Null(s.EscalateAfter); Assert.Null(s.EscalateRole); Assert.Null(s.EscalateAt); Assert.Null(s.EscalatedAt); });
        var a = repo.AddAssignment(c, t, steps[0].Id, db.UserId);
        Assert.Equal("Approver", repo.GetAssignment(c, t, a)!.Source);
    }

    [PostgresFact]
    public void ActivateStep_stores_the_snapshot_and_the_due_time_in_UTC()
    {
        using var db = new ApprovalRepositoryFixture();
        using var c = db.Open();
        using var t = c.BeginTransaction();
        var (repo, _, steps) = Create(db, c, t);
        var due = Now.AddDays(2).AddTicks(9999);
        Assert.True(repo.ActivateStep(c, t, steps[0].Id, Now, new ApprovalStepEscalation("P2D", "Admin", due)));
        var step = repo.GetStep(c, t, steps[0].Id)!;
        Assert.Equal("Active", step.Status);
        Assert.Equal(Now, step.ActivatedAt);
        Assert.Equal("P2D", step.EscalateAfter);
        Assert.Equal("Admin", step.EscalateRole);
        Assert.Equal(Now.AddDays(2), step.EscalateAt);
        Assert.Equal(DateTimeKind.Utc, step.EscalateAt!.Value.Kind);
        Assert.Null(step.EscalatedAt);
        // A step without a snapshot stores none; a step that is not Waiting is a conflict.
        Assert.True(repo.ActivateStep(c, t, steps[1].Id, Now));
        var plain = repo.GetStep(c, t, steps[1].Id)!;
        Assert.Equal("Active", plain.Status);
        Assert.Null(plain.EscalateAfter); Assert.Null(plain.EscalateRole); Assert.Null(plain.EscalateAt);
        Assert.False(repo.ActivateStep(c, t, steps[1].Id, Now));
        Assert.False(repo.ActivateStep(c, t, steps[0].Id, Now, new ApprovalStepEscalation("P1D", "Admin", Now)));
        Assert.Equal("P2D", repo.GetStep(c, t, steps[0].Id)!.EscalateAfter);
    }

    [PostgresFact]
    public void AddAssignment_records_both_sources_and_refuses_others()
    {
        using var db = new ApprovalRepositoryFixture();
        using var c = db.Open();
        using var t = c.BeginTransaction();
        var (repo, _, steps) = Create(db, c, t);
        var approver = repo.AddAssignment(c, t, steps[0].Id, db.UserId, "Approver");
        var escalation = repo.AddAssignment(c, t, steps[0].Id, db.OtherUserId, "Escalation");
        var rows = repo.Assignments(c, t, steps[0].Id);
        Assert.Equal([approver, escalation], rows.Select(a => a.Id));
        Assert.Equal(["Approver", "Escalation"], rows.Select(a => a.Source));
        Assert.Throws<ArgumentException>(() => repo.AddAssignment(c, t, steps[1].Id, db.UserId, "Delegate"));
    }

    [PostgresFact]
    public void MarkEscalated_is_true_once_then_false_and_false_on_a_step_that_is_not_active()
    {
        using var db = new ApprovalRepositoryFixture();
        using var c = db.Open();
        using var t = c.BeginTransaction();
        var (repo, _, steps) = Create(db, c, t);
        var later = Now.AddDays(3).AddTicks(5);
        Assert.False(repo.MarkEscalated(c, t, steps[0].Id, later)); // Waiting
        repo.ActivateStep(c, t, steps[0].Id, Now, new ApprovalStepEscalation("P2D", "Admin", Now.AddDays(2)));
        Assert.True(repo.MarkEscalated(c, t, steps[0].Id, later));
        Assert.Equal(Now.AddDays(3), repo.GetStep(c, t, steps[0].Id)!.EscalatedAt);
        Assert.False(repo.MarkEscalated(c, t, steps[0].Id, later));
        // Active but without a snapshot: nothing to mark.
        repo.ActivateStep(c, t, steps[1].Id, Now);
        Assert.False(repo.MarkEscalated(c, t, steps[1].Id, later));
        // Approved step: false.
        Assert.True(repo.TransitionStep(c, t, steps[1].Id, "Active", "Approved", later));
        Assert.False(repo.MarkEscalated(c, t, steps[1].Id, later));
        Assert.False(repo.MarkEscalated(c, t, 99999, later));
    }

    [PostgresFact]
    public void DueSteps_orders_by_due_time_then_id_applies_the_limit_and_the_inclusive_boundary()
    {
        using var db = new ApprovalRepositoryFixture();
        using var c = db.Open();
        using var t = c.BeginTransaction();
        var repo = new ApprovalRepository(db.Provider);
        var activated = new List<(long Step, DateTime Due)>();
        // Three requests: due at +3h, +1h, +1h (tie broken by step id), plus an escalated, a not-yet-due and a snapshot-free step.
        foreach (var (record, hours) in new[] { (1L, 3), (2L, 1), (3L, 1), (4L, 1), (5L, 9) })
        {
            var id = repo.CreateRequest(c, t, new(db.DefinitionId, record, "Pending", "commit-A", db.UserId, Now, "status", "Draft"), [Steps[0]]);
            var step = repo.Steps(c, t, id)[0];
            var due = Now.AddHours(hours);
            repo.ActivateStep(c, t, step.Id, Now, new ApprovalStepEscalation("PT1H", "Admin", due));
            activated.Add((step.Id, due));
        }
        var plain = repo.CreateRequest(c, t, new(db.DefinitionId, 6, "Pending", "commit-A", db.UserId, Now, "status", "Draft"), [Steps[0]]);
        repo.ActivateStep(c, t, repo.Steps(c, t, plain)[0].Id, Now);
        repo.MarkEscalated(c, t, activated[3].Step, Now.AddHours(2)); // record 4 already escalated

        var due2h = repo.DueSteps(c, t, Now.AddHours(2), 10);
        Assert.Equal([activated[1].Step, activated[2].Step], due2h.Select(s => s.Id));
        Assert.Equal([activated[1].Step, activated[2].Step, activated[0].Step], repo.DueSteps(c, t, Now.AddHours(3), 10).Select(s => s.Id));
        Assert.Equal([activated[1].Step], repo.DueSteps(c, t, Now.AddHours(3), 1).Select(s => s.Id));
        // Boundary: escalate_at <= now is due, one millisecond earlier is not.
        Assert.Contains(activated[1].Step, repo.DueSteps(c, t, Now.AddHours(1), 10).Select(s => s.Id));
        Assert.Empty(repo.DueSteps(c, t, Now.AddHours(1).AddMilliseconds(-1), 10));
        Assert.Throws<ArgumentOutOfRangeException>(() => repo.DueSteps(c, t, Now, 0));
    }

    [PostgresFact]
    public void DueSteps_skips_steps_that_are_no_longer_active()
    {
        using var db = new ApprovalRepositoryFixture();
        using var c = db.Open();
        using var t = c.BeginTransaction();
        var (repo, request, steps) = Create(db, c, t);
        repo.ActivateStep(c, t, steps[0].Id, Now, new ApprovalStepEscalation("PT1H", "Admin", Now.AddHours(1)));
        Assert.Single(repo.DueSteps(c, t, Now.AddHours(5), 10));
        Assert.True(repo.TransitionStep(c, t, steps[0].Id, "Active", "Approved", Now.AddHours(2)));
        Assert.Empty(repo.DueSteps(c, t, Now.AddHours(5), 10));
    }

    [PostgresFact]
    public void The_escalated_audit_action_is_accepted_and_unknown_ones_are_not()
    {
        using var db = new ApprovalRepositoryFixture();
        using var c = db.Open();
        using var t = c.BeginTransaction();
        var (_, request, _) = Create(db, c, t);
        var writer = new ApprovalAuditWriter(db.Provider);
        var id = writer.Append(c, t, new(request, null, ApprovalAuditWriter.Escalated, null, "System", null, null, null, null, "commit-A", "commit-A", Now));
        Assert.Equal("Escalated", writer.ReadForRequest(c, t, request).Single(r => r.Id == id).Entry.Action);
        Assert.Throws<ArgumentException>(() => writer.Append(c, t, new(request, null, "Reassigned", null, "System", null, null, null, null, "commit-A", "commit-A", Now)));
    }
}
