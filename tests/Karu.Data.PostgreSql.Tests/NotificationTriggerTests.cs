using Dapper;
using Karu.Data.Approvals;
using Karu.Data.Commands;
using Karu.Data.Records;

namespace Karu.Data.PostgreSql.Tests;

/// <summary>
/// add-notifications group 7 on PostgreSQL (tasks 7.1, 7.2, 7.4; design D7): event and approval triggers fire their rules in
/// the write's transaction, in order, and the delivery signal wakes after each successful commit. Twin of the SQLite project's class.
/// </summary>
[Collection("Approval writer gate")]
public class NotificationTriggerTests
{
    // 7.1 Event triggers.

    /// <summary>notifications "Repricing notifies Sales", rules after subscribers, in model order, and a subscriber's nested
    /// event firing its own rule first: the Stamped rule (fired inside the subscriber's dispatch) precedes both Repriced
    /// rules; sales1 comes before the managers because RepricedSales precedes RepricedManagers; ghost never signed in.</summary>
    [PostgresFact]
    public void Repricing_notifies_sales_and_managers_after_the_subscriber_in_model_order()
    {
        using var f = new NotificationTriggerFixture();

        var result = f.Run("Reprice", 1, """{"price":120.5}""");

        Assert.Equal(CommandStatus.Ok, result.Status);
        Assert.Equal(
        [
            "StampedSales → sales1: Stamped NT-1",
            "RepricedSales → sales1: Product NT-1 repriced to 120.50",
            "RepricedManagers → mgr1: Product NT-1 repriced to 120.50",
            "RepricedManagers → mgr2: Product NT-1 repriced to 120.50",
        ], f.Lines());
        Assert.Equal(["Catalogue.Notice"], f.Invocations);
        var first = f.Notifications()[1];
        Assert.Equal(("Catalogue.Product", 1L, "catalogue.notifications.repricedSales"), (first.Entity, first.RecordId, first.Key));
        Assert.Equal(f.Count("karu_notification"), f.Count("karu_notification_delivery"));
        Assert.Equal(f.Count("karu_notification"), f.Count("karu_notification_delivery WHERE status = 'Sent' AND attempts = 1"));
    }

    /// <summary>notifications "Event without subscribers": the rule fires without a subscriber, and without an invoker.</summary>
    [PostgresFact]
    public void Event_without_subscribers_fires_its_rule_even_without_an_invoker()
    {
        using var f = new NotificationTriggerFixture();
        var noInvoker = new CommandService(f.Provider, f.Model, null, null, f.Runtime);

        var result = f.Run("Ping", 1, service: noInvoker);

        Assert.Equal(CommandStatus.Ok, result.Status);
        Assert.Equal(["QuietSales → sales1: Quiet NT-1"], f.Lines());
        Assert.Empty(f.Invocations);
    }

    /// <summary>notifications "Event triggers": a delete command's event passes the record as it was before the delete.</summary>
    [PostgresFact]
    public void Delete_command_event_uses_the_record_before()
    {
        using var f = new NotificationTriggerFixture();

        var deleted = f.Records.Delete(f.Product, 1, f.CallerFor("mgr1"));

        Assert.True(deleted.IsDeleted);
        Assert.True(f.Business(1).Deleted);
        Assert.Equal(
        [
            "RemovedManagers → mgr1: Removed NT-1 (Lamp) at 100.00",
            "RemovedManagers → mgr2: Removed NT-1 (Lamp) at 100.00",
        ], f.Lines());
        Assert.All(f.Notifications(), n => Assert.Equal(("Catalogue.Product", (long?)1), (n.Entity, n.RecordId)));
    }

    /// <summary>notifications "Event triggers": implicit update fires no rule.</summary>
    [PostgresFact]
    public void Implicit_update_fires_no_rule()
    {
        using var f = new NotificationTriggerFixture();

        var updated = f.Records.Update(f.Product, 1,
            System.Text.Json.JsonDocument.Parse("""{"sku":"NT-1","name":"Renamed","price":5}""").RootElement.Clone(), f.CallerFor("mgr1"));

        Assert.True(updated.IsValid);
        Assert.Empty(f.Notifications());
    }

    /// <summary>notifications "Services without the runtime platform context write none": a standalone service runs the
    /// command and its subscribers but writes no notification.</summary>
    [PostgresFact]
    public void Standalone_service_writes_no_notification()
    {
        using var f = new NotificationTriggerFixture();

        var result = f.Run("Reprice", 1, """{"price":120.5}""", service: new CommandService(f.Provider, f.Model, null, f, null));

        Assert.Equal(CommandStatus.Ok, result.Status);
        Assert.Empty(f.Notifications());
        Assert.Equal(120.50m, f.Business(1).Price);
        Assert.Equal(0, f.Signal.Wakes);
    }

    // 7.2 Approval triggers.

    /// <summary>notifications "Step activation": the creation activates ManagerReview; both Managers (the creator included)
    /// get the unfiltered and the ManagerReview rule, committed with the product; the step filter keeps FinanceReview out.</summary>
    [PostgresFact]
    public void Step_activation_notifies_the_approvers_with_the_step_filter()
    {
        using var f = new NotificationTriggerFixture();

        var id = f.CreateOk("NT-2");

        Assert.Equal(
        [
            "AwaitsAny → mgr1: Product NT-2 awaits your approval",
            "AwaitsAny → mgr2: Product NT-2 awaits your approval",
            "AwaitsManager → mgr1: Manager step of NT-2",
            "AwaitsManager → mgr2: Manager step of NT-2",
            "CheckedFinance → fin1: Checked NT-2",
        ], f.Lines());
        Assert.All(f.Notifications(), n => Assert.Equal(("Catalogue.Product", (long?)id), (n.Entity, n.RecordId)));
        Assert.Equal("catalogue.notifications.awaitsAny", f.Notifications()[0].Key);
    }

