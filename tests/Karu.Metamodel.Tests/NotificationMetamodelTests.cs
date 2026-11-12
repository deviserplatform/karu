using Karu.Metamodel;
using Karu.Metamodel.Infra;

namespace Karu.Metamodel.Tests;

/// <summary>The notification types of add-notifications group 1 (design D3).</summary>
public class NotificationMetamodelTests
{
    static NotificationDef Rule(string name, string feature, NotificationTriggerDef trigger, NotificationRecipientDef? to = null, string? renamedFrom = null) =>
        new(name, feature, trigger, to ?? new(NotificationRecipientKind.Role, "Sales"), new Label("k.notifications.x", "Text {a} {b}"), ["a", "b"], renamedFrom);

    static NotificationTriggerDef OnEvent(string source) => new(NotificationTriggerKind.Event, source);
    static NotificationTriggerDef OnApproval(string source, ApprovalNotificationEvent e, string? step = null) => new(NotificationTriggerKind.Approval, source, e, step);

    [Fact]
    public void Trigger_constructor_keeps_a_valid_shape()
    {
        var t = OnApproval("Catalogue.ProductApproval", ApprovalNotificationEvent.Requested, "ManagerReview");
        Assert.Equal((NotificationTriggerKind.Approval, "Catalogue.ProductApproval", ApprovalNotificationEvent.Requested, "ManagerReview"),
            (t.Kind, t.Source, t.ApprovalEvent, t.Step));
        var e = OnEvent("Catalogue.ProductRepriced");
        Assert.Null(e.ApprovalEvent);
        Assert.Null(e.Step);
    }

    [Fact]
    public void Trigger_constructor_refuses_impossible_shapes()
    {
        Assert.Throws<ArgumentException>("approvalEvent", () => new NotificationTriggerDef(NotificationTriggerKind.Event, "Catalogue.E", ApprovalNotificationEvent.Requested));
        Assert.Throws<ArgumentException>("step", () => new NotificationTriggerDef(NotificationTriggerKind.Event, "Catalogue.E", null, "Review"));
        Assert.Throws<ArgumentException>("approvalEvent", () => new NotificationTriggerDef(NotificationTriggerKind.Approval, "Catalogue.A"));
        Assert.Throws<ArgumentException>("source", () => new NotificationTriggerDef(NotificationTriggerKind.Event, ""));
        Assert.Throws<ArgumentOutOfRangeException>("kind", () => new NotificationTriggerDef((NotificationTriggerKind)9, "Catalogue.E"));
        Assert.Throws<ArgumentOutOfRangeException>("approvalEvent", () => new NotificationTriggerDef(NotificationTriggerKind.Approval, "Catalogue.A", (ApprovalNotificationEvent)9));
    }

    [Fact]
    public void Recipient_constructor_refuses_impossible_shapes()
    {
        Assert.Equal("Sales", new NotificationRecipientDef(NotificationRecipientKind.Role, "Sales").Role);
        Assert.Null(new NotificationRecipientDef(NotificationRecipientKind.Approvers).Role);
        Assert.Null(new NotificationRecipientDef(NotificationRecipientKind.Requester).Role);
        Assert.Throws<ArgumentException>("role", () => new NotificationRecipientDef(NotificationRecipientKind.Role));
        Assert.Throws<ArgumentException>("role", () => new NotificationRecipientDef(NotificationRecipientKind.Role, ""));
        Assert.Throws<ArgumentException>("role", () => new NotificationRecipientDef(NotificationRecipientKind.Approvers, "Sales"));
        Assert.Throws<ArgumentException>("role", () => new NotificationRecipientDef(NotificationRecipientKind.Requester, "Sales"));
        Assert.Throws<ArgumentOutOfRangeException>("kind", () => new NotificationRecipientDef((NotificationRecipientKind)7));
    }

