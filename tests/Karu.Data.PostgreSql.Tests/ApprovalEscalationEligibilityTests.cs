using Dapper;
using Karu.Data.Approvals;
using Karu.Data.Platform;
using Karu.Data.SqlKata;
using Karu.Metamodel;
using Xunit;

namespace Karu.Data.PostgreSql.Tests;

/// <summary>Design D9 eligibility: an escalation assignment needs the step's snapshotted escalation role in the owner's current
/// roles (any approver kind); an original assignment keeps the step's approver rule. Pending list, record canDecide and
/// the decision agree. The HTTP 403 for a decision is ApprovalDecisionError.Forbidden.</summary>
public sealed class ApprovalEscalationEligibilityTests
{
    static (ApprovalEscalationFixture H, long Request, ApprovalStep Step, long Escalation) Escalated()
    {
        var h = new ApprovalEscalationFixture(ApprovalEscalationFixture.Step("ManagerReview", ApprovalRuleDef.Any, "P2D", TimeSpan.FromDays(2)));
        var id = h.Start();
        var step = h.Steps(id).Single();
        h.Clock.Advance(TimeSpan.FromDays(3));
        return (h, id, step, h.Escalate(step.Id, h.Admin));
    }

    static ApprovalPendingService Pending(ApprovalEscalationFixture h) => new(h.Provider, h.Model, h.Runtime, h.Clock);
    static ApprovalRecordService Records(ApprovalEscalationFixture h) => new(h.Provider, h.Model, h.Runtime, h.Clock);
    static bool CanDecide(ApprovalEscalationFixture h, string user, long assignment) =>
        Records(h).For(h.CallerFor(user), h.Product, 1)!.Items.Single().Steps.Single().Assignments.Single(a => a.AssignmentId == assignment).CanDecide;

    [Fact]
    public void Escalation_owner_with_only_the_escalation_role_lists_sees_canDecide_and_decides()
    {
        var (h, id, step, escalation) = Escalated();
        using var _ = h;
        h.Configure("dev:Admin", "Admin"); // not the step's Manager role, and no Reader: Admin itself reads Product
        var page = Pending(h).List(h.CallerFor("Admin"));
        Assert.Equal(1, page.Total);
        var item = Assert.Single(page.Items);
        Assert.Equal(escalation, item.AssignmentId);
        Assert.Equal(id, item.RequestId);
        Assert.True(CanDecide(h, "Admin", escalation));
        Assert.False(CanDecide(h, "Manager", escalation));          // another user's escalation assignment
        Assert.False(CanDecide(h, "Admin", h.AssignmentOf(step.Id, h.Manager).Id)); // another user's original assignment
        Assert.True(CanDecide(h, "Manager", h.AssignmentOf(step.Id, h.Manager).Id));
        Assert.Empty(Pending(h).List(h.CallerFor("Manager"), 2, 1).Items); // paging: Manager has 1 item, page 2 is empty
        h.Service.Authorize(escalation, h.CallerFor("Admin"));
        Assert.Equal(ApprovalDecisionStatus.Approved, h.Service.Decide(escalation, "Approved", "late", h.CallerFor("Admin")).Status);
        Assert.Equal("Approved", h.Request(id).Status);
        Assert.Equal("Active", h.ProductStatus());
    }

    [Fact]
    public void Pending_total_and_paging_count_escalation_and_original_assignments_together()
    {
        var (h, _, step, escalation) = Escalated();
        using var _ = h;
        h.Configure("dev:Admin", "Admin", "Manager");
        h.Configure("dev:Manager", "Manager", "Reader");
        var admin = h.Users.Find("dev:Admin")!;
        h.AssignmentOf(step.Id, admin, "Escalation"); // sanity: the one escalation row belongs to Admin
        var first = Pending(h).List(h.CallerFor("Admin"), 1, 1);
        Assert.Equal(1, first.Total); Assert.Single(first.Items);
        Assert.Equal(escalation, first.Items[0].AssignmentId);
        Assert.Empty(Pending(h).List(h.CallerFor("Admin"), 2, 1).Items);
        Assert.Equal(1, Pending(h).List(h.CallerFor("Manager")).Total);
    }

    [Fact]
    public void Escalation_role_revoked_omits_the_assignment_and_forbids_the_decision()
    {
        var (h, id, step, escalation) = Escalated();
        using var _ = h;
        h.Configure("dev:Admin", "Reader"); // Admin revoked; Reader still reads the target
        var page = Pending(h).List(h.CallerFor("Admin"));
        Assert.Empty(page.Items); Assert.Equal(0, page.Total);
        Assert.False(CanDecide(h, "Admin", escalation));
        Assert.Equal(ApprovalDecisionError.Forbidden, Assert.Throws<ApprovalDecisionException>(() => h.Service.Authorize(escalation, h.CallerFor("Admin"))).Error);
        Assert.Equal(ApprovalDecisionError.Forbidden, Assert.Throws<ApprovalDecisionException>(() => h.Service.Decide(escalation, "Approved", "x", h.CallerFor("Admin"))).Error);
        Assert.Equal("Pending", h.Request(id).Status);
        Assert.Equal("Pending", h.AssignmentOf(step.Id, h.Admin, "Escalation").Status);
    }

