using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Dapper;
using Karu.Data.Approvals;
using Karu.Data.Platform;
using Microsoft.AspNetCore.Builder;

namespace Karu.Runtime.Tests;

internal sealed class ApprovalPendingApiFixture(bool postgres) : IDisposable
{
    public ApprovalHookRuntimeFixture Storage { get; } = new(postgres);
    public string Feature => Path.Combine(Storage.Root, "features/catalogue/catalogue.app.yaml");
    public WebApplication Build(string commit = RuntimeFactory.Commit) => Storage.Build(commit);
    public HttpClient Client(WebApplication app, bool cookies = true) => new(new HttpClientHandler { UseCookies = cookies }) { BaseAddress = new(app.Urls.Single()) };
    public static async Task SignIn(HttpClient client, string user = "manager.dev")
    {
        using var response = await client.PostAsJsonAsync("/api/session", new { user }); Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }
    public static async Task<long> Create(HttpClient client, string name)
    {
        using var response = await client.PostAsJsonAsync("/api/data/catalogue/Brand", new { name });
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
    }
    public static async Task<JsonElement> List(HttpClient client, string query = "")
    {
        using var response = await client.GetAsync("/api/approvals/pending" + query);
        Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }
    public long UserId(string name = "manager.dev") => new PlatformUserStore(Storage.Provider).Find("dev:" + name)!.Id;
    public (long Record, long Request, long Step, long Assignment) History(string name, string kind = "Resolver", string? role = null,
        string owner = "manager.dev", DateTime? requestedAt = null, string commit = "historical-commit")
    {
        using var c = Storage.Provider.Connections.Open(); using var t = Storage.Provider.BeginWriteTransaction(c, ApprovalRuntimeContext.GateTimeout);
        var record = c.ExecuteScalar<long>("INSERT INTO catalogue_brand(name,status) VALUES(@name,'Draft') RETURNING id", new { name }, t);
        var repo = new ApprovalRepository(Storage.Provider); var at = requestedAt ?? DateTime.UtcNow;
        var def = repo.FindDefinition(c, t, "Catalogue.ReviewBrand")!;
        var actor = new PlatformUserStore(Storage.Provider).Find("dev:" + owner, c, t)!;
        var request = repo.CreateRequest(c, t, new(def.Id, record, "Pending", commit, actor.Id, at, "status", "Draft"),
            [new(1, "Frozen selection", "all", kind, role)]);
        var step = repo.Steps(c, t, request).Single(); Assert.True(repo.TransitionStep(c, t, step.Id, "Waiting", "Active", at));
        var assignment = repo.AddAssignment(c, t, step.Id, actor.Id); t.Commit(); return (record, request, step.Id, assignment);
    }
    public void Change(string old, string next)
    {
        var text = File.ReadAllText(Feature); Assert.Contains(old, text); File.WriteAllText(Feature, text.Replace(old, next));
    }
    public void RemoveDefinitions() => Storage.RemoveDefinitions();
    public void RevokeManager()
    {
        var path = Path.Combine(Storage.Root, "infra/identity.yaml"); var text = File.ReadAllText(path);
        Assert.Contains("roles: [Manager, Sales]", text); File.WriteAllText(path, text.Replace("roles: [Manager, Sales]", "roles: [Sales]"));
    }
    public void NoRoles()
    {
        RemoveDefinitions(); var app = Path.Combine(Storage.Root, "app.yaml");
        File.WriteAllText(app, Regex.Replace(File.ReadAllText(app), "^roles:.*$", "", RegexOptions.Multiline));
        var identity = Path.Combine(Storage.Root, "infra/identity.yaml");
        File.Delete(identity); // Dev identity requires nonempty declared roles; no-role HTTP fixture has no identity adapter.
        File.WriteAllText(Feature, Regex.Replace(File.ReadAllText(Feature), @"\npermissions:[\s\S]*?\nstateMachines:",
            "\npermissions:\n  CompleteBrand: [System]\n  RejectBrand: [System]\nstateMachines:"));
    }
    public void Dispose() => Storage.Dispose();
}
