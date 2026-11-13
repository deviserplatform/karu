using System.Net;
using Karu.Extensions;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Karu.Runtime.Tests;

/// <summary>
/// add-connector-ports task 10.1 (connector-settings "Missing values stop startup", "Values resolved at startup",
/// connector-ports "Runtime refuses an unbound port"): the runtime resolves the settings the bound adapters declare
/// before it checks migrations. Every test works on a temp copy of fixtures/ports and a temp user secrets store.
/// </summary>
public class ConnectorStartupTests
{
    private const string FixLine = "model has errors; fix them (see `karu validate`) before starting the runtime";
    private const string Secret = PortRuntimeFactory.Secret;

    private static Func<string, string?> Env(params (string Name, string Value)[] vars) =>
        n => n == "KARU_MODEL_COMMIT" ? "test" : vars.Where(v => v.Name == n).Select(v => v.Value).FirstOrDefault();

    /// <summary>A copy bound to <paramref name="adapter"/>; for Production without roles, permissions and approvals, so no dev
    /// identity (which the runtime refuses there) is needed.</summary>
    private static string Copy(string adapter, bool production, bool migrated = false)
    {
        var model = TestSupport.CopyFixture("ports", m =>
        {
            ExtensionFixture.SourcesBeforeBuild(m);
            PortFixture.Bind(m, adapter, "PT5S");
            if (production) PortFixture.WithoutRoles(m);
        });
        if (migrated) TestSupport.Migrate(model);
        return model;
    }

    private static string[] Args(string environment, bool baseUrl) =>
        ["--environment", environment, .. (baseUrl ? new[] { "--TaxRegistry:BaseUrl=https://registry.example/v1" } : [])];

    /// <summary>A user secrets store (and its HOME) of a temp folder, never the developer's own, holding <paramref name="secrets"/>.</summary>
    private static IDisposable UserSecrets(params (string Name, string Value)[] secrets)
    {
        var home = TestSupport.NewTempDir();
        if (secrets.Length > 0)
        {
            // The store of an id is %APPDATA%/Microsoft/UserSecrets/<id> where APPDATA is set, else $HOME/.microsoft/usersecrets/<id>.
            var json = "{" + string.Join(",", secrets.Select(s => $"\"{s.Name}\":\"{s.Value}\"")) + "}";
            foreach (var folder in new[] { Path.Combine(home, ".microsoft", "usersecrets", "karu-ports"), Path.Combine(home, "Microsoft", "UserSecrets", "karu-ports") })
            {
                Directory.CreateDirectory(folder);
                File.WriteAllText(Path.Combine(folder, "secrets.json"), json);
            }
        }
        return TestSupport.SetEnv(("HOME", home), ("APPDATA", home), ("USERPROFILE", home), ("DOTNET_USER_SECRETS_FALLBACK_DIR", null));
    }

    private static RuntimeStartupException Fails(string model, string[] args, Func<string, string?> env, int exit = 2)
    {
        var ex = Assert.Throws<RuntimeStartupException>(() => RuntimeHost.Build(new RuntimeOptions(model), args, null, env));
        Assert.True(ex.ExitCode == exit, $"exit {ex.ExitCode}: {ex.Message}");
        return ex;
    }

    private static string Call(WebApplication app) =>
        app.Services.GetRequiredService<PortGateway>().Call(new PortCallRequest(PortFixture.Port, "Verify",
            new Dictionary<string, object?> { ["taxNumber"] = "de 1", ["country"] = "DE" }, "request-1", 1, 1)).Get<string>("taxNumber");

    [Fact]
    public void Missing_secret_exits_2_with_KARU709_at_the_secret_reference_before_the_migration_check()
    {
        using var _ = UserSecrets();
        var model = Copy("HttpAdapter", production: true); // not migrated: a migration check first would exit 3

        var ex = Fails(model, Args("Production", baseUrl: true), Env());

        Assert.Equal(2, ex.Messages.Count);
        Assert.Matches(@"^infra/connectors\.yaml:9:\d+: error KARU709: Customers\.TaxRegistry needs 'apiKey' from the environment variable " +
            @"TAX_REGISTRY_API_KEY, which is not set; set it in the environment, or in Development run dotnet user-secrets set " +
            @"TAX_REGISTRY_API_KEY <value> --id karu-ports\.$", ex.Messages[0]);
        Assert.Equal(FixLine, ex.Messages[1]);
    }

    [Fact]
    public void Both_missing_exits_2_with_two_KARU709_in_file_order()
    {
        using var _ = UserSecrets();
        var model = Copy("HttpAdapter", production: true);

        var ex = Fails(model, Args("Production", baseUrl: false), Env());

        Assert.Equal(3, ex.Messages.Count);
        Assert.Matches(@"^infra/connectors\.yaml:8:\d+: error KARU709: Customers\.TaxRegistry needs 'baseUrl' from the configuration key " +
            @"TaxRegistry:BaseUrl, which has no value; set it in configuration, e\.g\. the environment variable TaxRegistry__BaseUrl\.$", ex.Messages[0]);
        Assert.Matches(@"^infra/connectors\.yaml:9:\d+: error KARU709: Customers\.TaxRegistry needs 'apiKey' ", ex.Messages[1]);
        Assert.Equal(FixLine, ex.Messages[2]);
    }

