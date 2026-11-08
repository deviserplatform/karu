using System.Collections.Concurrent;
using System.Data.Common;
using Karu.Data.Approvals;
using Karu.Data.Commands;
using Karu.Data.Records;

namespace Karu.Data.PostgreSql.Tests;

[Collection("Approval writer gate")]
public sealed class ApprovalStateHookConcurrencyTests
{
    [PostgresTheory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task Actual_public_exit_or_delete_and_decision_serialize_on_two_real_connections(bool delete, bool decisionFirst)
    {
        using var h = new ApprovalHookFixture(); var request = h.Enter(); h.Seed.ResetObservations();
        var assignment = h.Seed.Assignments(request).Single(a => a.ApproverId == h.Seed.SignedIn[0].Id);
        using var inside = new ManualResetEventSlim(); using var opened = new ManualResetEventSlim(); using var release = new ManualResetEventSlim();
        var connections = new ConcurrentQueue<DbConnection>();
        void Opened(DbConnection c, bool decision)
        {
            Assert.Equal(System.Data.ConnectionState.Open, c.State); connections.Enqueue(c);
            if (decision != decisionFirst) opened.Set();
        }
        void HoldWinner()
        {
            inside.Set(); Assert.True(release.Wait(TimeSpan.FromSeconds(10)), "Release the transaction which actually owns the provider gate.");
        }
        var decisions = new ApprovalDecisionService(h.Seed.Provider, h.Model, h.Seed.Runtime, h)
        {
            BeforeGate = c => Opened(c, true),
            BeforeWrite = (c, t) => { h.Seed.Writes.Enqueue((c, t)); if (decisionFirst) HoldWinner(); }
        };
        var records = new RecordService(h.Seed.Provider, h.Model, h, h.Seed.Runtime)
        {
            BeforeGate = c => Opened(c, false), AfterGate = (_, _) => { if (!decisionFirst) HoldWinner(); }
        };
        var commands = new CommandService(h.Seed.Provider, h.Model, extensions: h, approvals: h.Seed.Runtime)
        {
            BeforeGate = c => Opened(c, false), AfterGate = (_, _) => { if (!decisionFirst) HoldWinner(); }
        };
        Task<Attempt> Start(bool decision) => Task.Run(() =>
        {
            if (decision)
            {
                try { return new Attempt(decisions.Decide(assignment.Id, "Approved", "winner", h.Seed.CallerFor()), null, null); }
                catch (ApprovalDecisionException error) { return new Attempt(null, error.Error, null); }
            }
            var status = delete ? records.Delete(h.Product, 1, h.Seed.CallerFor()).Status.ToString()
                : commands.Run(h.Model.FindCommand("catalogue", "Leave")!, 1, default, h.Seed.CallerFor()).Status.ToString();
            return new Attempt(null, null, status);
        });
        var first = Start(decisionFirst); Task<Attempt>? second = null;
        try
        {
            Assert.True(inside.Wait(TimeSpan.FromSeconds(5)), "First operation must own the real gate.");
            second = Start(!decisionFirst);
            Assert.True(opened.Wait(TimeSpan.FromSeconds(5)), "Loser must open a separate real connection before gate acquisition.");
            await Task.Delay(100); Assert.False(second.IsCompleted);
        }
        finally { release.Set(); }
        var results = await Task.WhenAll(first, second!).WaitAsync(TimeSpan.FromSeconds(15));
        Assert.Equal(2, connections.Count); Assert.NotSame(connections.First(), connections.Last());
        var decisionResult = results[decisionFirst ? 0 : 1]; var cancelResult = results[decisionFirst ? 1 : 0];
        Assert.Equal(delete ? "Deleted" : decisionFirst ? "NotAvailable" : "Ok", cancelResult.CancelStatus);
        Assert.Equal(decisionFirst ? "Approved" : "Cancelled", h.Seed.Request(request).Status);
        if (decisionFirst)
        {
            Assert.Equal(ApprovalDecisionStatus.Approved, decisionResult.Decision!.Status); Assert.Null(decisionResult.Error);
            Assert.Single(h.Seed.Invocations, i => i.Contract == "Catalogue.FinishHandler");
            Assert.Single(h.Seed.AuditRows(request), a => a.Entry.Action == "Completed");
            Assert.DoesNotContain(h.Seed.AuditRows(request), a => a.Entry.Action == "Cancelled");
            Assert.Equal(1, h.Seed.Business().Effects);
        }
        else
        {
            Assert.Null(decisionResult.Decision); Assert.Equal(ApprovalDecisionError.Conflict, decisionResult.Error);
            Assert.DoesNotContain(h.Seed.Invocations, i => i.Contract == "Catalogue.FinishHandler");
            Assert.DoesNotContain(h.Seed.AuditRows(request), a => a.Entry.Action is "Completed" or "Decided");
            Assert.Single(h.Seed.AuditRows(request), a => a.Entry.Action == "Cancelled");
            Assert.Equal(0, h.Seed.Business().Effects);
        }
        if (delete) Assert.Null(h.Records().Get(h.Product, 1));
        else Assert.Equal("Active", h.Records().Get(h.Product, 1)!["status"]);
    }

    private sealed record Attempt(ApprovalDecisionResult? Decision, ApprovalDecisionError? Error, string? CancelStatus);
}
