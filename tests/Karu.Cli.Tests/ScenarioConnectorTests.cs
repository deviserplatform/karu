using Karu.Extensions;
using Karu.Extensions.Ports;
using Karu.Extensions.Sdk;
using Karu.Scenarios;
using Karu.Model;
using Karu.Model.Extensions;
using Karu.Metamodel.Infra;
using Microsoft.Extensions.Configuration.UserSecrets;
using System.Text.Json;

namespace Karu.Cli.Tests;

[Collection(CliCollection.Name)]
public class ScenarioConnectorTests(ScenarioProbeBuild built) : IClassFixture<ScenarioProbeBuild>
{
    [Fact]
    public void The_real_sample_fake_works_without_network_settings_oidc_or_background_workers()
    {
        using var fixture = new ScenarioFixture();
        var cwd = Environment.CurrentDirectory;
        var environment = Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT");
        var result = ScenarioPreparation.Prepare(fixture.Root, name => name == "KARU_MODEL_COMMIT" ? "connector-test" : null);
        Assert.True(result.Succeeded, string.Join('\n', result.Diagnostics));
        using var suite = result.Suite!;
        using var context = suite.OpenCase(suite.Cases[0]);
        var answer = Call(context, "DE 12345678");
        Assert.True(answer.Get<bool>("valid"));
        Assert.Equal("DE12345678", answer.Get<string>("taxNumber"));
        Assert.Equal(cwd, Environment.CurrentDirectory);
        Assert.Equal(environment, Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT"));
    }

    [Theory]
    [InlineData("store-config", "env-secret", true, true, true)]
    [InlineData("env-config", "store-secret", true, false, false)]
    [InlineData("dev-config", "store-secret", false, false, false)]
    [InlineData("file-config", "store-secret", false, false, false, false)]
    public void Development_configuration_and_environment_then_store_secret_precedence_match_runtime(
        string expectedConfig, string expectedSecret, bool environmentConfig, bool storeConfig, bool environmentSecret, bool developmentFile = true)
    {
        using var fixture = Probe();
        using var scope = new EnvironmentScope(fixture, environmentConfig ? "env-config" : null, environmentSecret ? "env-secret" : null);
        fixture.Write("appsettings.json", "{\"TaxRegistry\":{\"BaseUrl\":\"file-config\"}}");
        if (developmentFile) fixture.Write("appsettings.Development.json", "{\"TaxRegistry\":{\"BaseUrl\":\"dev-config\"}}");
        else File.Delete(Path.Combine(fixture.Root, "appsettings.Development.json"));
        var secrets = new Dictionary<string, string> { ["TAX_REGISTRY_API_KEY"] = "store-secret" };
        if (storeConfig) secrets["TaxRegistry:BaseUrl"] = "store-config";
        scope.WriteSecrets(secrets);
        var result = ScenarioPreparation.Prepare(fixture.Root);
        Assert.True(result.Succeeded, string.Join('\n', result.Diagnostics));
        using var suite = result.Suite!;
        using var context = suite.OpenCase(suite.Cases[0]);
        Assert.Equal(expectedConfig + "|" + expectedSecret, Call(context, "settings").Get<string>("taxNumber"));
    }

    [Fact]
    public void Missing_settings_keep_safe_Karu709_names_and_dispose_the_matched_prototype()
    {
        using var fixture = Probe();
        using var scope = new EnvironmentScope(fixture);
        File.Delete(Path.Combine(fixture.Root, "appsettings.json"));
        File.Delete(Path.Combine(fixture.Root, "appsettings.Development.json"));
        var result = ScenarioPreparation.Prepare(fixture.Root);
        Assert.False(result.Succeeded);
        Assert.Null(result.Suite);
        Assert.Equal(2, result.Diagnostics.Count(d => d.Code == "KARU709"));
        Assert.All(result.Diagnostics.Where(d => d.Code == "KARU709"), d => Assert.Equal("infra/connectors.yaml", d.File));
        Assert.Contains(result.Diagnostics, d => d.Message.Contains("TaxRegistry:BaseUrl", StringComparison.Ordinal));
        Assert.Contains(result.Diagnostics, d => d.Message.Contains("TAX_REGISTRY_API_KEY", StringComparison.Ordinal));
        AssertEveryConstructedAdapterDisposed(scope.ProbeFile, 1);
    }

    [Theory]
    [InlineData("project")]
    [InlineData("adapter")]
    public void Failed_full_matching_disposes_even_unbound_successfully_constructed_adapters(string fault)
    {
        using var fixture = Probe();
        using var scope = new EnvironmentScope(fixture);
        if (fault == "project") Directory.Delete(Path.Combine(fixture.Root, "extensions/Catalogue.Extensions/bin"), true);
        else
        {
            var path = Path.Combine(fixture.Root, "infra/connectors.yaml");
            File.WriteAllLines(path, File.ReadAllLines(path).Where(line => !line.TrimStart().StartsWith("apiKey:", StringComparison.Ordinal)));
        }
        var result = ScenarioPreparation.Prepare(fixture.Root);
        Assert.False(result.Succeeded);
        Assert.Null(result.Suite);
        Assert.Contains(result.Diagnostics, d => d.Code == (fault == "project" ? "KARU912" : "KARU931"));
        AssertEveryConstructedAdapterDisposed(scope.ProbeFile, 1);
    }

    [Theory]
    [InlineData("good", "Good.Extensions.IsPremium")]
    [InlineData("mismatch", "Mismatch.Extensions.IsPremium")]
    [InlineData("channels", "Channels.Extensions.CapturingChannel")]
    [InlineData("identity", "Identity.Extensions.MapGroups")]
    [InlineData("jobs", "Jobs.Extensions.RefreshPremiumFlags")]
    public async Task Loader_reports_constructed_contract_channel_and_identity_instances_even_when_output_is_rejected(string fixture, string expectedType)
    {
        var loaded = ModelLoader.Load(Path.Combine(ScenarioFixture.Repository(), "tests/Karu.Extensions.Tests/fixtures", fixture));
        var build = MetamodelBuilder.Build(loaded);
        Assert.False(build.HasErrors, string.Join('\n', build.Diagnostics));
        var instances = new List<object>();
        try
        {
            var result = ExtensionLoader.Load(loaded, build.Model!, build.Notifications, build.Connectors, build.Jobs, build.Identity, instances.Add);
            Assert.Equal(fixture == "mismatch", result.HasErrors);
            Assert.Contains(instances, instance => instance.GetType().FullName == expectedType);
            Assert.Equal(instances.Count, instances.Distinct(ReferenceEqualityComparer.Instance).Count());
        }
        finally
        {
            foreach (var instance in instances.AsEnumerable().Reverse())
                if (instance is IAsyncDisposable asynchronous) await asynchronous.DisposeAsync();
                else if (instance is IDisposable disposable) disposable.Dispose();
        }
    }

    [Theory]
    [InlineData("channels", "KARU928", "no config")]
    [InlineData("identity", "KARU934", "The mapper cannot start")]
    public async Task Safe_loader_policy_reaches_channel_and_identity_constructor_failures(string fixture, string code, string rawMessage)
    {
        var loaded = ModelLoader.Load(Path.Combine(ScenarioFixture.Repository(), "tests/Karu.Extensions.Tests/fixtures", fixture));
        var build = MetamodelBuilder.Build(loaded);
        Assert.False(build.HasErrors, string.Join('\n', build.Diagnostics));
        var notifications = fixture == "channels"
            ? new NotificationBindingDef([new ChannelBindingDef("inApp", "InAppChannel"), new ChannelBindingDef("capture", "ThrowingConstructorChannel")], ["inApp"])
            : build.Notifications;
        var provider = build.Identity?.Provider;
        var identity = fixture == "identity"
            ? new IdentityDef(build.Identity!.DevUsers, new IdentityProviderDef(provider!.Authority, provider.ClientId, provider.ClientSecret,
                provider.Scopes, provider.RolesClaim, provider.NameClaim, "ThrowingMapper"))
            : build.Identity;
        var instances = new List<object>();
        try
        {
            var result = ExtensionLoader.Load(loaded, build.Model!, notifications, build.Connectors, build.Jobs, identity,
                instances.Add, static _ => "safe fixture failure");
            var diagnostic = Assert.Single(result.Diagnostics, item => item.Code == code);
            Assert.Contains("safe fixture failure", diagnostic.Message);
            Assert.DoesNotContain(rawMessage, diagnostic.Message);
        }
        finally
        {
            foreach (var instance in instances.AsEnumerable().Reverse())
                if (instance is IAsyncDisposable asynchronous) await asynchronous.DisposeAsync();
                else if (instance is IDisposable disposable) disposable.Dispose();
        }
    }

    [Fact]
    public void Copied_pdb_duplicate_diagnostics_display_both_sources_without_host_paths()
    {
        using var fixture = Probe();
        using var scope = new EnvironmentScope(fixture, "env-config", "env-secret");
        fixture.ImportProject(built.Fixture.Root, "Twin.Extensions");
        var result = ScenarioPreparation.Prepare(fixture.Root);
        Assert.False(result.Succeeded);
        var duplicate = Assert.Single(result.Diagnostics, diagnostic => diagnostic.Code == "KARU919");
        Assert.Equal("extensions/Twin.Extensions/IsPremiumTwin.cs", duplicate.File);
        Assert.Contains("(extensions/Catalogue.Extensions/IsPremium.cs:", duplicate.Message);
        var output = string.Join('\n', result.Diagnostics);
        Assert.DoesNotContain(fixture.Root, output);
        Assert.DoesNotContain(built.Fixture.Root, output);
        Assert.DoesNotContain(ScenarioFixture.Repository(), output);
    }

    [Theory]
    [InlineData("settings")]
    [InlineData("matching")]
    public void Preparation_reports_cleanup_failure_alongside_its_original_diagnostics(string fault)
    {
        using var fixture = Probe();
        using var scope = new EnvironmentScope(fixture);
        Environment.SetEnvironmentVariable("SCENARIO_PROBE_FAIL_DISPOSE", "true");
        if (fault == "matching") Directory.Delete(Path.Combine(fixture.Root, "extensions/Catalogue.Extensions/bin"), true);
        else
        {
            File.Delete(Path.Combine(fixture.Root, "appsettings.json"));
            File.Delete(Path.Combine(fixture.Root, "appsettings.Development.json"));
        }
        var result = ScenarioPreparation.Prepare(fixture.Root);
        Assert.False(result.Succeeded);
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Code == (fault == "matching" ? "KARU912" : "KARU709"));
        Assert.Contains(result.Problems, problem => problem.Actual == "Scenario preparation resource cleanup failed.");
        Assert.DoesNotContain("fixture disposer failure", string.Join('\n', result.Problems.Select(p => p.Actual)));
        AssertEveryConstructedAdapterDisposed(scope.ProbeFile, 1);
    }

