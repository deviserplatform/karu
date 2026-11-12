using System.Text.Json.Nodes;
using Karu.Metamodel;
using Karu.Ui;

namespace Karu.Ui.Tests;

/// <summary>Add-notifications group 8 (design D12) on code-built models shaped like the sample.</summary>
public sealed class NotificationUiTests
{
    private static NotificationDef Rule(string name = "ProductAwaitsApproval") =>
        new(name, "catalogue", new NotificationTriggerDef(NotificationTriggerKind.Approval, "Catalogue.ProductApproval", ApprovalNotificationEvent.Requested, "ManagerReview"),
            new NotificationRecipientDef(NotificationRecipientKind.Approvers), new Label("catalogue.notifications.productAwaitsApproval", "Product {sku} awaits"), ["sku"]);

    private static ApprovalDef Approval() =>
        new("ProductApproval", "catalogue", "Catalogue.Product", "status", "Draft",
            [new ApprovalStepDef("ManagerReview", ApprovalRuleDef.Any, new ApprovalApproverDef(ApprovalApproverKind.Role, "Manager"))],
            new ApprovalCompletionDef("PublishProduct", []), new ApprovalCompletionDef("RejectProduct", []));

    private static AppModel Model(bool approval = true, params NotificationDef[] rules)
    {
        var original = Pilot.Model();
        var feature = original.Features.Single() with { Approvals = approval ? [Approval()] : [], Notifications = rules };
        return original with { Features = [feature] };
    }

    private static UiMetadata Compute(AppModel model, params string[] roles) => EffectiveUi.Compute(model, Pilot.Ui(), Pilot.Caller(roles));

    [Fact]
    public void Model_without_rules_has_no_block_and_no_page_and_equal_bytes()
    {
        var plain = Pilot.Model();
        var withEmpty = Model(approval: false);
        foreach (var caller in new[] { new[] { "Manager", "Sales" }, ["Warehouse"] })
        {
            var m = Compute(withEmpty, caller);
            Assert.Null(m.Notifications);
            Assert.DoesNotContain(m.Pages, p => p.Name == "karu.MyNotifications");
            Assert.False(JsonNode.Parse(m.ToJson())!.AsObject().ContainsKey("notifications"));
            Assert.Equal(Compute(plain, caller).ToJson(), m.ToJson());
        }
        Assert.Equal(EffectiveUi.Compute(plain, Pilot.Ui()).ToJson(), EffectiveUi.Compute(withEmpty, Pilot.Ui()).ToJson());
    }

    [Fact]
    public void Manager_gets_the_page_between_the_feature_pages_and_my_approvals_without_navigation()
    {
        var model = Model(true, Rule());
        var before = Compute(Model(true), "Manager", "Sales");
        var m = Compute(model, "Manager", "Sales");
        Assert.Equal("karu.MyApprovals", m.Pages[^1].Name);
        var page = m.Pages[^2];
        Assert.Equal(("karu.MyNotifications", "notifications", "notifications", (string?)null, "/api/notifications", true),
            (page.Name, page.Template, page.Route, page.Entity, page.DataEndpoint, page.IsDefault));
        Assert.Equal(("karu.pages.MyNotifications", "My notifications"), (page.Title.Key, page.Title.Text));
        Assert.Equal(before.Pages.Count + 1, m.Pages.Count);
        Assert.Equal(before.Pages.Select(p => p.Name).Where(n => n != "karu.MyApprovals"), m.Pages.Take(m.Pages.Count - 2).Select(p => p.Name));
        Assert.DoesNotContain(m.Navigation.SelectMany(g => g.Items), i => i.Page == "karu.MyNotifications");
        Assert.Equal(before.Navigation.Count, m.Navigation.Count);
        Assert.Equal("catalogue/product", m.StartRoute);
        Assert.Equal(before.StartRoute, m.StartRoute);
        Assert.False(JsonNode.Parse(m.ToJson())!["pages"]!.AsArray()[^2]!.AsObject().ContainsKey("entity"));
    }

    [Fact]
    public void Caller_without_approvals_ends_with_the_notifications_page_and_has_no_approvals_group()
    {
        var m = Compute(Model(true, Rule()), "Warehouse");
        Assert.Equal("karu.MyNotifications", m.Pages[^1].Name);
        Assert.DoesNotContain(m.Pages, p => p.Name == "karu.MyApprovals");
        Assert.DoesNotContain(m.Navigation, g => g.Label.Text == "Approvals");
        Assert.NotNull(m.Notifications);
    }

    [Fact]
    public void Block_keys_come_after_pages_for_every_caller()
    {
        var model = Model(true, Rule(), Rule("SecondRule"));
        foreach (var m in new[] { Compute(model, "Manager"), Compute(model, "Warehouse"), Compute(model), EffectiveUi.Compute(model, Pilot.Ui()) })
        {
            Assert.Equal(new UiNotifications("karu.MyNotifications", "/api/notifications/unread", "/api/notifications/read-all"), m.Notifications);
            Assert.Equal(1, m.Pages.Count(p => p.Name == "karu.MyNotifications"));
            var json = JsonNode.Parse(m.ToJson())!.AsObject();
            Assert.Equal(["app", "modelCommit", "startRoute", "navigation", "pages", "notifications"], json.Select(p => p.Key));
            Assert.Equal(["page", "unreadEndpoint", "readAllEndpoint"], json["notifications"]!.AsObject().Select(p => p.Key));
        }
    }

    [Fact]
    public void Feature_output_stays_without_platform_pages_or_the_block()
    {
        var feature = EffectiveUi.ComputeFeature(Model(true, Rule()), Pilot.Ui(), "catalogue");
        Assert.Null(feature.Notifications);
        Assert.DoesNotContain(feature.Pages, p => p.Name == "karu.MyNotifications");
    }
}