    [Fact]
    public void Rule_constructor_refuses_empty_names_and_null_parts()
    {
        var t = OnEvent("Catalogue.E");
        var to = new NotificationRecipientDef(NotificationRecipientKind.Approvers);
        var label = new Label("k.x", "t");
        Assert.Throws<ArgumentException>("name", () => new NotificationDef("", "catalogue", t, to, label, []));
        Assert.Throws<ArgumentException>("feature", () => new NotificationDef("R", "", t, to, label, []));
        Assert.Throws<ArgumentNullException>("trigger", () => new NotificationDef("R", "catalogue", null!, to, label, []));
        Assert.Throws<ArgumentNullException>("to", () => new NotificationDef("R", "catalogue", t, null!, label, []));
        Assert.Throws<ArgumentNullException>("message", () => new NotificationDef("R", "catalogue", t, to, null!, []));
        Assert.Throws<ArgumentNullException>("placeholders", () => new NotificationDef("R", "catalogue", t, to, label, null!));
    }

    [Fact]
    public void Qualified_name_is_the_feature_qualifier_and_the_rule_name()
    {
        Assert.Equal("Catalogue.ProductAwaitsApproval", Rule("ProductAwaitsApproval", "catalogue", OnEvent("Catalogue.E")).QualifiedName);
        Assert.Equal("OrderEntry.Notice", Rule("Notice", "order-entry", OnEvent("Catalogue.E")).QualifiedName);
    }

    [Fact]
    public void Placeholders_are_copied_and_read_only_in_given_order()
    {
        var source = new List<string> { "b", "a" };
        var rule = new NotificationDef("R", "catalogue", OnEvent("Catalogue.E"), new(NotificationRecipientKind.Approvers), new Label("k.x", "{b}{a}"), source);
        source.Add("c");
        Assert.Equal(["b", "a"], rule.Placeholders);
        Assert.Null(rule.RenamedFrom);
    }

    [Fact]
    public void A_feature_without_notifications_has_none()
    {
        Assert.Empty(new FeatureDef("catalogue", "Catalogue", []).Notifications);
    }

    static AppModel Model()
    {
        var a = Rule("First", "catalogue", OnEvent("Catalogue.ProductRepriced"));
        var b = Rule("Second", "catalogue", OnApproval("Catalogue.ProductApproval", ApprovalNotificationEvent.Requested), new(NotificationRecipientKind.Approvers));
        var c = Rule("Third", "catalogue", OnApproval("Catalogue.ProductApproval", ApprovalNotificationEvent.Completed, null));
        var d = Rule("Fourth", "orders", OnEvent("Catalogue.ProductRepriced"));
        var e = Rule("Fifth", "orders", OnApproval("Catalogue.ProductApproval", ApprovalNotificationEvent.Requested, "Review"), new(NotificationRecipientKind.Approvers));
        var other = Rule("Sixth", "orders", OnEvent("Orders.OrderShipped"));
        FeatureDef Feature(string name, params NotificationDef[] rules) =>
            new(name, char.ToUpperInvariant(name[0]) + name[1..], []) { Notifications = rules };
        return new AppModel("shop", "Shop", [Feature("catalogue", a, b, c), Feature("orders", d, e, other)],
            new DataSourceDef("default", "sqlite", "data/app.db", null));
    }

    [Fact]
    public void Notifications_are_listed_in_feature_then_declaration_order()
    {
        Assert.Equal(["Catalogue.First", "Catalogue.Second", "Catalogue.Third", "Orders.Fourth", "Orders.Fifth", "Orders.Sixth"],
            Model().Notifications.Select(n => n.QualifiedName));
    }

    [Fact]
    public void NotificationsOnEvent_answers_event_rules_of_every_feature_in_model_order()
    {
        var model = Model();
        Assert.Equal(["Catalogue.First", "Orders.Fourth"], model.NotificationsOnEvent("Catalogue.ProductRepriced").Select(n => n.QualifiedName));
        Assert.Equal(["Orders.Sixth"], model.NotificationsOnEvent("Orders.OrderShipped").Select(n => n.QualifiedName));
        Assert.Empty(model.NotificationsOnEvent("Catalogue.Unknown"));
        // an approval name is never an event name
        Assert.Empty(model.NotificationsOnEvent("Catalogue.ProductApproval"));
    }

