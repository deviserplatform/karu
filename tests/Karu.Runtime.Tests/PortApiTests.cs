using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Logging;

namespace Karu.Runtime.Tests;

/// <summary>
/// Runtime over a temp copy of fixtures/ports (add-connector-ports group 10): one binding of Customers.TaxRegistry to the
/// adapter <paramref name="adapter"/> with the given timeout, started in Development with the secret and base URL in the
/// environment, every log line of every level captured. Postgres: a fresh schema and <c>--datasource postgres</c>.
/// </summary>
public sealed class PortRuntimeFactory : WebApplicationFactory<Program>
{
    /// <summary>A made-up key; never a real secret.</summary>
    public const string Secret = "k-7f3c9a";

    public const string BaseUrl = "https://registry.example/v1";
    public const string SecretVariable = "TAX_REGISTRY_API_KEY";
    public const string BaseUrlVariable = "TaxRegistry__BaseUrl";

    private readonly PgSchema? _schema;

    /// <summary>Initialised before the server is built, so startup lines are captured too.</summary>
    public CapturingLoggerProvider Logs { get; } = new();

    public string ModelFolder { get; }

    public PortRuntimeFactory() : this("EchoAdapter") { }

    public PortRuntimeFactory(string adapter, string timeout = "PT5S", bool postgres = false, string? baseUrl = BaseUrl, string? secret = Secret)
    {
        var variable = TestSupport.NewConnectionVariable();
        ModelFolder = TestSupport.CopyFixture("ports", m =>
        {
            ExtensionFixture.SourcesBeforeBuild(m);
            PortFixture.Bind(m, adapter, timeout);
            if (postgres) TestSupport.AddPostgresDataSource(m, variable);
        });
        try
        {
            if (postgres)
            {
                _schema = new PgSchema();
                TestSupport.MigratePostgres(ModelFolder, _schema.ConnectionString);
            }
            else TestSupport.Migrate(ModelFolder);
            using (TestSupport.SetEnv(
                ("KARU_MODEL", ModelFolder), ("KARU_DATABASE", null), ("KARU_WEB_ROOT", null), ("KARU_DATASOURCE", null),
                ("KARU_MODEL_COMMIT", RuntimeFactory.Commit), (SecretVariable, secret), (BaseUrlVariable, baseUrl),
                (variable, _schema?.ConnectionString)))
            {
                Postgres = postgres;
                _ = Server; // build now, while the environment is set
            }
        }
        catch
        {
            _schema?.Dispose();
            throw;
        }
    }

    public bool Postgres { get; }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        if (Postgres) builder.UseSetting("datasource", "postgres");
        builder.ConfigureLogging(l =>
        {
            l.AddProvider(Logs);
            l.SetMinimumLevel(LogLevel.Trace);
        });
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (!disposing) return;
        _schema?.Dispose();
        try { Directory.Delete(Path.GetDirectoryName(ModelFolder)!, true); } catch (IOException) { }
    }

    public HttpClient SignedIn(string user = "manager.dev") => TestSupport.SignIn(CreateClient(), user).GetAwaiter().GetResult();
}

/// <summary>Edits of a copy of fixtures/ports and the requests the tests make.</summary>
internal static class PortFixture
{
    public const string Port = "Customers.TaxRegistry";
    public const string Refused = "{\"errors\":[{\"field\":null,\"code\":\"portFailed\",\"message\":\"The outside service Customers.TaxRegistry failed; nothing was saved.\"}]}";

    /// <summary>Binds the port to <paramref name="adapter"/> with <paramref name="timeout"/> (the fixture binds EchoAdapter, PT5S).</summary>
    public static void Bind(string model, string adapter, string timeout)
    {
        var file = Path.Combine(model, "infra", "connectors.yaml");
        var text = File.ReadAllText(file);
        Assert.Contains("adapter: EchoAdapter", text);
        Assert.Contains("timeout: PT5S", text);
        File.WriteAllText(file, text.Replace("adapter: EchoAdapter", "adapter: " + adapter).Replace("timeout: PT5S", "timeout: " + timeout));
    }

    /// <summary>The model of a Production start: a model with roles needs the development identity, which the runtime refuses
    /// outside Development, so the roles, permissions and approvals go.</summary>
    public static void WithoutRoles(string model)
    {
        var app = Path.Combine(model, "app.yaml");
        File.WriteAllText(app, Regex.Replace(File.ReadAllText(app), @"^roles:.*\r?\n", "", RegexOptions.Multiline));
        File.Delete(Path.Combine(model, "infra", "identity.yaml"));
        var feature = Path.Combine(model, "features", "customers", "customers.app.yaml");
        var text = File.ReadAllText(feature);
        var cut = text.IndexOf("\napprovals:", StringComparison.Ordinal);
        Assert.True(cut > 0, "the fixture declares approvals");
        File.WriteAllText(feature, text[..cut] + "\n");
    }

