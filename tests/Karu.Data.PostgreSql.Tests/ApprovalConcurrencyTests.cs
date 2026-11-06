using System.Collections.Concurrent;
using System.Data.Common;
using Dapper;
using Karu.Data.Approvals;

namespace Karu.Data.PostgreSql.Tests;

[Collection("Approval writer gate")]
public sealed class ApprovalConcurrencyTests
{
    [PostgresTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Two_real_connections_racing_final_any_or_same_assignment_commit_exactly_one_completion(bool duplicate)
    {
        using var h = new ApprovalDecisionFixture();
        var request = h.Start();
        var assignments = h.Assignments(request);
        using var barrier = new Barrier(2);
        var connections = new ConcurrentQueue<DbConnection>();
        h.GateObserver = c =>
        {
            Assert.Equal(System.Data.ConnectionState.Open, c.State);
            connections.Enqueue(c);
            Assert.True(barrier.SignalAndWait(TimeSpan.FromSeconds(10)), "Both real connections must be open before either acquires the gate.");
        };
        var attempts = await Task.WhenAll(Enumerable.Range(0, 2).Select(index => Task.Run(() =>
        {
            var actor = duplicate ? 0 : index;
            var assignment = assignments.Single(a => a.ApproverId == h.SignedIn[actor].Id);
            try { return new Attempt(h.CreateService().Decide(assignment.Id, "Approved", "attempt " + index, h.CallerFor(actor)), null); }
            catch (ApprovalDecisionException failure) { return new Attempt(null, failure); }
        }))).WaitAsync(TimeSpan.FromSeconds(20));
        Assert.Equal(2, connections.Count);
        Assert.NotSame(connections.First(), connections.Last());
        var winner = Assert.Single(attempts, attempt => attempt.Result is not null).Result!;
        var loser = Assert.Single(attempts, attempt => attempt.Error is not null).Error!;
        Assert.Equal(ApprovalDecisionStatus.Approved, winner.Status);
        Assert.Equal(ApprovalDecisionError.Conflict, loser.Error);
        Assert.Equal("approvalNotPending", loser.Code);
        Assert.Equal("Approved", h.Request(request).Status);
        Assert.Single(h.Assignments(request), a => a.Status == "Approved");
        Assert.Single(h.Assignments(request), a => a.Status == "Cancelled");
        var deciding = h.Assignments(request).Single(a => a.Id == winner.AssignmentId);
        var actorName = h.SignedIn.Single(u => u.Id == deciding.ApproverId).DisplayName;
        var business = h.Business();
        Assert.Equal(("Active", deciding.Comment, actorName, 42L, 1), business);
        Assert.Equal(2, h.Writes.Count); // Completion and nested subscriber command, not a second root operation.
        Assert.Same(h.Writes.First().Connection, h.Writes.Last().Connection);
        Assert.Same(h.Writes.First().Transaction, h.Writes.Last().Transaction);
        Assert.Contains(connections, c => ReferenceEquals(c, h.Writes.First().Connection));
        Assert.Single(h.Invocations, invocation => invocation.Contract == "Catalogue.FinishHandler");
        Assert.Single(h.Invocations, invocation => invocation.Contract == "Catalogue.Subscriber");
        Assert.Single(h.Invocations, invocation => invocation.Contract == "Catalogue.After");
        var audit = h.AuditRows(request);
        Assert.Single(audit, row => row.Entry.Action == "Decided");
        Assert.Single(audit, row => row.Entry.Action == "CommandExecuted" && row.Entry.CommandName == "Catalogue.Finish");
        Assert.Single(audit, row => row.Entry.Action == "CommandExecuted" && row.Entry.CommandName == "Catalogue.Stamp");
        Assert.Single(audit, row => row.Entry.Action == "RecordCreated");
        Assert.Single(audit, row => row.Entry.Action == "Completed");
        Assert.All(audit.Skip(2), row => Assert.Equal(deciding.ApproverId, row.Entry.ActorId));
    }

    [PostgresTheory]
    [InlineData("role")]
    [InlineData("cancelled")]
    public async Task A_waiting_decision_observes_role_or_state_changes_committed_under_the_gate(string changed)
    {
        using var h = new ApprovalDecisionFixture();
        var request = h.Start();
        var own = h.Assignments(request).Single(a => a.ApproverId == h.SignedIn[0].Id);
        using var opened = new ManualResetEventSlim();
        h.GateObserver = _ => opened.Set();
        var directoryReads = 0;
        h.DirectoryObserver = _ => Interlocked.Increment(ref directoryReads);
        using var writer = h.Open();
        using var held = h.Provider.BeginWriteTransaction(writer, ApprovalRuntimeContext.GateTimeout);
        var worker = Task.Run(() =>
        {
            try { h.Service.Decide(own.Id, "Approved", "must not run", h.CallerFor()); return (ApprovalDecisionException?)null; }
            catch (ApprovalDecisionException failure) { return failure; }
        });
        Assert.True(opened.Wait(TimeSpan.FromSeconds(5)));
        await Task.Delay(100);
        Assert.False(worker.IsCompleted);
        Assert.Equal(0, Volatile.Read(ref directoryReads));
        if (changed == "role") h.Configure(h.SignedIn[0].Subject, "Reader");
        else
        {
            var step = h.Repository.Steps(writer, held, request).Single();
            h.Repository.CancelAssignments(writer, held, step.Id);
            h.Repository.CancelSteps(writer, held, request, DateTime.UtcNow);
            h.Repository.TransitionRequest(writer, held, request, "Pending", "Cancelled", DateTime.UtcNow);
            writer.Execute("UPDATE catalogue_product SET status='Active'", transaction: held);
        }
        held.Commit();
        var error = await worker.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.NotNull(error);
        Assert.Equal(changed == "role" ? ApprovalDecisionError.Forbidden : ApprovalDecisionError.Conflict, error.Error);
        Assert.True(Volatile.Read(ref directoryReads) > 0);
        Assert.Empty(h.Writes);
        Assert.Empty(h.Invocations);
        Assert.DoesNotContain(h.AuditRows(request), row => row.Entry.Action == "Decided" || row.Entry.Action == "Completed");
    }

    private sealed record Attempt(ApprovalDecisionResult? Result, ApprovalDecisionException? Error);
}