    /// <summary>`requested` for the second step after a decision, `decided` before it, the approver of step two only.</summary>
    [PostgresFact]
    public void Requested_fires_for_the_second_step_after_the_first_decision()
    {
        using var f = new NotificationTriggerFixture();
        var id = f.CreateOk("NT-2");
        var request = f.Request(id);
        var before = f.Notifications().Count;

        f.Decide(request, "mgr2");

        Assert.Equal(
        [
            "DecidedAny → mgr1: Decision on NT-2",
            "AwaitsAny → fin1: Product NT-2 awaits your approval",
            "AwaitsFinance → fin1: Finance step of NT-2",
        ], f.Lines().Skip(before).ToList());
    }

    /// <summary>`decided` on approve and `completed` after the completion command (status Active), requester only, and the
    /// `decided` rule with step FinanceReview fires for that step only.</summary>
    [PostgresFact]
    public void Final_approval_fires_decided_and_completed_after_the_completion_command()
    {
        using var f = new NotificationTriggerFixture();
        var request = f.Request(f.CreateOk("NT-2"));
        f.Decide(request, "mgr2");
        var before = f.Notifications().Count;

        var result = f.Decide(request, "fin1");

        Assert.Equal(ApprovalDecisionStatus.Approved, result.Status);
        Assert.Equal(
        [
            "DecidedAny → mgr1: Decision on NT-2",
            "DecidedFinance → sales1: Finance decided NT-2",
            "Done → mgr1: Product NT-2 is Active",
        ], f.Lines().Skip(before).ToList());
    }

    /// <summary>`decided` on reject too; the run ends, so no step two is requested, and `completed` reads the record the
    /// rejection command left (still Draft).</summary>
    [PostgresFact]
    public void Rejection_fires_decided_and_completed()
    {
        using var f = new NotificationTriggerFixture();
        var request = f.Request(f.CreateOk("NT-3"));
        var before = f.Notifications().Count;

        var result = f.Decide(request, "mgr2", "Rejected", "no");

        Assert.Equal(ApprovalDecisionStatus.Rejected, result.Status);
        Assert.Equal(
        [
            "DecidedAny → mgr1: Decision on NT-3",
            "Done → mgr1: Product NT-3 is Draft",
        ], f.Lines().Skip(before).ToList());
    }

    /// <summary>notifications "Every step skipped": only the `completed` rule fires, no `requested`.</summary>
    [PostgresFact]
    public void Every_step_skipped_fires_only_the_completed_rule()
    {
        using var f = new NotificationTriggerFixture(skipAll: true);

        f.CreateOk("NT-4");

        Assert.Equal(["Done → mgr1: Product NT-4 is Active", "CheckedFinance → fin1: Checked NT-4"], f.Lines());
    }

    // 7.4 Wake-up.

    /// <summary>The signal is woken once per successful RootSave commit (create, command, delete), after the commit: the
    /// probe on a fresh connection already sees the committed notifications.</summary>
    [PostgresFact]
    public void Signal_wakes_after_each_successful_root_save_commit()
    {
        using var f = new NotificationTriggerFixture();

        f.CreateOk("NT-2");
        var afterCreate = f.CommittedNotifications();
        f.Run("Reprice", 1, """{"price":120.5}""");
        var afterCommand = f.CommittedNotifications();
        f.Records.Delete(f.Product, 1, f.CallerFor("mgr1"));
        var afterDelete = f.CommittedNotifications();

        Assert.Equal([afterCreate, afterCommand, afterDelete], f.Signal.Probes);
        Assert.True(afterCreate > 0 && afterCommand > afterCreate && afterDelete > afterCommand);
    }

    /// <summary>A command that writes no notification still wakes (waking is cheap; no per-scope flag).</summary>
    [PostgresFact]
    public void Signal_wakes_even_when_nothing_was_notified()
    {
        using var f = new NotificationTriggerFixture();

        f.Records.Update(f.Product, 1, System.Text.Json.JsonDocument.Parse("""{"sku":"NT-1","name":"Renamed","price":5}""").RootElement.Clone(), f.CallerFor("mgr1"));

        Assert.Equal([0L], f.Signal.Probes);
    }

    /// <summary>A decision wakes the signal after its commit, once.</summary>
    [PostgresFact]
    public void Signal_wakes_after_a_decision_commit()
    {
        using var f = new NotificationTriggerFixture();
        var request = f.Request(f.CreateOk("NT-2"));
        var wakes = f.Signal.Wakes;

        f.Decide(request, "mgr2");

        Assert.Equal(wakes + 1, f.Signal.Wakes);
        Assert.Equal(f.CommittedNotifications(), f.Signal.Probes[^1]);
    }

    /// <summary>A refused, invalid or not-found write never wakes the signal.</summary>
    [PostgresFact]
    public void Signal_does_not_wake_for_a_refused_write()
    {
        using var f = new NotificationTriggerFixture();

        Assert.Equal(CommandStatus.Invalid, f.Run("Refuse", 1).Status);
        Assert.Equal(CommandStatus.NotFound, f.Run("Ping", 99).Status);
        Assert.False(f.Create("REFUSE").IsValid);

        Assert.Equal(0, f.Signal.Wakes);
    }
}
