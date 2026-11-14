using Dapper;
using Karu.Data.Approvals;
using Karu.Data.Records;
using Karu.Metamodel;
using Karu.Tests;
using Xunit;

namespace Karu.Data.PostgreSql.Tests;

public sealed class ApprovalClockTests
{
    static readonly DateTime T0 = ApprovalEscalationFixture.Start0;

    [PostgresFact]
    public void Request_step_assignment_and_audit_times_come_from_the_test_clock()
    {
        using var h = new ApprovalEscalationFixture(
            ApprovalEscalationFixture.Step("First", ApprovalRuleDef.Any),
            ApprovalEscalationFixture.Step("Second", ApprovalRuleDef.Any));
        var id = h.Start();
        Assert.Equal(T0, h.Request(id).RequestedAt);
        var first = h.Steps(id)[0];
        Assert.Equal(T0, first.ActivatedAt);

        h.Clock.Advance(TimeSpan.FromHours(5));
        var decided = h.AssignmentOf(first.Id, h.Manager);
        h.Service.Decide(decided.Id, "Approved", "ok", h.CallerFor("Manager"));
        var steps = h.Steps(id);
        Assert.Equal(T0.AddHours(5), steps[0].CompletedAt);
        Assert.Equal(T0.AddHours(5), steps[1].ActivatedAt);
        Assert.Equal(T0.AddHours(5), h.Assignments(first.Id).Single(a => a.Id == decided.Id).DecidedAt);

        h.Clock.Advance(TimeSpan.FromHours(1));
        h.Service.Decide(h.AssignmentOf(steps[1].Id, h.Manager).Id, "Approved", "ok", h.CallerFor("Manager"));
        var request = h.Request(id);
        Assert.Equal("Approved", request.Status);
        Assert.Equal(T0.AddHours(6), request.CompletedAt);
        var rows = h.AuditRows(id);
        Assert.Equal(T0, rows.First(r => r.Entry.Action == "Requested").Entry.OccurredAt);
        Assert.Equal(T0, rows.First(r => r.Entry.Action == "StepActivated").Entry.OccurredAt);
        Assert.Equal(T0.AddHours(5), rows.First(r => r.Entry.Action == "Decided").Entry.OccurredAt);
        Assert.Equal(T0.AddHours(6), rows.Single(r => r.Entry.Action == "Completed").Entry.OccurredAt);
        // The completion command's own rows (CommandExecuted/Record*) come from SavePipeline's AuditWrite, on the same clock.
        var completion = rows.Where(r => r.Entry.Action is not ("Requested" or "StepActivated" or "Decided" or "Completed")).ToList();
        Assert.NotEmpty(completion);
        Assert.All(completion, r => Assert.Equal(T0.AddHours(6), r.Entry.OccurredAt));
    }

    [PostgresFact]
    public void Cancellation_by_the_state_hooks_uses_the_pipeline_clock()
    {
        using var h = new ApprovalEscalationFixture(ApprovalEscalationFixture.Step("First", ApprovalRuleDef.Any));
        var id = h.Start();
        h.Clock.Advance(TimeSpan.FromDays(1));
        using var c = h.Open();
        using var tx = h.Provider.BeginWriteTransaction(c, ApprovalRuntimeContext.GateTimeout);
        var pipeline = new SavePipeline(h.Provider, h.Model, null, h.Clock);
        var scope = h.Runtime.Scope(c, tx, h.CallerFor("Manager"), pipeline);
        var before = pipeline.ApprovalHooks!.Before(scope, h.Product, 1);
        c.Execute("UPDATE catalogue_product SET status = 'Active' WHERE id = 1", transaction: tx);
        pipeline.ApprovalHooks.After(scope, h.Product, 1, before, "Finish");
        tx.Commit();
        var request = h.Request(id);
        Assert.Equal("Cancelled", request.Status);
        Assert.Equal(T0.AddDays(1), request.CompletedAt);
        Assert.Equal(T0.AddDays(1), h.AuditRows(id).Single(r => r.Entry.Action == "Cancelled").Entry.OccurredAt);
        Assert.Equal(T0.AddDays(1), h.Steps(id).Single().CompletedAt);
    }
}
