using Karu.Metamodel;
using Karu.Model.Diagnostics;

namespace Karu.Model.Tests;

/// <summary>The escalated approval event (add-jobs-and-escalation group 5, design D4 and D11): KARU818 and KARU819 on the
/// notifications-escalated fixture, whose ProductApproval has ManagerReview (escalates to Admin) and FinanceReview.</summary>
public class EscalatedTriggerTests
{
    const string Cat = NotificationFixture.Catalogue;
    const string Escalated = "notifications-escalated";

    [Fact]
    public void Escalated_trigger_loads_and_builds_with_its_step()
    {
        using var f = new NotificationFixture(Escalated);
        Assert.Empty(f.Load().Diagnostics);
        var model = MetamodelBuilder.Build(f.Dir).Model!;
        var rule = model.Notifications.Single(n => n.Name == "ProductOverdue");
        Assert.Equal(ApprovalNotificationEvent.Escalated, rule.Trigger.ApprovalEvent);
        Assert.Equal("ManagerReview", rule.Trigger.Step);
        Assert.Equal(NotificationRecipientKind.Approvers, rule.To.Kind);
        Assert.Null(model.Notifications.Single(n => n.Name == "ProductEscalatedToManagers").Trigger.Step);
        Assert.Equal(NotificationRecipientKind.Requester, model.Notifications.Single(n => n.Name == "ProductEscalatedToRequester").To.Kind);
        Assert.Equal(NotificationRecipientKind.Role, model.Notifications.Single(n => n.Name == "ProductEscalatedToManagers").To.Kind);
    }

    [Fact]
    public void A_step_that_does_not_escalate_lists_the_escalating_steps()
    {
        using var f = new NotificationFixture(Escalated);
        f.Edit(Cat, "event: escalated, step: ManagerReview", "event: escalated, step: FinanceReview");
        Assert.Equal("FinanceReview does not escalate; escalated applies to steps with escalate (ManagerReview).",
            f.Single(Codes.NotificationTrigger, Cat, "FinanceReview }").Message);
    }

    [Fact]
    public void A_step_that_does_not_escalate_says_none_when_no_step_does()
    {
        using var f = new NotificationFixture(Escalated);
        f.Edit(Cat, "        escalate: { after: P2D, to: { role: Admin } }\n", "");
        var errors = f.Errors(Codes.NotificationTrigger);
        Assert.Equal(4, errors.Count);   // three rules without a step, and ProductOverdue (event and step)
        Assert.Contains(errors, e => e.Message == "ManagerReview does not escalate; escalated applies to steps with escalate (none in ProductApproval).");
        Assert.Contains(errors, e => e.Message == "No step of ProductApproval escalates; add escalate to a step (ManagerReview, FinanceReview) to notify on escalated.");
    }

    [Fact]
    public void An_unknown_step_with_escalated_is_reported_as_unknown()
    {
        using var f = new NotificationFixture(Escalated);
        f.Edit(Cat, "event: escalated, step: ManagerReview", "event: escalated, step: Audit");
        Assert.Equal("ProductApproval has no step 'Audit'; its steps are ManagerReview, FinanceReview.",
            f.Single(Codes.NotificationTrigger, Cat, "Audit").Message);
    }

    [Fact]
    public void Completed_with_a_step_and_an_unknown_event_use_the_new_texts()
    {
        using var f = new NotificationFixture(Escalated);
        f.Edit(Cat, "approval: ProductApproval, event: completed }", "approval: ProductApproval, event: completed, step: ManagerReview }");
        Assert.Equal("step applies to requested, decided and escalated only.",
            f.Single(Codes.NotificationTrigger, Cat, "ManagerReview }", 2).Message);

        using var g = new NotificationFixture(Escalated);
        g.Edit(Cat, "event: escalated, step: ManagerReview", "event: escalate, step: ManagerReview");
        Assert.Equal("'escalate' is not an approval event; use requested, decided, escalated or completed.",
            g.Single(Codes.NotificationTrigger, Cat, "escalate,").Message);
    }

    [Fact]
    public void Approvers_are_accepted_with_escalated_and_still_refused_with_completed()
    {
        using var f = new NotificationFixture(Escalated);
        Assert.Empty(f.Errors(Codes.NotificationRecipient));
        f.Edit(Cat, "to: { role: Manager }\n    message: { key: catalogue.notifications.productApprovalDone",
            "to: { approvers: true }\n    message: { key: catalogue.notifications.productApprovalDone");
        Assert.Equal("Approvers are told only when a step asks them; use approvers with event requested or escalated.",
            f.Single(Codes.NotificationRecipient, Cat, "approvers: true", 2).Message);
    }
}