    public static async Task<long> Create(HttpClient client, string entity, string name, string? taxNumber = "de 123 456 789")
    {
        using var r = await client.PostAsJsonAsync($"/api/data/customers/{entity}", new { name, taxNumber });
        Assert.True(r.StatusCode == HttpStatusCode.Created, $"create {entity}: {(int)r.StatusCode} {await r.Content.ReadAsStringAsync()}");
        return (await Json(r)).GetProperty("id").GetInt64();
    }

    public static Task<HttpResponseMessage> Run(HttpClient client, string command, long id) =>
        client.PostAsJsonAsync($"/api/command/customers/{command}/{id}", new { });

    public static async Task<JsonElement> Json(HttpResponseMessage r) =>
        JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.Clone();

    public static async Task<JsonElement> Read(HttpClient client, string entity, long id)
    {
        using var r = await client.GetAsync($"/api/data/customers/{entity}/{id}");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return await Json(r);
    }

    public static async Task<int> Count(HttpClient client, string entity)
    {
        using var r = await client.GetAsync($"/api/data/customers/{entity}");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return (await Json(r)).GetProperty("total").GetInt32();
    }

    /// <summary>The pending assignment of the Onboarding <paramref name="record"/>, or null when it is not pending.</summary>
    public static async Task<long?> Assignment(HttpClient client, long record)
    {
        using var r = await client.GetAsync("/api/approvals/pending?size=100");
        var page = await Json(r);
        Assert.True(r.StatusCode == HttpStatusCode.OK, page.GetRawText());
        var item = page.GetProperty("items").EnumerateArray().SingleOrDefault(i =>
            i.GetProperty("entity").GetString() == "Customers.Onboarding" && i.GetProperty("recordId").GetInt64() == record);
        return item.ValueKind == JsonValueKind.Undefined ? null : item.GetProperty("assignmentId").GetInt64();
    }

    public static Task<HttpResponseMessage> Decide(HttpClient client, long assignment, string decision = "Approved") =>
        client.PostAsJsonAsync($"/api/approvals/{assignment}/decision", new { decision, comment = "ok" });

    public static string RequestIdOf(string line) => Regex.Match(line, @"request ([0-9a-f]{32})").Groups[1].Value;
}

/// <summary>
/// add-connector-ports task 10.2 on SQLite: "Handler calls its port" through /api, "Handler turns a failure into a
/// refusal", "Port the contract does not use", an event subscriber's port call (ADR-0028), "Slow adapter", "Throwing
/// adapter" (502 body and log line) and the approval decision whose completion command's handler calls the port.
/// </summary>
public class PortApiTests
{
    [Fact]
    public async Task Handler_calls_its_port_and_the_stored_tax_number_is_the_registrys_form()
    {
        using var factory = new PortRuntimeFactory("EchoAdapter");
        var client = factory.SignedIn();
        var id = await PortFixture.Create(client, "Customer", "Acme");

        using var r = await PortFixture.Run(client, "VerifyTaxNumber", id);

        Assert.True(r.StatusCode == HttpStatusCode.OK, await r.Content.ReadAsStringAsync());
        Assert.Equal("DE123456789", (await PortFixture.Json(r)).GetProperty("taxNumber").GetString());
        Assert.Equal("DE123456789", (await PortFixture.Read(client, "Customer", id)).GetProperty("taxNumber").GetString());
        var call = Assert.Single(factory.Logs.Messages, m => m.StartsWith("Port Customers.TaxRegistry.Verify "));
        Assert.Matches(@"^Port Customers\.TaxRegistry\.Verify Succeeded in \d+ ms; request [0-9a-f]{32}$", call);
    }

