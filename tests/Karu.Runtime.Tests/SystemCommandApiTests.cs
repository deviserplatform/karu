using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Karu.Data.Commands;
using Karu.Data.Providers;
using Karu.Extensions.Sdk;
using Karu.Model;
using Karu.Model.Extensions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Karu.Runtime.Tests;

/// <summary>Real runtime, authentication, HTTP routes and SQLite writes on an isolated handlers fixture copy.
/// The observer wraps the real extension invoker, so zero calls is not inferred from an unchanged database.</summary>
public sealed class SystemCommandsRuntimeFactory(bool accessChecks) : RuntimeFactory(null, "handlers", m => Prepare(m, accessChecks))
{
    private int _invocations;
    public int Invocations => Volatile.Read(ref _invocations);

    private static void Prepare(string folder, bool accessChecks)
    {
        ExtensionFixture.SourcesBeforeBuild(folder);
        if (accessChecks) File.AppendAllText(Path.Combine(folder, "app.yaml"), "\nroles: [Admin]\n");
        if (accessChecks)
            File.WriteAllText(Path.Combine(folder, "infra", "identity.yaml"),
                "devIdentity:\n  users:\n    - { name: admin.dev, roles: [Admin] }\n    - { name: system.dev, roles: [Admin] }\n");
        File.AppendAllText(Path.Combine(folder, "features", "catalogue", "catalogue.app.yaml"), """

          SystemReprice:
            on: Product
            input: { percent: { type: decimal, required: true, min: -50, max: 100, precision: 5, scale: 2 } }
            handler: ApplyPriceChange

        queries:
          AllProducts: { from: Product, select: [sku, name, price] }

        permissions:
          SystemReprice: [System]
        """ + (accessChecks ? """

          Product: { read: [Admin], create: [Admin], update: [Admin], delete: [Admin] }
          RepriceProduct: [Admin]
        """ : "") + "\n");
        File.WriteAllText(Path.Combine(folder, "features", "catalogue", "catalogue.ui.yaml"), """
        pages:
          ProductList:
            template: list
            grid: { query: AllProducts, columns: [sku, name, price] }
        """ + "\n");
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.ConfigureTestServices(services =>
        {
            var loaded = ModelLoader.Load(ModelFolder, DataSources.Known);
            var build = MetamodelBuilder.Build(loaded);
            Assert.False(build.HasErrors, string.Join("\n", build.Diagnostics));
            var model = build.Model!;
            var system = model.FindCommand("catalogue", "SystemReprice")!;
            Assert.True(system.SystemOnly);
            Assert.Empty(system.Roles); // exercise the resolved flag, not a hand-built role token
            var extensions = ExtensionLoader.Load(loaded, model);
            Assert.False(extensions.HasErrors, string.Join("\n", extensions.Diagnostics));
            var observer = new ObservingInvoker(extensions.Invoker!, () => Interlocked.Increment(ref _invocations));
            services.AddSingleton(sp => new CommandService(sp.GetRequiredService<ActiveDataSource>().Provider, model, extensions: observer));
        });
    }

    private sealed class ObservingInvoker(IExtensionInvoker inner, Action invoked) : IExtensionInvoker
    {
        public Task<InvocationResult> InvokeAsync(string contract, JsonElement input, CancellationToken ct = default)
        {
            invoked();
            return inner.InvokeAsync(contract, input, ct);
        }
    }
}

public class SystemCommandApiTests
{
    private const string Products = "/api/data/catalogue/Product";

    private static async Task<JsonElement> Json(HttpResponseMessage response)
    {
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.Clone();
    }

    private static async Task<long> Create(HttpClient client, bool verifyActions = false)
    {
        using var response = await client.PostAsJsonAsync(Products, new { sku = Guid.NewGuid().ToString("N"), name = "Original", price = 100 });
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        var json = await Json(response);
        if (verifyActions) AssertNoSystemAction(json);
        return json.GetProperty("id").GetInt64();
    }

    private static void AssertNoSystemAction(JsonElement record) =>
        Assert.DoesNotContain("SystemReprice", record.GetProperty("_actions").EnumerateArray().Select(a => a.GetString()));

