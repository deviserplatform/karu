using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit;

namespace Karu.Runtime.Tests;

public sealed class ApprovalPendingApiTests
{
    [Fact] public Task AuthenticationStorageFailure() => ApprovalPendingApiCases.AuthenticationStorageFailure(false);
    [Fact] public Task UnknownKeyBound() => ApprovalPendingApiCases.UnknownKeyBound(false);
    [Fact] public Task Privacy() => ApprovalPendingApiCases.Privacy(false);
    [Fact] public Task Paging() => ApprovalPendingApiCases.Paging(false);
    [Fact] public Task StatusAndLiveness() => ApprovalPendingApiCases.StatusAndLiveness(false);
    [Fact] public Task CurrentRolesAndReadPermission() => ApprovalPendingApiCases.CurrentRolesAndReadPermission(false);
    [Fact] public Task HistoricalDefinition() => ApprovalPendingApiCases.HistoricalDefinition(false);
    [Fact] public Task Authentication() => ApprovalPendingApiCases.Authentication(false);

    [Fact]
    public async Task Signed_in_owner_can_list_pending_approval()
    {
        using var fixture = new ApprovalHookRuntimeFixture(false);
        await using var app = fixture.Build();
        await app.StartAsync();
        using var handler = new HttpClientHandler { CookieContainer = new System.Net.CookieContainer() };
        using var client = new HttpClient(handler) { BaseAddress = new Uri(app.Urls.Single()) };
        var signIn = await client.PostAsJsonAsync("/api/session", new { user = "manager.dev" });
        Assert.Equal(HttpStatusCode.OK, signIn.StatusCode);
        var created = await client.PostAsJsonAsync("/api/data/catalogue/Brand", new { name = "owned" });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var response = await client.GetAsync("/api/approvals/pending");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(1, body.RootElement.GetProperty("items").GetArrayLength());
        var item = body.RootElement.GetProperty("items")[0];
        Assert.Equal("Catalogue.ReviewBrand", item.GetProperty("definition").GetString());
        Assert.Equal("Catalogue.Brand", item.GetProperty("entity").GetString());
        var record = await created.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(record.GetProperty("id").GetInt64(), item.GetProperty("recordId").GetInt64());
        Assert.Equal(record.GetProperty("id").GetInt64().ToString(), item.GetProperty("recordKey").GetString());
        Assert.Equal(new[] { "assignmentId", "definition", "display", "entity", "modelCommit", "recordId", "recordKey", "requestId", "requestedAt", "stepName" },
            item.EnumerateObject().Select(p => p.Name).OrderBy(n => n, StringComparer.Ordinal));
    }

    [Fact]
    public async Task Pending_endpoint_requires_a_persisted_signed_in_user()
    {
        using var fixture = new ApprovalHookRuntimeFixture(false);
        await using var app = fixture.Build();
        await app.StartAsync();
        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
        var response = await client.GetAsync("/api/approvals/pending");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("unauthenticated", body.RootElement.GetProperty("errors")[0].GetProperty("code").GetString());
    }
}