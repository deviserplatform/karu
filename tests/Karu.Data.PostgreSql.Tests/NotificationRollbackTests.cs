using Karu.Data.Approvals;
using Karu.Data.Commands;

namespace Karu.Data.PostgreSql.Tests;

/// <summary>
/// add-notifications group 7 on PostgreSQL (task 7.3; spec "Notifications in the business transaction"): a refused, invalid or
/// failed write or decision leaves no notification or delivery row and no wake-up. Twin of the SQLite project's class.
/// </summary>
[Collection("Approval writer gate")]
public class NotificationRollbackTests
{
    private static void AssertNone(NotificationTriggerFixture f)
    {
        Assert.Equal(0, f.Count("karu_notification"));
        Assert.Equal(0, f.Count("karu_notification_delivery"));
        Assert.Equal(0, f.Signal.Wakes);
    }

    /// <summary>notifications "Rolled-back decision notifies nobody": step two has no eligible user (422 approvalUnavailable
    /// in the API), so neither the `decided` nor the `requested` rule's rows survive and the assignments stay pending.</summary>
    [PostgresFact]
    public void Rolled_back_decision_notifies_nobody()
    {
        using var f = new NotificationTriggerFixture(finance: false);
        var product = f.CreateOk("NT-2");
        var request = f.Request(product);
        var lines = f.Lines();
        var deliveries = f.Count("karu_notification_delivery");
        var wakes = f.Signal.Wakes;
        Assert.Equal(4, lines.Count); // the step-one rules of the committed creation

        Assert.Throws<ApprovalUnavailableException>(() => f.Decide(request, "mgr2"));

        Assert.Equal(lines, f.Lines());
        Assert.Equal(deliveries, f.Count("karu_notification_delivery"));
        Assert.Equal(wakes, f.Signal.Wakes);
        Assert.Equal(2, f.PendingAssignments(request));
        Assert.Equal("Draft", f.Business(product).Status);
    }

    /// <summary>notifications "Subscriber failure after a notification": the first event's rules fired, the second event's
    /// subscriber refuses, so the command answers `subscriber` and nothing of it remains (price unchanged, no wake).</summary>
    [PostgresFact]
    public void Subscriber_failure_after_a_notification_leaves_nothing()
    {
        using var f = new NotificationTriggerFixture();

        var result = f.Run("RepriceThenRefuse", 1, """{"price":120.5}""");

        Assert.Equal(CommandStatus.Invalid, result.Status);
        Assert.Equal("subscriber", Assert.Single(result.Errors).Code);
        Assert.Equal(["Catalogue.Notice", "Catalogue.Refuser"], f.Invocations);
        Assert.Equal(100.00m, f.Business(1).Price);
        AssertNone(f);
    }

    /// <summary>A refused create (its Checked subscriber refuses) leaves no product, no approval run and no notification,
    /// although the approval's `requested` rules had fired before the event.</summary>
    [PostgresFact]
    public void Refused_create_leaves_no_run_and_no_notification()
    {
        using var f = new NotificationTriggerFixture();

        var created = f.Create("REFUSE");

        Assert.False(created.IsValid);
        Assert.Equal("subscriber", created.Errors[0].Code);
        Assert.Equal(1, f.Count("catalogue_product"));
        Assert.Equal(0, f.Count("karu_approval_request"));
        AssertNone(f);
    }

    /// <summary>notifications "Insert failure": the database refuses the notification insert, so the command fails and
    /// neither its record change nor any notification commits; the signal is not woken.</summary>
    [PostgresFact]
    public void Insert_failure_rolls_the_command_back()
    {
        using var f = new NotificationTriggerFixture();
        f.InstallInsertFailure();

        Assert.Throws<ApprovalFailedException>(() => f.Run("Reprice", 1, """{"price":120.5}"""));

        Assert.Equal(100.00m, f.Business(1).Price);
        AssertNone(f);
    }

    /// <summary>The same for an approval trigger on creation: no product, no run, no notification.</summary>
    [PostgresFact]
    public void Insert_failure_rolls_the_creation_and_its_approval_run_back()
    {
        using var f = new NotificationTriggerFixture();
        f.InstallInsertFailure();

        Assert.Throws<ApprovalFailedException>(() => f.Create("NT-2"));

        Assert.Equal(1, f.Count("catalogue_product"));
        Assert.Equal(0, f.Count("karu_approval_request"));
        AssertNone(f);
    }

    /// <summary>The same for a decision: the insert fails after the assignment was decided, so the decision is undone.</summary>
    [PostgresFact]
    public void Insert_failure_rolls_a_decision_back()
    {
        using var f = new NotificationTriggerFixture();
        var request = f.Request(f.CreateOk("NT-2"));
        var rows = f.Count("karu_notification");
        var wakes = f.Signal.Wakes;
        f.InstallInsertFailure();

        Assert.Throws<ApprovalFailedException>(() => f.Decide(request, "mgr2"));

        Assert.Equal(rows, f.Count("karu_notification"));
        Assert.Equal(wakes, f.Signal.Wakes);
        Assert.Equal(2, f.PendingAssignments(request));
    }
}
