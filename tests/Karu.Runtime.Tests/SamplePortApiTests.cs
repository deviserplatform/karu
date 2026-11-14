using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Karu.Extensions;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;

namespace Karu.Runtime.Tests;

/// <summary>
/// add-connector-ports group 12.2 and 12.3 on the REAL sample (a temp copy of samples/backoffice, design D14): the
/// VerifyTaxNumber command of the customers feature calls the Customers.TaxRegistry port bound to FakeTaxRegistry, on
/// SQLite and on PostgreSQL; on a copy switched to HttpTaxRegistry the same command goes through a local stub.
/// </summary>
internal static class SamplePortCases
{
    private const string Customers = "/api/data/customers/Customer";
    private const string Secret = "k-7f3c9a";
    private const string SecretVariable = "TAX_REGISTRY_API_KEY";

    private sealed record Reply(int Status, string Body)
    {
        public JsonElement Json => JsonDocument.Parse(Body).RootElement;
        public (string? Field, string Code, string Message) Error()
        {
            var e = Json.GetProperty("errors").EnumerateArray().Single();
            return (e.GetProperty("field").GetString(), e.GetProperty("code").GetString()!, e.GetProperty("message").GetString()!);
        }
    }

    private static async Task<Reply> Send(HttpClient client, string method, string path, object? body = null)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), path);
        if (body is not null) request.Content = JsonContent.Create(body);
        using var response = await client.SendAsync(request);
        return new((int)response.StatusCode, await response.Content.ReadAsStringAsync());
    }

    private static async Task<long> Create(HttpClient client, string number, string segment, string? taxNumber, string country = "DE")
    {
        var created = await Send(client, "POST", Customers, new
        {
            number, name = "Acme " + number, email = $"{number.ToLowerInvariant()}@example.test", segment, taxNumber,
            billing = new { line1 = "Main St 1", city = "Berlin", postalCode = "10115", country },
        });
        Assert.True(created.Status == 201, created.Body);
        return created.Json.GetProperty("id").GetInt64();
    }

    private static Task<Reply> Verify(HttpClient client, long id) => Send(client, "POST", $"/api/command/customers/VerifyTaxNumber/{id}", new { });

    private static async Task<string?> StoredTaxNumber(HttpClient client, long id) =>
        (await Send(client, "GET", $"{Customers}/{id}")).Json.GetProperty("taxNumber").GetString();

    /// <summary>connector-ports "Handler calls its port", "Handler refuses after the port answered", the availableWhen
    /// refusal for a Consumer customer and the 403 for warehouse.dev, on the sample.</summary>
    public static async Task FakeRegistry(bool postgres)
    {
        using var h = await SampleCustomerHarness.Start(postgres);
        var manager = await h.Client("manager.dev");

        var ok = await Create(manager, "TX-1", "Business", "de 123 456 789");
        var verified = await Verify(manager, ok);
        Assert.True(verified.Status == 200, verified.Body);
        Assert.Equal("DE123456789", await StoredTaxNumber(manager, ok));

        var bad = await Create(manager, "TX-2", "Business", "XX1");
        var refused = await Verify(manager, bad);
        Assert.Equal(422, refused.Status);
        var (field, code, message) = refused.Error();
        Assert.Equal(("taxNumber", "handler", "The tax registry does not know this tax number."), (field, code, message));
        Assert.Equal("XX1", await StoredTaxNumber(manager, bad)); // the refusal saved nothing

        var consumer = await Create(manager, "TX-3", "Consumer", null);
        var notAvailable = await Verify(manager, consumer);
        Assert.Equal(409, notAvailable.Status);
        Assert.Equal((null, "notAvailable"), (notAvailable.Error().Field, notAvailable.Error().Code));
        Assert.Null(await StoredTaxNumber(manager, consumer));

        var warehouse = await h.Client("warehouse.dev");
        Assert.Equal(403, (await Verify(warehouse, ok)).Status);
    }

    /// <summary>12.3: a copy switched to HttpTaxRegistry starts in Development with both values and a local stub, and the
    /// command normalises the number through HTTP: the stub sees the bearer key and the JSON body, never a Fake.</summary>
    public static async Task HttpRegistry(bool postgres)
    {
        using var listener = new HttpListener();
        var probe = System.Net.Sockets.TcpListener.Create(0);
        probe.Start();
        var number = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        listener.Prefixes.Add($"http://127.0.0.1:{number}/");
        listener.Start();
        string? path = null, authorization = null, sent = null, idempotency = null;
        var served = Task.Run(async () =>
        {
            var context = await listener.GetContextAsync();
            path = context.Request.Url!.AbsolutePath;
            authorization = context.Request.Headers["Authorization"];
            idempotency = context.Request.Headers["Idempotency-Key"];
            using (var reader = new StreamReader(context.Request.InputStream)) sent = await reader.ReadToEndAsync();
            var raw = JsonDocument.Parse(sent).RootElement.GetProperty("taxNumber").GetString()!;
            var answer = $"{{\"valid\":true,\"taxNumber\":\"{Regex.Replace(raw, "[ .-]", "").ToUpperInvariant()}\"}}";
            context.Response.ContentType = "application/json";
            await context.Response.OutputStream.WriteAsync(Encoding.UTF8.GetBytes(answer));
            context.Response.Close();
        });

        using var h = await SampleCustomerHarness.Start(postgres, null, UseHttpAdapter, new Dictionary<string, string>
        {
            [SecretVariable] = Secret,
        }, $"--TaxRegistry:BaseUrl=http://127.0.0.1:{number}/");
        var manager = await h.Client("manager.dev");
        var id = await Create(manager, "TX-H1", "Business", "de 123 456 789");

        var verified = await Verify(manager, id);
        Assert.True(verified.Status == 200, verified.Body);
        await served.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal("/verify", path);
        Assert.Equal("Bearer " + Secret, authorization);
        Assert.False(string.IsNullOrEmpty(idempotency));
        Assert.Equal("de 123 456 789", JsonDocument.Parse(sent!).RootElement.GetProperty("taxNumber").GetString());
        Assert.Equal("DE", JsonDocument.Parse(sent!).RootElement.GetProperty("country").GetString());
        Assert.Equal("DE123456789", await StoredTaxNumber(manager, id));
    }

    /// <summary>12.3 "Missing secret in Production": a copy switched to HttpTaxRegistry, started in Production without
    /// TAX_REGISTRY_API_KEY, exits 2 with KARU709 naming the variable and no value. The sample's devIdentity and LogChannel (refused in
    /// Production), roles, permissions and the catalogue feature (its approvals) are taken out of the copy, as PortFixture.WithoutRoles
    /// does for the ports fixture, so the model itself is acceptable in Production.</summary>
    public static void MissingSecretInProduction()
    {
        var model = TestSupport.CopyBackoffice();
        try
        {
            UseHttpAdapter(model);
            WithoutRolesAndCatalogue(model);
            var ex = Assert.Throws<RuntimeStartupException>(() => RuntimeHost.Build(new RuntimeOptions(model),
                ["--environment", "Production", "--TaxRegistry:BaseUrl=https://registry.example/v1"], null,
                n => n == "KARU_MODEL_COMMIT" ? "test" : null));
            Assert.True(ex.ExitCode == 2, $"exit {ex.ExitCode}: {string.Join(" | ", ex.Messages)}");
            Assert.True(ex.Messages.Count == 2, string.Join(" | ", ex.Messages));
            Assert.Matches(@"^infra/connectors\.yaml:\d+:\d+: error KARU709: Customers\.TaxRegistry needs 'apiKey' from the environment variable " +
                @"TAX_REGISTRY_API_KEY, which is not set; set it in the environment, or in Development run dotnet user-secrets set " +
                @"TAX_REGISTRY_API_KEY <value> --id karu-backoffice\.$", ex.Messages[0]);
            Assert.DoesNotContain(Secret, string.Join('\n', ex.Messages));
        }
        finally
        {
            try { Directory.Delete(Path.GetDirectoryName(model)!, true); } catch (IOException) { }
        }
    }

    private static void UseHttpAdapter(string model)
    {
        var file = Path.Combine(model, "infra", "connectors.yaml");
        var text = File.ReadAllText(file);
        Assert.Contains("adapter: FakeTaxRegistry", text);
        File.WriteAllText(file, text.Replace("adapter: FakeTaxRegistry", "adapter: HttpTaxRegistry"));
    }

    private static void WithoutRolesAndCatalogue(string model)
    {
        var app = Path.Combine(model, "app.yaml");
        var yaml = File.ReadAllText(app).Replace("features: [catalogue, customers]", "features: [customers]");
        File.WriteAllText(app, Regex.Replace(yaml, @"^roles:.*\r?\n", "", RegexOptions.Multiline));
        File.Delete(Path.Combine(model, "infra", "identity.yaml"));
        File.Delete(Path.Combine(model, "infra", "notifications.yaml")); // the LogChannel runs in Development only
        File.Delete(Path.Combine(model, "infra", "jobs.yaml")); // its job names Catalogue elements (KARU710)
        Directory.Delete(Path.Combine(model, "features", "catalogue"), true);
        foreach (var e in new[] { "Catalogue.Extensions", "Catalogue.Extensions.Tests" })
            Directory.Delete(Path.Combine(model, "extensions", e), true);
        var customers = Path.Combine(model, "features", "customers", "customers.app.yaml");
        var text = File.ReadAllText(customers);
        var cut = text.IndexOf("\npermissions:", StringComparison.Ordinal);
        Assert.True(cut > 0, "the customers feature declares permissions");
        File.WriteAllText(customers, text[..cut] + "\n");
        ExtensionFixture.SourcesBeforeBuild(model);
    }
}

/// <summary>Group 12.2 / 12.3 on SQLite.</summary>
public sealed class SamplePortApiTests
{
    [Fact] public Task Fake_registry_verifies_refuses_and_is_guarded() => SamplePortCases.FakeRegistry(false);
    [Fact] public Task Http_registry_through_a_local_stub() => SamplePortCases.HttpRegistry(false);
    [Fact] public void Missing_secret_in_Production_exits_2_with_KARU709() => SamplePortCases.MissingSecretInProduction();
}

/// <summary>Group 12.2 / 12.3 on PostgreSQL (they must run, not skip).</summary>
public sealed class PostgresSamplePortApiTests
{
    [PostgresFact] public Task Fake_registry_verifies_refuses_and_is_guarded() => SamplePortCases.FakeRegistry(true);
    [PostgresFact] public Task Http_registry_through_a_local_stub() => SamplePortCases.HttpRegistry(true);
}
