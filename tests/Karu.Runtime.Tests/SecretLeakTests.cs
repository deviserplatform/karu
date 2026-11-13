using System.Net;
using Microsoft.Extensions.Logging;

namespace Karu.Runtime.Tests;

/// <summary>
/// add-connector-ports task 10.3 (connector-settings "Values are never shown": "Adapter error echoes the secret",
/// "Metadata and karu ui" for /api/metadata): an adapter whose error message contains the secret fails a command; the
/// 502 body, every captured log line of every level and the metadata of every role contain no resolved value. The same
/// cases on PostgreSQL. Values are made up (<c>k-7f3c9a</c>).
/// </summary>
public sealed class SecretLeakTests
{
    private static readonly string[] Values = [PortRuntimeFactory.Secret, PortRuntimeFactory.BaseUrl];

    private static readonly string[] Names =
        ["baseUrl", "apiKey", "TAX_REGISTRY_API_KEY", "TaxRegistry:BaseUrl", "TaxRegistry__BaseUrl", "FailingAdapter", "EchoAdapter", "connectors.yaml"];

    [Fact]
    public Task Adapter_error_echoing_the_secret_leaks_nowhere_on_SQLite() => Cases(postgres: false);

    [PostgresFact]
    public Task Adapter_error_echoing_the_secret_leaks_nowhere_on_PostgreSQL() => Cases(postgres: true);

    private static async Task Cases(bool postgres)
    {
        using var factory = new PortRuntimeFactory("FailingAdapter", postgres: postgres);
        var client = factory.SignedIn("manager.dev");
        var id = await PortFixture.Create(client, "Customer", "Acme");
        var onboarding = await PortFixture.Create(client, "Onboarding", "Initech");

        // The command and the approval decision fail on the adapter whose message holds the key.
        using var command = await PortFixture.Run(client, "VerifyTaxNumber", id);
        Assert.Equal(HttpStatusCode.BadGateway, command.StatusCode);
        Assert.Equal(PortFixture.Refused, await command.Content.ReadAsStringAsync());
        var assignment = await PortFixture.Assignment(client, onboarding) ?? throw new Xunit.Sdk.XunitException("no pending assignment");
        using var decision = await PortFixture.Decide(client, assignment);
        Assert.Equal(HttpStatusCode.BadGateway, decision.StatusCode);
        Assert.Equal(PortFixture.Refused, await decision.Content.ReadAsStringAsync());

        // Metadata for every role (and for nobody).
        var bodies = new List<string>();
        foreach (var user in new[] { "manager.dev", "clerk.dev" })
        {
            using var metadata = await factory.SignedIn(user).GetAsync("/api/metadata");
            Assert.Equal(HttpStatusCode.OK, metadata.StatusCode);
            bodies.Add(await metadata.Content.ReadAsStringAsync());
        }
        using (var anonymous = await factory.CreateClient().GetAsync("/api/metadata")) bodies.Add(await anonymous.Content.ReadAsStringAsync());
        foreach (var body in bodies)
        {
            Assert.NotEmpty(body);
            foreach (var needle in Values.Concat(Names)) Assert.DoesNotContain(needle, body);
        }

        // Every captured line, startup to the last request, at every level.
        var lines = factory.Logs.Messages;
        Assert.Contains(lines, m => m.StartsWith("Port Customers.TaxRegistry.Verify AdapterFailed in ")); // Debug was captured
        var failures = lines.Where(m => m.StartsWith("Port Customers.TaxRegistry failed for ")).ToList();
        Assert.Equal(2, failures.Count);
        Assert.All(failures, m => Assert.EndsWith("InvalidOperationException: the key *** was refused", m));
        foreach (var line in lines)
            foreach (var value in Values) Assert.DoesNotContain(value, line);
    }
}
