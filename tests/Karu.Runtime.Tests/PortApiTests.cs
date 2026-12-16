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
/// add-connector-ports task 10.2 on SQLite: the cases of <see cref="PortApiCases"/> and <see cref="ApprovalPortCases"/>.
/// </summary>
public class PortApiTests
{
    [Fact]
    public Task Handler_calls_its_port_and_the_stored_tax_number_is_the_registrys_form() => PortApiCases.Handler_calls_its_port_and_the_stored_tax_number_is_the_registrys_form(false);

    [Fact]
    public Task Handler_answer_the_registry_refuses_is_422_and_nothing_is_stored() => PortApiCases.Handler_answer_the_registry_refuses_is_422_and_nothing_is_stored(false);

    [Fact]
    public Task Throwing_adapter_is_502_portFailed_with_the_secret_redacted_in_the_log_line() => PortApiCases.Throwing_adapter_is_502_portFailed_with_the_secret_redacted_in_the_log_line(false);

    [Fact]
    public Task Slow_adapter_is_502_within_about_the_one_second_timeout_and_nothing_is_saved() => PortApiCases.Slow_adapter_is_502_within_about_the_one_second_timeout_and_nothing_is_saved(false);

    [Fact]
    public Task Handler_turns_a_port_failure_into_a_422_refusal() => PortApiCases.Handler_turns_a_port_failure_into_a_422_refusal(false);

    [Fact]
    public Task Port_the_contract_does_not_use_is_500_extensionFailed_naming_the_handler_and_the_port_in_the_log() => PortApiCases.Port_the_contract_does_not_use_is_500_extensionFailed_naming_the_handler_and_the_port_in_the_log(false);

    [Fact]
    public Task Port_call_in_a_write_made_by_an_event_subscriber_is_500_extensionFailed_and_the_lead_is_not_saved() => PortApiCases.Port_call_in_a_write_made_by_an_event_subscriber_is_500_extensionFailed_and_the_lead_is_not_saved(false);

    [Fact]
    public Task Model_without_port_calls_in_the_request_has_no_port_log_line() => PortApiCases.Model_without_port_calls_in_the_request_has_no_port_log_line(false);

    [Fact]
    public Task Approval_decision_whose_completion_command_calls_a_failing_port_is_502_and_the_decision_is_not_stored() => ApprovalPortCases.PortFails(false);

    [Fact]
    public Task Approval_decision_whose_completion_command_calls_its_port_completes_the_record() => ApprovalPortCases.PortSucceeds(false);
}
