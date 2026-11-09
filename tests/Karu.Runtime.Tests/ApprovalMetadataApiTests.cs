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
}