    [Fact]
    public void NotificationsOnApproval_filters_by_approval_and_event_and_ignores_the_step_filter()
    {
        var model = Model();
        Assert.Equal(["Catalogue.Second", "Orders.Fifth"],
            model.NotificationsOnApproval("Catalogue.ProductApproval", ApprovalNotificationEvent.Requested).Select(n => n.QualifiedName));
        Assert.Equal(["Catalogue.Third"],
            model.NotificationsOnApproval("Catalogue.ProductApproval", ApprovalNotificationEvent.Completed).Select(n => n.QualifiedName));
        Assert.Empty(model.NotificationsOnApproval("Catalogue.ProductApproval", ApprovalNotificationEvent.Decided));
        Assert.Empty(model.NotificationsOnApproval("Catalogue.ProductRepriced", ApprovalNotificationEvent.Requested));
    }

    [Fact]
    public void Binding_default_has_only_the_in_app_channel()
    {
        var binding = NotificationBindingDef.Default;
        var inApp = Assert.Single(binding.Channels);
        Assert.Equal(("inApp", "InAppChannel"), (inApp.Name, inApp.Adapter));
        Assert.Equal(["inApp"], binding.Defaults);
        Assert.Same(binding.Channels[0], binding.InApp);
        Assert.Equal("InAppChannel", NotificationBindingDef.InAppAdapter);
        Assert.Equal("LogChannel", NotificationBindingDef.LogAdapter);
    }

    [Fact]
    public void Binding_finds_the_in_app_channel_by_adapter_not_by_name()
    {
        var binding = new NotificationBindingDef([new("log", "LogChannel"), new("bell", "InAppChannel")], ["bell", "log"]);
        Assert.Equal("bell", binding.InApp!.Name);
        Assert.Equal("log", binding.Find("log")!.Name);
        Assert.Null(binding.Find("email"));
        Assert.Null(new NotificationBindingDef([new("log", "LogChannel")], ["log"]).InApp);
    }

    [Fact]
    public void Binding_copies_its_lists_and_refuses_null_and_empty_names()
    {
        var channels = new List<ChannelBindingDef> { new("inApp", "InAppChannel") };
        var defaults = new List<string> { "inApp" };
        var binding = new NotificationBindingDef(channels, defaults);
        channels.Add(new("log", "LogChannel"));
        defaults.Add("log");
        Assert.Single(binding.Channels);
        Assert.Single(binding.Defaults);
        Assert.Throws<ArgumentNullException>("channels", () => new NotificationBindingDef(null!, []));
        Assert.Throws<ArgumentNullException>("defaults", () => new NotificationBindingDef([], null!));
        Assert.Throws<ArgumentException>("name", () => new ChannelBindingDef("", "InAppChannel"));
        Assert.Throws<ArgumentException>("adapter", () => new ChannelBindingDef("inApp", ""));
    }

    [Fact]
    public void Binding_stays_off_the_application_model()
    {
        // NotificationBindingDef lives in Karu.Metamodel.Infra, which LayerBoundaryTests keeps off every application type.
        Assert.Equal("Karu.Metamodel.Infra", typeof(NotificationBindingDef).Namespace);
        Assert.Equal("Karu.Metamodel.Infra", typeof(ChannelBindingDef).Namespace);
        Assert.DoesNotContain(typeof(AppModel).GetProperties(), p => p.PropertyType.Namespace == "Karu.Metamodel.Infra");
        Assert.Empty(LayerBoundaryTests.Violations(typeof(AppModel).Assembly.GetTypes().Where(t => t.Namespace == "Karu.Metamodel")));
    }
}