    [Fact]
    public void Secret_from_the_environment_starts_in_Production_and_the_adapter_reads_it()
    {
        using var _ = UserSecrets();
        var model = Copy("SecretAdapter", production: true, migrated: true);

        using var app = RuntimeHost.Build(new RuntimeOptions(model), Args("Production", baseUrl: false), null,
            Env((PortRuntimeFactory.SecretVariable, Secret)));

        Assert.Equal("key of 8 characters", Call(app)); // SecretAdapter declares apiKey only: baseUrl is not read, so not required
    }

    [Fact]
    public void User_secrets_are_ignored_outside_Development_and_read_in_Development()
    {
        using var _ = UserSecrets((PortRuntimeFactory.SecretVariable, Secret));

        var production = Copy("SecretAdapter", production: true, migrated: true);
        var ex = Fails(production, Args("Production", baseUrl: false), Env());
        Assert.Contains(ex.Messages, m => m.Contains("error KARU709: Customers.TaxRegistry needs 'apiKey' from the environment variable TAX_REGISTRY_API_KEY"));

        var development = Copy("SecretAdapter", production: false, migrated: true);
        using var app = RuntimeHost.Build(new RuntimeOptions(development), Args("Development", baseUrl: false), null, Env());
        Assert.Equal("key of 8 characters", Call(app));
    }

    [Fact]
    public void The_environment_wins_over_user_secrets_in_Development()
    {
        using var _ = UserSecrets((PortRuntimeFactory.SecretVariable, "the-store-value"));
        var model = Copy("SecretAdapter", production: false, migrated: true);

        using var app = RuntimeHost.Build(new RuntimeOptions(model), Args("Development", baseUrl: false), null,
            Env((PortRuntimeFactory.SecretVariable, Secret)));

        Assert.Equal("key of 8 characters", Call(app));
    }

    [Fact]
    public void Setting_values_may_live_in_the_user_secrets_store_in_Development()
    {
        using var _ = UserSecrets(("TaxRegistry:BaseUrl", "https://registry.example/v1"));
        var model = Copy("HttpAdapter", production: false, migrated: true);

        // baseUrl comes from the store (host configuration), apiKey from the environment: nothing is missing.
        using var app = RuntimeHost.Build(new RuntimeOptions(model), Args("Development", baseUrl: false), null,
            Env((PortRuntimeFactory.SecretVariable, Secret)));

        Assert.NotNull(app.Services.GetRequiredService<PortGateway>());
    }

    [Fact]
    public void Fake_adapter_needs_nothing_in_Development()
    {
        using var _ = UserSecrets();
        var model = Copy("EchoAdapter", production: false, migrated: true);

        using var app = RuntimeHost.Build(new RuntimeOptions(model), Args("Development", baseUrl: false), null, Env());

        Assert.Equal("DE1", Call(app));
    }

    [Fact]
    public void Runtime_refuses_an_unbound_port_with_KARU708_and_the_fix_line()
    {
        var model = Copy("EchoAdapter", production: false);
        File.Delete(Path.Combine(model, "infra", "connectors.yaml"));

        var ex = Fails(model, Args("Development", baseUrl: false), Env());

        Assert.Contains(ex.Messages, m => m.Contains("error KARU708: Customers.TaxRegistry is used by Customers.CheckTaxNumber but not bound in infra/connectors.yaml; " +
            "add bindings: { Customers.TaxRegistry: { adapter: <class> } }."));
        Assert.Equal(FixLine, ex.Messages[^1]);
    }

    [Fact]
    public void Model_without_bindings_starts_as_before_with_a_gateway_that_serves_no_port()
    {
        using var _ = UserSecrets();
        var model = TestSupport.CopyFixture("handlers", ExtensionFixture.SourcesBeforeBuild);
        TestSupport.Migrate(model);
        var logs = new CapturingLoggerProvider();

        using var app = RuntimeHost.Build(new RuntimeOptions(model), ["--environment", "Development"], b => b.AddProvider(logs), Env());

        Assert.Empty(app.Services.GetRequiredService<PortGateway>().Ports);
        Assert.DoesNotContain(logs.Messages, m => m.Contains("KARU709") || m.Contains("user secrets"));
    }

    [Fact]
    public async Task Secret_from_the_environment_reaches_the_http_adapter_with_the_base_url_setting()
    {
        using var listener = new HttpListener();
        var port = System.Net.Sockets.TcpListener.Create(0);
        port.Start();
        var number = ((IPEndPoint)port.LocalEndpoint).Port;
        port.Stop();
        listener.Prefixes.Add($"http://127.0.0.1:{number}/");
        listener.Start();
        string? received = null;
        var served = Task.Run(async () =>
        {
            var context = await listener.GetContextAsync();
            received = context.Request.Headers["X-Api-Key"];
            var bytes = System.Text.Encoding.UTF8.GetBytes("registry-says-ok");
            await context.Response.OutputStream.WriteAsync(bytes);
            context.Response.Close();
        });

        using var factory = new PortRuntimeFactory("HttpAdapter", baseUrl: $"http://127.0.0.1:{number}/");
        var client = factory.SignedIn();
        var id = await PortFixture.Create(client, "Customer", "Acme");
        using var r = await PortFixture.Run(client, "VerifyTaxNumber", id);

        Assert.True(r.StatusCode == HttpStatusCode.OK, await r.Content.ReadAsStringAsync());
        await served.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(Secret, received);
        Assert.Equal("registry-says-ok", (await PortFixture.Read(client, "Customer", id)).GetProperty("taxNumber").GetString());
    }
}
