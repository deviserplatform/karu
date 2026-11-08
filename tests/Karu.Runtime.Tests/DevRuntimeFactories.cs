using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Logging;

namespace Karu.Runtime.Tests;

/// <summary>Runtime over a temp copy of fixtures/catalogue-access (catalogue-ui plus the pilot roles, entity permissions
/// and the six pilot dev users), started with <c>--environment Development</c>; startup log messages land in
/// <see cref="Logs"/>.</summary>
public sealed class AccessRuntimeFactory() : LoggingRuntimeFactory("catalogue-access");

/// <summary>Runtime over a temp copy of fixtures/catalogue-ui (no roles: access checks off) in Development, with
/// captured logs.</summary>
public sealed class NoRolesRuntimeFactory() : LoggingRuntimeFactory("catalogue-ui");

/// <summary>A fixture runtime in the Development environment whose log messages are captured.</summary>
public abstract class LoggingRuntimeFactory(string fixture, Action<string>? prepare = null) : RuntimeFactory(null, fixture, prepare)
{
    // A field initializer runs before the base constructor builds the server, so the provider exists by then.
    public CapturingLoggerProvider Logs { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.ConfigureLogging(l => l.AddProvider(Logs));
    }
}

/// <summary>Runtime over a temp copy of fixtures/catalogue-commands (catalogue-access plus the Product lifecycle,
/// readonlyWhen, the commands, the kind: delete command, delete lists on Brand and Category and the action hints) in
/// Development.</summary>
public sealed class CommandsRuntimeFactory() : LoggingRuntimeFactory("catalogue-commands");

/// <summary>catalogue-commands with Brand's <c>delete</c> list removed (spec access-control "Missing delete list") and
/// two more dev users: <c>all.dev</c> with every declared role, and <c>salesmanager.dev</c> with the roles of
/// manager.dev in the other order (ui-metadata "Same metadata for the same roles").</summary>
public sealed class CommandsVariantRuntimeFactory() : LoggingRuntimeFactory("catalogue-commands", Prepare)
{
    private static void Prepare(string folder)
    {
        var app = Path.Combine(folder, "features", "catalogue", "catalogue.app.yaml");
        var text = File.ReadAllText(app);
        const string brand = "Brand:              { read: [Sales, Manager], create: [Manager], update: [Manager], delete: [Admin] }";
        Assert.Contains(brand, text);
        File.WriteAllText(app, text.Replace(brand, "Brand:              { read: [Sales, Manager], create: [Manager], update: [Manager] }"));
        File.AppendAllText(Path.Combine(folder, "infra", "identity.yaml"),
            "    - { name: all.dev,          roles: [Sales, Warehouse, Support, Manager, Finance, Admin] }\n" +
            "    - { name: salesmanager.dev, roles: [Sales, Manager] }\n");
    }
}

/// <summary>One HTTP exchange: status, the body as JSON (<see cref="JsonValueKind.Undefined"/> when empty), the raw text
/// and the model commit header.</summary>
public sealed record Reply(HttpStatusCode Status, JsonElement Body, string Text, string? Commit)
{
    public JsonElement SingleError() => Assert.Single(Body.GetProperty("errors").EnumerateArray());

    /// <summary>Asserts one error with a null field and <paramref name="code"/>, and returns its message.</summary>
    public string Error(HttpStatusCode status, string code)
    {
        Assert.True(Status == status, $"expected {(int)status}, got {(int)Status}: {Text}");
        var e = SingleError();
        Assert.Equal(JsonValueKind.Null, e.GetProperty("field").ValueKind);
        Assert.Equal(code, e.GetProperty("code").GetString());
        return e.GetProperty("message").GetString()!;
    }

    public string Actions => Body.GetProperty("_actions").GetRawText();
}

/// <summary>
/// Requests against a catalogue-commands runtime as a named dev user (the <c>karu_dev_user</c> cookie, no cookie
/// container), plus seeding: brands, categories and products (created by manager.dev), and lifecycle moves through the
/// commands.
/// </summary>
public sealed class CommandsApi(HttpClient client)
{
    public const string Manager = "manager.dev", Admin = "admin.dev", Sales = "sales.dev", Warehouse = "warehouse.dev",
        Support = "support.dev", Finance = "finance.dev";

    private static int _counter;

    /// <summary>A name no other call returns in this test process (unique columns).</summary>
    public static string Unique(string prefix) => $"{prefix}-{Interlocked.Increment(ref _counter)}";