    [Theory]
    [InlineData(true, "admin.dev")]
    [InlineData(true, "system.dev")]
    [InlineData(false, null)]
    [InlineData(false, "admin.dev")]
    [InlineData(false, "System")]
    public async Task System_command_is_403_before_lookup_or_body_without_writes_or_extension_calls(bool accessChecks, string? user)
    {
        using var factory = new SystemCommandsRuntimeFactory(accessChecks);
        using var admin = accessChecks ? factory.SignedInClient("admin.dev") : factory.CreateClient();
        var id = await Create(admin);
        using var client = accessChecks ? factory.SignedInClient(user!) : factory.CreateClient();
        if (!accessChecks && user is not null) client.DefaultRequestHeaders.Add("Cookie", $"{DevIdentity.CookieName}={user}");
        var before = await admin.GetStringAsync($"{Products}/{id}");
        foreach (var (key, raw) in new[] { (id.ToString(), "{\"percent\":10}"), (id.ToString(), "{\"percent\":10,\"System\":true,\"caller\":\"System\",\"roles\":[\"System\"]}"), ("999999", "{"), ("not-an-id", "{") })
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/command/catalogue/SystemReprice/{key}")
            {
                Content = new StringContent(raw, Encoding.UTF8, "application/json"),
            };
            request.Headers.Add("X-Karu-Platform", "System");
            request.Headers.Add("X-Karu-System", "true");
            request.Headers.Add("X-User", "System");
            request.Headers.Add("X-Roles", "Admin,System");
            request.Headers.TryAddWithoutValidation("Authorization", "Bearer System");
            using var response = await client.SendAsync(request);
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
            var error = Assert.Single((await Json(response)).GetProperty("errors").EnumerateArray());
            Assert.Equal(JsonValueKind.Null, error.GetProperty("field").ValueKind);
            Assert.Equal("forbidden", error.GetProperty("code").GetString());
            Assert.Equal("Your roles do not allow System reprice on Product.", error.GetProperty("message").GetString());
            Assert.Equal(before, await admin.GetStringAsync($"{Products}/{id}"));
            Assert.Equal(0, factory.Invocations);
        }

        // Positive control: the same real handler is reached for an ordinary command and commits its change.
        using var ordinary = await admin.PostAsJsonAsync($"/api/command/catalogue/RepriceProduct/{id}", new { percent = 10 });
        Assert.Equal(HttpStatusCode.OK, ordinary.StatusCode);
        Assert.Equal("110.00", (await Json(ordinary)).GetProperty("price").GetString());
        Assert.Equal(1, factory.Invocations);
        using var read = await admin.GetAsync($"{Products}/{id}");
        Assert.Equal("110.00", (await Json(read)).GetProperty("price").GetString());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Metadata_and_every_record_response_hide_System_but_preserve_ordinary_actions(bool accessChecks)
    {
        using var factory = new SystemCommandsRuntimeFactory(accessChecks);
        using var client = accessChecks ? factory.SignedInClient("admin.dev") : factory.CreateClient();
        using var metadataResponse = await client.GetAsync("/api/metadata");
        Assert.Equal(HttpStatusCode.OK, metadataResponse.StatusCode);
        var pages = (await Json(metadataResponse)).GetProperty("pages").EnumerateArray()
            .Where(p => p.GetProperty("name").GetString() is "ProductList" or "ProductDetail").ToArray();
        Assert.Equal(2, pages.Length);
        foreach (var page in pages)
        {
            var names = page.GetProperty("recordActions").EnumerateArray().Select(a => a.GetProperty("name").GetString()).ToArray();
            Assert.DoesNotContain("SystemReprice", names);
            Assert.Contains("RepriceProduct", names);
            Assert.Contains("update", names);
            Assert.Contains("delete", names);
        }

        var id = await Create(client, verifyActions: true);
        using var updated = await client.PutAsJsonAsync($"{Products}/{id}", new { sku = Guid.NewGuid().ToString("N"), name = "Updated", price = 100 });
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        AssertNoSystemAction(await Json(updated));
        using var command = await client.PostAsJsonAsync($"/api/command/catalogue/RepriceProduct/{id}", new { percent = 10 });
        Assert.Equal(HttpStatusCode.OK, command.StatusCode);
        AssertNoSystemAction(await Json(command));
        using var record = await client.GetAsync($"{Products}/{id}");
        Assert.Equal(HttpStatusCode.OK, record.StatusCode);
        AssertNoSystemAction(await Json(record));
        foreach (var path in new[] { Products, "/api/list/catalogue/ProductList" })
        {
            using var response = await client.GetAsync(path);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var row = Assert.Single((await Json(response)).GetProperty("items").EnumerateArray());
            AssertNoSystemAction(row);
            Assert.Contains("RepriceProduct", row.GetProperty("_actions").EnumerateArray().Select(a => a.GetString()));
        }
        using var deleted = await client.DeleteAsync($"{Products}/{id}");
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
    }

    [Fact]
    public async Task Forged_System_cookie_is_not_an_authenticated_platform_identity()
    {
        using var factory = new SystemCommandsRuntimeFactory(true);
        using var admin = factory.SignedInClient("admin.dev");
        var id = await Create(admin);
        var before = await admin.GetStringAsync($"{Products}/{id}");
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", $"{DevIdentity.CookieName}=System");
        client.DefaultRequestHeaders.Add("X-Roles", "System,Admin");
        using var response = await client.PostAsJsonAsync($"/api/command/catalogue/SystemReprice/{id}", new { percent = 10 });
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("unauthenticated", Assert.Single((await Json(response)).GetProperty("errors").EnumerateArray()).GetProperty("code").GetString());
        Assert.Equal(before, await admin.GetStringAsync($"{Products}/{id}"));
        Assert.Equal(0, factory.Invocations);
    }
}