    [Theory]
    [InlineData("adapter", "KARU931")]
    [InlineData("contract", "KARU920")]
    [InlineData("job", "KARU933")]
    public void Matching_constructor_diagnostics_do_not_expose_exception_secrets_sql_or_host_paths(string kind, string code)
    {
        using var fixture = Probe();
        using var scope = new EnvironmentScope(fixture, "env-config", "env-secret");
        var failureFlag = kind switch { "adapter" => "SCENARIO_PROBE_FAIL_MATCHING_CTOR", "contract" => "SCENARIO_PROBE_FAIL_CONTRACT_CTOR", _ => "SCENARIO_PROBE_FAIL_JOB_CTOR" };
        Environment.SetEnvironmentVariable(failureFlag, "true");
        var result = ScenarioPreparation.Prepare(fixture.Root);
        Assert.False(result.Succeeded);
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Code == code);
        Assert.All(result.Diagnostics, diagnostic => Assert.False(Path.IsPathFullyQualified(diagnostic.File), diagnostic.File));
        var output = string.Join('\n', result.Diagnostics.Select(d => d.ToString()).Concat(result.Problems.Select(p => p.Actual)));
        Assert.DoesNotContain("env-secret", output);
        Assert.DoesNotContain(scope.ProbeFile, output);
        Assert.DoesNotContain("SELECT private_value", output);
        Assert.DoesNotContain("unsafe-init", output);
    }

    [Theory]
    [InlineData("success", false)]
    [InlineData("matching", false)]
    [InlineData("settings", false)]
    [InlineData("matching", true)]
    [InlineData("settings", true)]
    public void Job_validation_prototypes_are_owned_but_never_executed(string fault, bool cleanupThrows)
    {
        using var fixture = Probe();
        using var scope = new EnvironmentScope(fixture, fault == "settings" ? null : "env-config", fault == "settings" ? null : "env-secret");
        if (cleanupThrows) Environment.SetEnvironmentVariable("SCENARIO_PROBE_FAIL_JOB_DISPOSE", "true");
        if (fault == "matching") Directory.Delete(Path.Combine(fixture.Root, "extensions/Customers.Extensions/bin"), true);
        if (fault == "settings")
        {
            File.Delete(Path.Combine(fixture.Root, "appsettings.json"));
            File.Delete(Path.Combine(fixture.Root, "appsettings.Development.json"));
        }
        var result = ScenarioPreparation.Prepare(fixture.Root);
        Assert.Equal(fault == "success", result.Succeeded);
        using (var suite = result.Suite)
        {
            if (suite != null)
                using (var context = suite.OpenCase(suite.Cases[0])) Assert.True(File.Exists(context.DatabaseFile));
            else Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Code == (fault == "matching" ? "KARU912" : "KARU709"));
        }
        var entries = File.ReadAllLines(scope.ProbeFile).Select(line => line.Split(' ')).ToArray();
        var created = Assert.Single(entries, entry => entry[0] == "job-created")[1];
        Assert.Equal(created, Assert.Single(entries, entry => entry[0] == "job-disposed")[1]);
        Assert.DoesNotContain(entries, entry => entry[0] == "job-ran");
        Assert.Equal(cleanupThrows, result.Problems.Any(problem => problem.Actual == "Scenario preparation resource cleanup failed."));
        Assert.DoesNotContain("private job disposer failure", string.Join('\n', result.Problems.Select(problem => problem.Actual)));
    }

    [Fact]
    public async Task Contract_state_is_case_local_and_async_disposal_covers_prototypes_and_cases()
    {
        using var fixture = Probe();
        using var scope = new EnvironmentScope(fixture, "env-config", "env-secret");
        Environment.SetEnvironmentVariable("SCENARIO_PROBE_STATEFUL_CONTRACT", "true");
        var result = ScenarioPreparation.Prepare(fixture.Root);
        Assert.True(result.Succeeded, string.Join('\n', result.Diagnostics));
        var suite = result.Suite!;
        using (var first = suite.OpenCase(suite.Cases[0]))
        {
            Assert.True(await Premium(first));
            Assert.False(await Premium(first));
        }
        using (var second = suite.OpenCase(suite.Cases[0])) Assert.True(await Premium(second));
        suite.Dispose();
        var entries = File.ReadAllLines(scope.ProbeFile).Select(line => line.Split(' ')).ToArray();
        var created = entries.Where(entry => entry[0] == "contract-created").Select(entry => entry[1]).ToArray();
        Assert.Equal(3, created.Length);
        Assert.Equal(3, created.Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(created.Order(StringComparer.Ordinal), entries.Where(entry => entry[0] == "contract-disposed").Select(entry => entry[1]).Order(StringComparer.Ordinal));

        static async Task<bool> Premium(ScenarioContext context)
        {
            var answer = await context.Invoker.InvokeAsync("Catalogue.IsPremium", JsonSerializer.SerializeToElement(new { price = 10m }));
            Assert.Null(answer.Failure);
            return answer.Value!.Value.GetBoolean();
        }
    }

    [Fact]
    public void Adapter_state_is_case_local_gateway_is_closed_and_all_instances_are_disposed_once()
    {
        using var fixture = Probe();
        using var scope = new EnvironmentScope(fixture, "env-config", "env-secret");
        var result = ScenarioPreparation.Prepare(fixture.Root);
        Assert.True(result.Succeeded, string.Join('\n', result.Diagnostics));
        var suite = result.Suite!;
        Karu.Extensions.PortGateway gateway;
        using (var first = suite.OpenCase(suite.Cases[0]))
        {
            Assert.Equal("1", Call(first, "count").Get<string>("taxNumber"));
            Assert.Equal("2", Call(first, "count").Get<string>("taxNumber"));
            gateway = first.Gateway;
        }
        Assert.Throws<ObjectDisposedException>(() => gateway.Call(Request("count")));
        using (var second = suite.OpenCase(suite.Cases[0])) Assert.Equal("1", Call(second, "count").Get<string>("taxNumber"));
        suite.Dispose();
        AssertEveryConstructedAdapterDisposed(scope.ProbeFile, 3);
    }

    [Fact]
    public void Bindings_sharing_an_adapter_keep_one_instance_within_each_case()
    {
        using var fixture = Probe();
        using var scope = new EnvironmentScope(fixture, "env-config", "env-secret");
        var model = Path.Combine(fixture.Root, "features/customers/customers.app.yaml");
        File.WriteAllText(model, File.ReadAllText(model).Replace("ports:\n", """
            ports:
              Mirror:
                kind: connector
                operations:
                  Verify: { input: { taxNumber: string, country: string }, output: { valid: bool, taxNumber: string } }

            """, StringComparison.Ordinal));
        File.AppendAllText(Path.Combine(fixture.Root, "infra/connectors.yaml"), """
              Customers.Mirror:
                adapter: FakeTaxRegistry
                settings:
                  baseUrl: { setting: 'TaxRegistry:BaseUrl' }
                  apiKey: { secret: TAX_REGISTRY_API_KEY }
            """ + "\n");
        var result = ScenarioPreparation.Prepare(fixture.Root);
        Assert.True(result.Succeeded, string.Join('\n', result.Diagnostics));
        using var suite = result.Suite!;
        using (var first = suite.OpenCase(suite.Cases[0]))
        {
            Assert.Equal("1", Call(first, "count").Get<string>("taxNumber"));
            Assert.Equal("2", first.Gateway.Call(Request("count", "Customers.Mirror")).Get<string>("taxNumber"));
        }
        using (var second = suite.OpenCase(suite.Cases[0]))
            Assert.Equal("1", second.Gateway.Call(Request("count", "Customers.Mirror")).Get<string>("taxNumber"));
        suite.Dispose();
        AssertEveryConstructedAdapterDisposed(scope.ProbeFile, 3);
    }

    [Fact]
    public void Preparation_holds_its_prototypes_until_live_contexts_are_disposed()
    {
        using var fixture = Probe();
        using var scope = new EnvironmentScope(fixture, "env-config", "env-secret");
        var result = ScenarioPreparation.Prepare(fixture.Root);
        Assert.True(result.Succeeded, string.Join('\n', result.Diagnostics));
        var suite = result.Suite!;
        var context = suite.OpenCase(suite.Cases[0]);
        suite.Dispose();
        var entries = File.ReadAllLines(scope.ProbeFile).Select(l => l.Split(' ')).ToArray();
        var created = entries.Where(e => e[0] == "created").Select(e => e[1]).ToArray();
        Assert.Equal(new[] { created[1], created[0] }, entries.Where(e => e[0] == "disposed").Select(e => e[1]));
        Assert.False(Directory.Exists(context.Directory));
    }

    [Fact]
    public void Connector_exception_details_are_redacted_and_constructor_failure_removes_private_storage()
    {
        using var fixture = Probe();
        using var scope = new EnvironmentScope(fixture, "env-config", "env-secret");
        using (var suite = ScenarioPreparation.Prepare(fixture.Root).Suite!)
        using (var context = suite.OpenCase(suite.Cases[0]))
        {
            var failure = Assert.Throws<PortException>(() => Call(context, "throw"));
            Assert.DoesNotContain("env-secret", failure.Detail);
            Assert.DoesNotContain("env-config", failure.Detail);
            Assert.DoesNotContain("env-secret", failure.Message);
        }
        AssertEveryConstructedAdapterDisposed(scope.ProbeFile, 2);
        File.Delete(scope.ProbeFile);
        Environment.SetEnvironmentVariable("SCENARIO_PROBE_FAIL_CTOR", "true");
        using (var suite = ScenarioPreparation.Prepare(fixture.Root).Suite!)
        {
            var before = Directory.GetDirectories(Path.GetTempPath(), "karu-scenario-case-*").Order(StringComparer.Ordinal).ToArray();
            var failure = Assert.Throws<ScenarioFailure>(() => suite.OpenCase(suite.Cases[0]));
            Assert.Equal(ScenarioPhase.Setup, failure.Phase);
            Assert.DoesNotContain("fixture constructor failure", failure.Message);
            Assert.Equal(before, Directory.GetDirectories(Path.GetTempPath(), "karu-scenario-case-*").Order(StringComparer.Ordinal));
        }
        AssertEveryConstructedAdapterDisposed(scope.ProbeFile, 1);
    }

    ScenarioFixture Probe()
    {
        var fixture = new ScenarioFixture();
        try
        {
            fixture.ImportBuild(built.Fixture, "Customers.Extensions");
            fixture.ImportBuild(built.Fixture, "Catalogue.Extensions");
            fixture.Write("infra/connectors.yaml", """
                bindings:
                  Customers.TaxRegistry:
                    adapter: FakeTaxRegistry
                    settings:
                      baseUrl: { setting: 'TaxRegistry:BaseUrl' }
                      apiKey: { secret: TAX_REGISTRY_API_KEY }
                """ + "\n");
            return fixture;
        }
        catch { fixture.Dispose(); throw; }
    }

    static PortCallRequest Request(string input, string port = "Customers.TaxRegistry") => new(port, "Verify",
        new Dictionary<string, object?> { ["taxNumber"] = input, ["country"] = "DE" }, "scenario-probe", 1, 1);
    static PortValues Call(ScenarioContext context, string input) => context.Gateway.Call(Request(input));
    static void AssertEveryConstructedAdapterDisposed(string path, int expected)
    {
        var entries = File.ReadAllLines(path).Select(l => l.Split(' ')).ToArray();
        var created = entries.Where(e => e[0] == "created").Select(e => e[1]).ToArray();
        var disposed = entries.Where(e => e[0] == "disposed").Select(e => e[1]).ToArray();
        Assert.Equal(expected, created.Length);
        Assert.Equal(expected, created.Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(created.Order(StringComparer.Ordinal), disposed.Order(StringComparer.Ordinal));
    }

    sealed class EnvironmentScope : IDisposable
    {
        readonly Dictionary<string, string?> _before;
        readonly string _root;
        public string ProbeFile { get; }
        public EnvironmentScope(ScenarioFixture fixture, string? config = null, string? secret = null)
        {
            _root = fixture.Root;
            ProbeFile = Path.Combine(_root, "probe-instances.txt");
            var values = new Dictionary<string, string?> { ["APPDATA"] = Path.Combine(_root, "private-user-store"),
                ["TaxRegistry__BaseUrl"] = config, ["TAX_REGISTRY_API_KEY"] = secret, ["SCENARIO_PROBE_FILE"] = ProbeFile,
                ["SCENARIO_PROBE_FAIL_CTOR"] = null, ["SCENARIO_PROBE_FAIL_MATCHING_CTOR"] = null,
                ["SCENARIO_PROBE_FAIL_CONTRACT_CTOR"] = null, ["SCENARIO_PROBE_STATEFUL_CONTRACT"] = null,
                ["SCENARIO_PROBE_FAIL_JOB_CTOR"] = null, ["SCENARIO_PROBE_FAIL_JOB_DISPOSE"] = null,
                ["SCENARIO_PROBE_FAIL_DISPOSE"] = null, ["ASPNETCORE_ENVIRONMENT"] = "Production" };
            _before = values.ToDictionary(p => p.Key, p => Environment.GetEnvironmentVariable(p.Key));
            foreach (var pair in values) Environment.SetEnvironmentVariable(pair.Key, pair.Value);
        }
        public void WriteSecrets(IReadOnlyDictionary<string, string> values)
        {
            var path = PathHelper.GetSecretsPathFromSecretsId(UserSecretsId.For("backoffice"));
            Assert.StartsWith(_root + Path.DirectorySeparatorChar, path, StringComparison.Ordinal);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, JsonSerializer.Serialize(values));
        }
        public void Dispose() { foreach (var pair in _before) Environment.SetEnvironmentVariable(pair.Key, pair.Value); }
    }
}