    [Fact]
    public async Task Handler_answer_the_registry_refuses_is_422_and_nothing_is_stored()
    {
        using var factory = new PortRuntimeFactory("EchoAdapter");
        var client = factory.SignedIn();
        var id = await PortFixture.Create(client, "Customer", "Acme", taxNumber: null);

        using var r = await PortFixture.Run(client, "VerifyTaxNumber", id);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, r.StatusCode);
        Assert.Equal("handler", (await PortFixture.Json(r)).GetProperty("errors")[0].GetProperty("code").GetString());
    }

    [Fact]
    public async Task Throwing_adapter_is_502_portFailed_with_the_secret_redacted_in_the_log_line()
    {
        using var factory = new PortRuntimeFactory("FailingAdapter");
        var client = factory.SignedIn();
        var id = await PortFixture.Create(client, "Customer", "Acme");

        using var r = await PortFixture.Run(client, "VerifyTaxNumber", id);

        Assert.Equal(HttpStatusCode.BadGateway, r.StatusCode);
        var body = await r.Content.ReadAsStringAsync();
        Assert.Equal(PortFixture.Refused, body);
        Assert.DoesNotContain("was refused", body);
        var error = Assert.Single(factory.Logs.Messages, m => m.StartsWith("Port Customers.TaxRegistry failed for "));
        Assert.Matches(
            $@"^Port Customers\.TaxRegistry failed for Customers\.CheckTaxNumber on POST /api/command/customers/VerifyTaxNumber/{id}; " +
            @"request [0-9a-f]{32}: Contract 'Customers\.CheckTaxNumber' failed: Customers\.TaxRegistry\.Verify failed\. " +
            @"InvalidOperationException: the key \*\*\* was refused$", error);
        // The Debug line of the call carries the same request id.
        var call = Assert.Single(factory.Logs.Messages, m => m.StartsWith("Port Customers.TaxRegistry.Verify AdapterFailed in "));
        Assert.Equal(PortFixture.RequestIdOf(error), PortFixture.RequestIdOf(call));
        Assert.Equal("de 123 456 789", (await PortFixture.Read(client, "Customer", id)).GetProperty("taxNumber").GetString());
    }

    [Fact]
    public async Task Slow_adapter_is_502_within_about_the_one_second_timeout_and_nothing_is_saved()
    {
        using var factory = new PortRuntimeFactory("SlowAdapter", timeout: "PT1S");
        var client = factory.SignedIn();
        var id = await PortFixture.Create(client, "Customer", "Acme");

        var clock = Stopwatch.StartNew();
        using var r = await PortFixture.Run(client, "VerifyTaxNumber", id);
        clock.Stop();

        Assert.Equal(HttpStatusCode.BadGateway, r.StatusCode);
        Assert.Equal(PortFixture.Refused, await r.Content.ReadAsStringAsync());
        Assert.InRange(clock.Elapsed.TotalSeconds, 0.9, 2.5); // 3 s adapter, 1 s timeout, plus a margin for the first call
        Assert.Contains(factory.Logs.Messages, m => m.StartsWith("Port Customers.TaxRegistry failed for Customers.CheckTaxNumber on POST ") &&
            m.Contains("Customers.TaxRegistry.Verify timed out after 1 s."));
        Assert.Contains(factory.Logs.Messages, m => Regex.IsMatch(m, @"^Port Customers\.TaxRegistry\.Verify TimedOut in \d+ ms; request [0-9a-f]{32}$"));
        Assert.Equal("de 123 456 789", (await PortFixture.Read(client, "Customer", id)).GetProperty("taxNumber").GetString());
    }

    [Fact]
    public async Task Handler_turns_a_port_failure_into_a_422_refusal()
    {
        using var factory = new PortRuntimeFactory("FailingAdapter");
        var client = factory.SignedIn();
        var id = await PortFixture.Create(client, "Customer", "Acme");

        using var r = await PortFixture.Run(client, "VerifyTaxNumberSafely", id);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, r.StatusCode);
        var error = (await PortFixture.Json(r)).GetProperty("errors")[0];
        Assert.Equal("handler", error.GetProperty("code").GetString());
        Assert.Equal("The tax registry is not reachable; try again later.", error.GetProperty("message").GetString());
        Assert.DoesNotContain(factory.Logs.Messages, m => m.StartsWith("Port Customers.TaxRegistry failed for "));
    }

    [Fact]
    public async Task Port_the_contract_does_not_use_is_500_extensionFailed_naming_the_handler_and_the_port_in_the_log()
    {
        using var factory = new PortRuntimeFactory("EchoAdapter");
        var client = factory.SignedIn();
        var id = await PortFixture.Create(client, "Customer", "Acme");

        using var r = await PortFixture.Run(client, "VerifyWrongPort", id);

        Assert.Equal(HttpStatusCode.InternalServerError, r.StatusCode);
        var error = (await PortFixture.Json(r)).GetProperty("errors")[0];
        Assert.Equal("extensionFailed", error.GetProperty("code").GetString());
        Assert.DoesNotContain("PaymentGateway", error.GetRawText());
        Assert.Contains(factory.Logs.Messages, m => m.StartsWith("Extension contract Customers.CheckWrongPort failed on POST ") && m.Contains("PaymentGateway"));
        Assert.Equal("de 123 456 789", (await PortFixture.Read(client, "Customer", id)).GetProperty("taxNumber").GetString());
    }

    [Fact]
    public async Task Port_call_in_a_write_made_by_an_event_subscriber_is_500_extensionFailed_and_the_lead_is_not_saved()
    {
        using var factory = new PortRuntimeFactory("EchoAdapter");
        var client = factory.SignedIn();

        using var r = await client.PostAsJsonAsync("/api/data/customers/Lead", new { name = "Globex", taxNumber = "de 1" });

        Assert.Equal(HttpStatusCode.InternalServerError, r.StatusCode);
        Assert.Equal("extensionFailed", (await PortFixture.Json(r)).GetProperty("errors")[0].GetProperty("code").GetString());
        Assert.Contains(factory.Logs.Messages, m => m.Contains("ADR-0028"));
        Assert.Equal(0, await PortFixture.Count(client, "Lead"));
    }

    [Fact]
    public async Task Approval_decision_whose_completion_command_calls_a_failing_port_is_502_and_the_decision_is_not_stored()
    {
        using var factory = new PortRuntimeFactory("FailingAdapter");
        await ApprovalPortCases.PortFails(factory);
    }

    [Fact]
    public async Task Approval_decision_whose_completion_command_calls_its_port_completes_the_record()
    {
        using var factory = new PortRuntimeFactory("EchoAdapter");
        await ApprovalPortCases.PortSucceeds(factory);
    }

    [Fact]
    public async Task Model_without_port_calls_in_the_request_has_no_port_log_line()
    {
        using var factory = new PortRuntimeFactory("EchoAdapter");
        var client = factory.SignedIn();

        await PortFixture.Create(client, "Customer", "Acme");

        Assert.DoesNotContain(factory.Logs.Messages, m => m.StartsWith("Port "));
    }
}

