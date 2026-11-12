using System.Net.Http.Json;
using System.Text.Json;

namespace Karu.Runtime.Tests;

public sealed class ApprovalMetadataApiTests(RuntimeFactory factory) : IClassFixture<RuntimeFactory>
{
    [Fact]
    public async Task Manager_and_warehouse_receive_role_appropriate_approval_metadata()
    {
        var manager = await factory.SignedInClient("manager.dev").GetFromJsonAsync<JsonElement>("/api/metadata");
        var managerPage = manager.GetProperty("pages").EnumerateArray().Single(p => p.GetProperty("name").GetString() == "karu.MyApprovals");
        Assert.Equal("/api/approvals/pending", managerPage.GetProperty("approvals").GetProperty("dataEndpoint").GetString());
        Assert.Equal("Approvals", manager.GetProperty("navigation").EnumerateArray().Last().GetProperty("label").GetProperty("text").GetString());
        var product = manager.GetProperty("pages").EnumerateArray().Single(p => p.GetProperty("name").GetString() == "ProductDetail");
        Assert.Equal("/api/approvals/record/catalogue/Product", product.GetProperty("approvals").GetProperty("dataEndpoint").GetString());

        var warehouse = await factory.SignedInClient("warehouse.dev").GetFromJsonAsync<JsonElement>("/api/metadata");
        Assert.DoesNotContain(warehouse.GetProperty("pages").EnumerateArray(), p => p.GetProperty("name").GetString() == "karu.MyApprovals");
        Assert.Equal("/api/approvals/record/catalogue/Product", warehouse.GetProperty("pages").EnumerateArray()
            .Single(p => p.GetProperty("name").GetString() == "ProductDetail").GetProperty("approvals").GetProperty("dataEndpoint").GetString());

        var secondManager = await factory.SignedInClient("manager.dev").GetFromJsonAsync<JsonElement>("/api/metadata");
        Assert.True(JsonElement.DeepEquals(manager, secondManager));
    }

    // ui-metadata "Sample metadata for a Manager" (add-notifications).
    [Fact]
    public async Task Manager_gets_my_notifications_before_my_approvals_and_no_navigation_item()
    {
        var manager = await factory.SignedInClient("manager.dev").GetFromJsonAsync<JsonElement>("/api/metadata");
        var pages = manager.GetProperty("pages").EnumerateArray().ToList();
        Assert.Equal("karu.MyApprovals", pages[^1].GetProperty("name").GetString());
        var page = pages[^2];
        Assert.Equal(("karu.MyNotifications", "notifications", "notifications"),
            (page.GetProperty("name").GetString(), page.GetProperty("template").GetString(), page.GetProperty("route").GetString()));
        foreach (var group in manager.GetProperty("navigation").EnumerateArray())
            Assert.DoesNotContain(group.GetProperty("items").EnumerateArray(), i => i.GetProperty("page").GetString() == "karu.MyNotifications");
        Assert.Equal("catalogue/product", manager.GetProperty("startRoute").GetString());
        var block = manager.GetProperty("notifications");
        Assert.Equal(("karu.MyNotifications", "/api/notifications/unread", "/api/notifications/read-all"),
            (block.GetProperty("page").GetString(), block.GetProperty("unreadEndpoint").GetString(), block.GetProperty("readAllEndpoint").GetString()));
    }

    // ui-metadata "Caller without approvals": Warehouse still gets the notifications page and block, last in the list.
    [Fact]
    public async Task Warehouse_gets_my_notifications_as_the_last_page_and_no_approvals_group()
    {
        var warehouse = await factory.SignedInClient("warehouse.dev").GetFromJsonAsync<JsonElement>("/api/metadata");
        Assert.Equal("karu.MyNotifications", warehouse.GetProperty("pages").EnumerateArray().Last().GetProperty("name").GetString());
        Assert.DoesNotContain(warehouse.GetProperty("navigation").EnumerateArray(), g => g.GetProperty("label").GetProperty("text").GetString() == "Approvals");
        Assert.Equal("/api/notifications/unread", warehouse.GetProperty("notifications").GetProperty("unreadEndpoint").GetString());
    }
}