    [Fact]
    public void The_step_role_does_not_make_an_escalation_assignment_eligible()
    {
        var (h, id, step, _) = Escalated();
        using var _ = h;
        var ops = h.Users.Upsert("dev:Ops", "Ops", null);
        h.Configure("dev:Ops", "Manager", "Reader");
        long assignment;
        using (var c = h.Open()) using (var t = c.BeginTransaction()) { assignment = h.Repository.AddAssignment(c, t, step.Id, ops.Id, "Escalation"); t.Commit(); }
        Assert.Empty(Pending(h).List(h.CallerFor("Ops")).Items);
        Assert.False(CanDecide(h, "Ops", assignment));
        Assert.Equal(ApprovalDecisionError.Forbidden, Assert.Throws<ApprovalDecisionException>(() => h.Service.Decide(assignment, "Approved", "x", h.CallerFor("Ops"))).Error);
        Assert.Equal("Pending", h.Request(id).Status);
    }

    [Fact]
    public void Escalation_assignment_on_a_resolver_step_needs_the_escalation_role()
    {
        var (h, _, step, escalation) = Escalated();
        using var _ = h;
        using (var c = h.Open()) c.Execute("UPDATE karu_approval_step SET approver_kind='Resolver', approver_role=NULL WHERE id=@id", new { id = step.Id });
        h.Configure("dev:Admin", "Admin");
        Assert.Equal(escalation, Assert.Single(Pending(h).List(h.CallerFor("Admin")).Items).AssignmentId);
        Assert.True(CanDecide(h, "Admin", escalation));
        h.Service.Authorize(escalation, h.CallerFor("Admin"));
        h.Configure("dev:Admin", "Reader");
        Assert.Empty(Pending(h).List(h.CallerFor("Admin")).Items);
        Assert.False(CanDecide(h, "Admin", escalation));
        Assert.Equal(ApprovalDecisionError.Forbidden, Assert.Throws<ApprovalDecisionException>(() => h.Service.Authorize(escalation, h.CallerFor("Admin"))).Error);
        // Original resolver assignments stay eligible without any role.
        h.Configure("dev:Manager", "Reader");
        Assert.Single(Pending(h).List(h.CallerFor("Manager")).Items);
    }

    [Fact]
    public void Escalation_role_changed_later_keeps_the_assignment_listed_and_the_decision_answers_modelChanged()
    {
        var (h, _, _, escalation) = Escalated();
        using var _ = h;
        var changed = new ApprovalStepDef("ManagerReview", ApprovalRuleDef.Any, new ApprovalApproverDef(ApprovalApproverKind.Role, "Manager"), null,
            new ApprovalEscalationDef(TimeSpan.FromDays(2), "P2D", "Finance"));
        var (model2, _, _) = ApprovalEscalationFixture.BuildModel([changed]);
        var runtime2 = new ApprovalRuntimeContext(h.Users, h, "changed-commit", name => "dev:" + name);
        var pending = new ApprovalPendingService(h.Provider, model2, runtime2, h.Clock);
        Assert.Equal(escalation, Assert.Single(pending.List(h.CallerFor("Admin")).Items).AssignmentId);
        var service = new ApprovalDecisionService(h.Provider, model2, runtime2, null, h.Clock);
        Assert.Equal(ApprovalDecisionError.ModelChanged, Assert.Throws<ApprovalDecisionException>(() => service.Decide(escalation, "Approved", "x", h.CallerFor("Admin"))).Error);
    }

    [Fact]
    public void Pending_sql_applies_the_source_aware_role_predicate_on_both_dialects()
    {
        var entity = new EntityDef("catalogue", "Product", []);
        foreach (var dialect in new[] { KataDialect.Sqlite, KataDialect.PostgreSql })
        {
            var compiled = new SqlKataQueryCompiler(dialect).Compile(new ApprovalPendingQuery(7, ["Admin"], [entity], 1, 25));
            var sql = compiled.Sql;
            Assert.Contains("a\".\"source\"", sql); Assert.Contains("s\".\"escalate_role\" IN", sql);
            Assert.Contains("\"approver_role\" IN", sql);
            Assert.Contains("Escalation", compiled.Parameters.Values); Assert.Contains("Approver", compiled.Parameters.Values);
            Assert.True(sql.IndexOf("source", StringComparison.Ordinal) < sql.IndexOf("escalate_role", StringComparison.Ordinal));
        }
    }
}