/// <summary>The approval decision cases of the fixture's Onboarding (the same on SQLite and PostgreSQL).</summary>
internal static class ApprovalPortCases
{
    public static async Task PortFails(PortRuntimeFactory factory)
    {
        var client = factory.SignedIn();
        var record = await PortFixture.Create(client, "Onboarding", "Initech");
        var assignment = await PortFixture.Assignment(client, record) ?? throw new Xunit.Sdk.XunitException("no pending assignment");

        using var r = await PortFixture.Decide(client, assignment);

        Assert.Equal(HttpStatusCode.BadGateway, r.StatusCode);
        Assert.Equal(PortFixture.Refused, await r.Content.ReadAsStringAsync());
        Assert.Contains(factory.Logs.Messages, m => m.StartsWith("Port Customers.TaxRegistry failed for Customers.ConfirmOnboarding on POST ") &&
            m.Contains($"/api/approvals/{assignment}/decision") && m.Contains("InvalidOperationException: the key *** was refused"));
        // The decision is not stored: the assignment is still pending and the record did not change.
        Assert.Equal(assignment, await PortFixture.Assignment(client, record));
        var onboarding = await PortFixture.Read(client, "Onboarding", record);
        Assert.Equal("Draft", onboarding.GetProperty("status").GetString());
        Assert.Equal("de 123 456 789", onboarding.GetProperty("taxNumber").GetString());
    }

    public static async Task PortSucceeds(PortRuntimeFactory factory)
    {
        var client = factory.SignedIn();
        var record = await PortFixture.Create(client, "Onboarding", "Initech");
        var assignment = await PortFixture.Assignment(client, record) ?? throw new Xunit.Sdk.XunitException("no pending assignment");

        using var r = await PortFixture.Decide(client, assignment);

        Assert.True(r.StatusCode == HttpStatusCode.OK, await r.Content.ReadAsStringAsync());
        Assert.Equal("Approved", (await PortFixture.Json(r)).GetProperty("status").GetString());
        var onboarding = await PortFixture.Read(client, "Onboarding", record);
        Assert.Equal("Active", onboarding.GetProperty("status").GetString());
        Assert.Equal("DE123456789", onboarding.GetProperty("taxNumber").GetString());
        Assert.Equal("ok", onboarding.GetProperty("note").GetString());
        Assert.Null(await PortFixture.Assignment(client, record));
        Assert.Contains(factory.Logs.Messages, m => Regex.IsMatch(m, @"^Port Customers\.TaxRegistry\.Verify Succeeded in \d+ ms; request [0-9a-f]{32}$"));
    }
}
