using Microsoft.Extensions.Logging;
using Microsoft.AspNetCore.Builder;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dapper;
using Karu.Data.Platform;
using Karu.Data.Providers;
using Microsoft.Extensions.DependencyInjection;

namespace Karu.Runtime.Tests;

/// <summary>The dev identity through the API with stored roles (add-oidc-sign-in group 8.3; spec access-control "Dev sign-in
/// stores roles", "Configuration is read at sign-in only", "Approval identity is never anonymous").</summary>
public class StoredRoleApiTests
{
    private const string Data = "/api/data/catalogue";

    private static string[] StoredRoles(WebApplication app, string subject)
    {
        using var db = app.Services.GetRequiredService<ActiveDataSource>().Provider.Connections.Open();
        return [.. db.Query<string>("SELECT r.role FROM karu_user_role r JOIN karu_user u ON u.id = r.user_id WHERE u.subject = @subject ORDER BY r.role", new { subject })];
    }

    private static async Task<WebApplication> Start(string model)
    {
        var app = RuntimeHost.Build(new RuntimeOptions(model), TestSupport.Development("--urls", "http://127.0.0.1:0"), b => b.ClearProviders(),
            n => n == "KARU_MODEL_COMMIT" ? RuntimeFactory.Commit : null);
        await app.StartAsync();
        return app;
    }

    private static HttpClient Client(WebApplication app) => new() { BaseAddress = new Uri(app.Urls.Single()) };

    [Fact]
    public async Task Roles_are_stored_at_dev_sign_in_and_replaced_by_the_next_one()
    {
        var model = TestSupport.CopyBackoffice();
        ExtensionFixture.SourcesBeforeBuild(model);
        TestSupport.Migrate(model);
        await using var app = await Start(model);
        using var client = Client(app);
        Assert.Empty(StoredRoles(app, "dev:admin.dev"));
        await TestSupport.SignIn(client, "admin.dev");
        Assert.Equal(new[] { "Admin", "Manager" }, StoredRoles(app, "dev:admin.dev"));
        // a stale row is replaced at the next sign-in, never merged
        using (var db = app.Services.GetRequiredService<ActiveDataSource>().Provider.Connections.Open())
            db.Execute("INSERT INTO karu_user_role (user_id, role) SELECT id, 'Sales' FROM karu_user WHERE subject = 'dev:admin.dev'");
        Assert.Equal(new[] { "Admin", "Manager", "Sales" }, StoredRoles(app, "dev:admin.dev"));
        await TestSupport.SignIn(client, "admin.dev");
        Assert.Equal(new[] { "Admin", "Manager" }, StoredRoles(app, "dev:admin.dev"));
        var session = await client.GetFromJsonAsync<JsonElement>("/api/session");
        Assert.Equal("dev", session.GetProperty("identity").GetString());
    }

    [Fact]
    public async Task A_dev_cookie_without_sign_in_has_no_approval_identity()
    {
        var model = TestSupport.CopyBackoffice();
        ExtensionFixture.SourcesBeforeBuild(model);
        TestSupport.Migrate(model);
        await using var app = await Start(model);
        using var client = Client(app);
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/approvals/pending");
        request.Headers.Add("Cookie", "karu_dev_user=manager.dev");
        using var response = await client.SendAsync(request);
        Assert.NotEqual(HttpStatusCode.OK, response.StatusCode); // BREAKING: the cookie alone no longer grants approval rights
        Assert.Empty(StoredRoles(app, "dev:manager.dev"));
    }

    [Fact]
    public async Task Configuration_is_read_at_sign_in_only()
    {
        var model = TestSupport.CopyBackoffice();
        ExtensionFixture.SourcesBeforeBuild(model);
        TestSupport.Migrate(model);
        var file = Path.Combine(model, "infra", "identity.yaml");
        var original = File.ReadAllText(file);
        const string managerLine = "{ name: manager.dev,   roles: [Manager, Sales] }";
        Assert.Contains(managerLine, original);
        File.WriteAllText(file, original.Replace(managerLine, "{ name: manager.dev,   roles: [Sales] }"));

        long brand, category;
        await using (var first = await Start(model))
        {
            using var manager = Client(first); using var admin = Client(first);
            await TestSupport.SignIn(manager, "manager.dev");
            await TestSupport.SignIn(admin, "admin.dev"); // somebody holds Manager, so a product can be created
            Assert.Equal(new[] { "Sales" }, StoredRoles(first, "dev:manager.dev"));
            brand = (await (await admin.PostAsJsonAsync($"{Data}/Brand", new { name = "Lumina" })).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
            category = (await (await admin.PostAsJsonAsync($"{Data}/Category", new { name = "Televisions" })).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
        }
        File.WriteAllText(file, original); // manager.dev has Manager and Sales again; the runtime restarts

        await using var app = await Start(model);
        using var client = Client(app);
        await TestSupport.SignIn(client, "admin.dev");
        using var m = Client(app);
        // The still-valid dev cookie of manager.dev (unsigned) names a user whose stored roles are still Sales.
        m.DefaultRequestHeaders.Add("Cookie", "karu_dev_user=manager.dev");
        async Task<long> Create(HttpClient c, string sku)
        {
            using var r = await c.PostAsJsonAsync($"{Data}/Product", new { sku, name = "Product " + sku, brand, category, price = "100.00", warrantyMonths = 12 });
            var text = await r.Content.ReadAsStringAsync();
            Assert.True(r.StatusCode == HttpStatusCode.Created, text);
            return JsonDocument.Parse(text).RootElement.GetProperty("id").GetInt64();
        }
        async Task<long[]> PendingOf(HttpClient c)
        {
            var page = await c.GetFromJsonAsync<JsonElement>("/api/approvals/pending?size=100");
            return [.. page.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("recordId").GetInt64())];
        }
        var before = await Create(m, "CFG-1");
        Assert.DoesNotContain(before, await PendingOf(m));
        await TestSupport.SignIn(m, "manager.dev");
        var after = await Create(m, "CFG-2");
        var pending = await PendingOf(m);
        Assert.Contains(after, pending);
        Assert.DoesNotContain(before, pending);
        Assert.Equal(new[] { "Manager", "Sales" }, StoredRoles(app, "dev:manager.dev"));
    }
}