public sealed class ScenarioProbeBuild : IDisposable
{
    internal ScenarioFixture Fixture { get; } = new();
    public ScenarioProbeBuild()
    {
        try
        {
            var source = Path.Combine(ScenarioFixture.Repository(), "tests/Karu.Cli.Tests/fixtures/scenarios/connectors/FakeTaxRegistry.cs.txt");
            Fixture.Write("extensions/Customers.Extensions/FakeTaxRegistry.cs", File.ReadAllText(source));
            Fixture.BuildExtension("Customers.Extensions");
            var contract = Path.Combine(ScenarioFixture.Repository(), "tests/Karu.Cli.Tests/fixtures/scenarios/context/IsPremium.cs.txt");
            Fixture.Write("extensions/Catalogue.Extensions/IsPremium.cs", File.ReadAllText(contract));
            var job = Path.Combine(ScenarioFixture.Repository(), "tests/Karu.Cli.Tests/fixtures/scenarios/context/RefreshPremiumFlags.cs.txt");
            Fixture.Write("extensions/Catalogue.Extensions/RefreshPremiumFlags.cs", File.ReadAllText(job));
            Fixture.BuildExtension("Catalogue.Extensions");
            var twin = Path.Combine(ScenarioFixture.Repository(), "tests/Karu.Extensions.Tests/fixtures/twin");
            Fixture.ImportProject(twin, "Twin.Extensions");
            Fixture.BuildExtension("Twin.Extensions", twin);
        }
        catch { Fixture.Dispose(); throw; }
    }
    public void Dispose() => Fixture.Dispose();
}