    public static CommandsApi For(WebApplicationFactory<Program> factory) =>
        new(factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false }));

    /// <summary>Sends a request; <paramref name="body"/> is serialised as JSON, <paramref name="raw"/> sent as is
    /// (application/json), neither sends no body.</summary>
    public async Task<Reply> Send(HttpMethod method, string path, string? user, object? body = null, string? raw = null)
    {
        using var m = new HttpRequestMessage(method, path);
        if (user is not null) m.Headers.Add("Cookie", $"{DevIdentity.CookieName}={user}");
        if (raw is not null) m.Content = new StringContent(raw, Encoding.UTF8, "application/json");
        else if (body is not null) m.Content = JsonContent.Create(body);
        using var r = await client.SendAsync(m);
        var text = await r.Content.ReadAsStringAsync();
        var json = text.Length == 0 ? default : JsonDocument.Parse(text).RootElement.Clone();
        return new Reply(r.StatusCode, json, text, r.Headers.TryGetValues("X-Karu-Model-Commit", out var v) ? v.Single() : null);
    }

    public Task<Reply> Get(string path, string user) => Send(HttpMethod.Get, path, user);

    /// <summary>POST /api/session for <paramref name="user"/>: persists the platform user, which approval assignment
    /// and starting an approval (creating a sample Product) need; the cookie header alone never provisions it.</summary>
    public async Task SignIn(string user = Manager)
    {
        var r = await Send(HttpMethod.Post, "/api/session", null, new { user });
        Assert.True(r.Status == HttpStatusCode.OK, $"sign in {user}: {(int)r.Status} {r.Text}");
    }

    /// <summary>Decides <paramref name="user"/>'s pending sample ProductApproval assignment on Product <paramref name="id"/>
    /// through the decision API (PublishProduct is [System] in the sample).</summary>
    public async Task<Reply> Decide(long id, string user = Manager, string decision = "Approved", string comment = "")
    {
        var pending = await Get("/api/approvals/pending?size=100", user);
        Assert.True(pending.Status == HttpStatusCode.OK, pending.Text);
        var item = pending.Body.GetProperty("items").EnumerateArray().Single(i => i.GetProperty("recordId").GetInt64() == id);
        return await Send(HttpMethod.Post, $"/api/approvals/{item.GetProperty("assignmentId").GetInt64()}/decision", user, new { decision, comment });
    }

    public Task<Reply> Command(string command, long id, string user, object? body = null, string? raw = null) =>
        Send(HttpMethod.Post, $"/api/command/catalogue/{command}/{id}", user, body, raw);

    public Task<Reply> Delete(string entity, long id, string user) => Send(HttpMethod.Delete, $"/api/data/catalogue/{entity}/{id}", user);

    public Task<Reply> Product(long id, string user = Manager) => Get($"/api/data/catalogue/Product/{id}", user);

    /// <summary>Creates a record as <paramref name="user"/> and returns its id.</summary>
    public async Task<long> Create(string entity, object body, string user = Manager)
    {
        var r = await Send(HttpMethod.Post, $"/api/data/catalogue/{entity}", user, body);
        Assert.True(r.Status == HttpStatusCode.Created, $"{entity}: {(int)r.Status} {r.Text}");
        return r.Body.GetProperty("id").GetInt64();
    }

    public sealed record Refs(long Brand, string BrandName, long Category);

    /// <summary>A new brand and a new category.</summary>
    public async Task<Refs> NewRefs()
    {
        var brand = Unique("Brand");
        return new(await Create("Brand", new { name = brand }), brand, await Create("Category", new { name = Unique("Category") }));
    }

    /// <summary>A product body without <c>status</c> (state fields change only through commands).</summary>
    public static Dictionary<string, object?> ProductBody(Refs refs, string? sku = null, string price = "1299.00", string? note = null) =>
        new()
        {
            ["sku"] = sku ?? Unique("SKU"), ["name"] = "55\" OLED TV", ["brand"] = refs.Brand, ["category"] = refs.Category,
            ["price"] = price, ["warrantyMonths"] = 24, ["note"] = note,
        };

    /// <summary>A new product in <paramref name="state"/> (Draft, Active or Discontinued), moved there by manager.dev
    /// through PublishProduct and DiscontinueProduct.</summary>
    public async Task<long> NewProduct(Refs refs, string state = "Draft", string? note = null)
    {
        var id = await Create("Product", ProductBody(refs, note: note));
        if (state is "Active" or "Discontinued")
            Assert.Equal(HttpStatusCode.OK, (await Command("PublishProduct", id, Manager)).Status);
        if (state is "Discontinued")
        {
            var r = await Command("DiscontinueProduct", id, Manager, new { reason = note ?? "End of line" });
            Assert.True(r.Status == HttpStatusCode.OK, r.Text);
        }
        return id;
    }
}
