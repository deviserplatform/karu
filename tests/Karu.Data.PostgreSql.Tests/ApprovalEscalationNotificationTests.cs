using Karu.Data.Approvals;
using Xunit;

namespace Karu.Data.PostgreSql.Tests;

/// <summary>Group 10 (task 10.4): the <c>escalated</c> notification rules fire from the escalation service, in its transaction,
/// and wake the delivery signal after the commit.</summary>
public sealed class ApprovalEscalationNotificationTests
{
    static readonly DateTime Overdue = new(2026, 11, 15, 9, 1, 0, DateTimeKind.Utc);

    static ApprovalEscalationRunFixture Fixture(string rule) =>
        new([ApprovalEscalationRunFixture.Step("ManagerReview", Karu.Metamodel.ApprovalRuleDef.Any)], 2, rule);

    [PostgresFact]
    public void Escalated_fires_once_for_each_signed_in_Manager()
    {
        using var h = Fixture("managers");
        var request = h.Start();
        h.Clock.Set(Overdue);

        Assert.Equal(1, h.Service.EscalateDue().Escalated);
        h.Clock.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal(0, h.Service.EscalateDue().Escalated);

        var lines = h.Notifications();
        Assert.Equal(["Manager", "manager"], lines.Select(l => l.Recipient).OrderBy(r => r, StringComparer.Ordinal).ToArray());
        Assert.All(lines, l => Assert.Equal(("Catalogue.OverdueManagers", "Original1 is overdue"), (l.Definition, l.Text)));
        Assert.Equal(1, h.EscalatedAudits(request));
    }

    [PostgresFact]
    public void Escalation_approvers_are_the_only_recipients_of_an_approvers_rule()
    {
        using var h = Fixture("approvers");
        h.Start();
        h.Clock.Set(Overdue);

        h.Service.EscalateDue();

        var line = Assert.Single(h.Notifications());
        Assert.Equal(("Catalogue.Overdue", "Admin", "Original1 is overdue for approval"), line); // not Manager or manager
    }

    [PostgresFact]
    public void Rows_are_written_in_the_escalations_transaction_and_the_signal_wakes_after_the_commit()
    {
        using var h = Fixture("approvers");
        h.Start();
        h.Clock.Set(Overdue);
        var seenInside = new List<(long Notifications, long Wakes, long Escalated)>();
        var service = new ApprovalEscalationService(h.Provider, h.Model, h.Runtime, null, h.Clock)
        {
            BeforeCommit = (connection, transaction) =>
            {
                using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = "SELECT COUNT(*) FROM karu_notification";
                var inside = Convert.ToInt64(command.ExecuteScalar());
                command.CommandText = "SELECT COUNT(*) FROM karu_approval_audit WHERE action = 'Escalated'";
                seenInside.Add((inside, h.Signal.Wakes, Convert.ToInt64(command.ExecuteScalar())));
            }
        };

        Assert.Equal(1, service.EscalateDue().Escalated);

        Assert.Equal([(1L, 0L, 1L)], seenInside); // written before the commit, no wake yet
        Assert.Equal([1L], h.Signal.Probes);      // the wake ran after the commit: its own connection saw the row
        Assert.Equal(1, h.Count("karu_notification"));
    }

    [PostgresFact]
    public void No_wake_when_nothing_was_escalated()
    {
        using var h = Fixture("approvers");
        h.Start();
        h.Clock.Set(Overdue.AddDays(-1));
        h.Service.EscalateDue();
        Assert.Equal(0, h.Signal.Wakes);
        Assert.Equal(0, h.Count("karu_notification"));
    }
}
