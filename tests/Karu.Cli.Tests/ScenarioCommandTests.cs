using Karu.Cli;

namespace Karu.Cli.Tests;

[Collection(CliCollection.Name)]
public class ScenarioCommandTests
{
    static (int Exit, string Out, string Err) Run(params string[] args)
    {
        var stdout = new StringWriter(); var stderr = new StringWriter();
        var exit = Program.Run(args, stdout, stderr);
        return (exit, stdout.ToString(), stderr.ToString());
    }

    [Fact]
    public void Documented_whole_and_feature_commands_run_real_cases_with_injected_writers_and_deterministic_output()
    {
        using var fixture = new ScenarioFixture("command");
        var sentinel = File.ReadAllBytes(fixture.DeploymentFile);
        var first = Run("test", fixture.Root);
        Assert.Equal(0, first.Exit);
        Assert.Equal("", first.Err);
        Assert.Contains("PASS features/clock/clock.scenarios.yaml:2 Default fixed clock", first.Out);
        Assert.Contains("PASS features/clock/clock.scenarios.yaml:6 Explicit offset clock", first.Out);
        Assert.Contains("2 scenario(s), 2 passed, 0 failed", first.Out);
        Assert.Equal(first, Run("test", fixture.Root, "clock"));
        Assert.Equal(first, Run("test", fixture.Root));
        Assert.Equal(sentinel, File.ReadAllBytes(fixture.DeploymentFile));
    }

    [Theory]
    [InlineData("absent")]
    [InlineData("empty")]
    public void Zero_cases_validate_the_model_but_do_not_open_storage_or_load_runner_output(string kind)
    {
        using var fixture = new ScenarioFixture("command");
        var file = Path.Combine(fixture.Root, "features/clock/clock.scenarios.yaml");
        if (kind == "absent") File.Delete(file); else File.WriteAllText(file, "scenarios: []\n");
        Directory.Delete(Path.Combine(fixture.Root, "migrations"), true);
        fixture.Write("extensions/Unbuilt/Unbuilt.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>");
        var result = Run("test", fixture.Root, "clock");
        Assert.Equal((0, "0 scenario(s)" + Environment.NewLine, ""), result);
        Assert.False(Directory.Exists(Path.Combine(fixture.Root, "extensions/Unbuilt/bin")));
        Assert.False(Directory.Exists(Path.Combine(fixture.Root, "extensions/Unbuilt/obj")));
        Assert.Equal("DEPLOYMENT SENTINEL, NOT SQLITE", File.ReadAllText(fixture.DeploymentFile));
    }

    [Fact]
    public void Feature_selection_uses_exact_manifest_names_and_validates_every_feature_before_selection()
    {
        using var fixture = StepFixture.Create(StepFixture.ProductGiven,
            "- { command: DiscontinueProduct, on: TV, as: { role: Manager } }", "{ Product: [{ sku: TV, status: Discontinued }] }");
        var catalogue = Run("test", fixture.Root, "catalogue");
        Assert.Equal(0, catalogue.Exit);
        Assert.Contains("Engine actions", catalogue.Out);
        Assert.Equal("0 scenario(s)" + Environment.NewLine, Run("test", fixture.Root, "customers").Out);
        Assert.Equal(2, Run("test", fixture.Root, "Catalogue").Exit);
        var path = Path.Combine(fixture.Root, "features/catalogue/catalogue.scenarios.yaml");
        File.WriteAllText(path, File.ReadAllText(path).Replace("DiscontinueProduct", "DiscontineProduct"));
        var invalid = Run("test", fixture.Root, "customers");
        Assert.Equal(1, invalid.Exit);
        Assert.Equal("", invalid.Out);
        Assert.Contains("KARU328", invalid.Err);
        Assert.Contains("DiscontineProduct", invalid.Err);
    }

    [Fact]
    public void Broken_expectation_returns_one_and_continues_later_cases_with_precise_expected_actual_details()
    {
        using var fixture = new ScenarioFixture("command");
        var path = Path.Combine(fixture.Root, "features/clock/clock.scenarios.yaml");
        File.WriteAllText(path, File.ReadAllText(path).Replace("2026-01-01T00:00:00Z", "2026-01-02T00:00:00Z"));
        var result = Run("test", fixture.Root);
        Assert.Equal(1, result.Exit);
        Assert.Equal("", result.Err);
        Assert.Contains("FAIL features/clock/clock.scenarios.yaml:5 Default fixed clock", result.Out);
        Assert.Contains("PASS features/clock/clock.scenarios.yaml:6 Explicit offset clock", result.Out);
        Assert.Contains("expected:", result.Out);
        Assert.Contains("actual:", result.Out);
        Assert.Contains("2026-01-02", result.Out);
        Assert.Contains("2026-01-01", result.Out);
        Assert.Contains("2 scenario(s), 1 passed, 1 failed", result.Out);
    }

    [Fact]
    public void Missing_extension_output_fails_without_building_and_missing_migrations_report_case_failures()
    {
        using var fixture = new ScenarioFixture();
        Directory.Delete(Path.Combine(fixture.Root, "extensions/Catalogue.Extensions/bin"), true);
        var missing = Run("test", fixture.Root);
        Assert.Equal(1, missing.Exit);
        Assert.Contains("KARU912", missing.Err);
        Assert.Equal("", missing.Out);
        Assert.False(Directory.Exists(Path.Combine(fixture.Root, "extensions/Catalogue.Extensions/obj")));
        using var clock = new ScenarioFixture("command");
        Directory.Delete(Path.Combine(clock.Root, "migrations"), true);
        var setup = Run("test", clock.Root);
        Assert.Equal(1, setup.Exit);
        Assert.Equal(2, setup.Out.Split('\n').Count(l => l.StartsWith("FAIL ", StringComparison.Ordinal)));
        Assert.Contains("Committed SQLite migrations are required", setup.Out);
    }

    [Fact]
    public void Cross_feature_commands_and_fake_connectors_use_the_full_model_without_oidc_or_jobs()
    {
        using var fixture = StepFixture.Create("""
            Customers.Customer:
              - { number: C1, name: Ada, email: ada@example.test, segment: Business, taxNumber: 'CH 1234.5678', billing: { line1: One, city: Bern, postalCode: '3000', country: CH } }
            """, "- { command: Customers.VerifyTaxNumber, on: C1, as: { role: Manager } }",
            "{ Customers.Customer: [{ number: C1, taxNumber: CH12345678 }] }");
        var result = Run("test", fixture.Root, "catalogue");
        Assert.Equal(0, result.Exit);
        Assert.Contains("1 scenario(s), 1 passed, 0 failed", result.Out);
        Assert.DoesNotContain("Quartz", result.Out + result.Err);
        Assert.DoesNotContain("OIDC", result.Out + result.Err);
    }

    [Fact]
    public void Selected_feature_can_seed_a_forward_required_reference_into_another_feature()
    {
        using var fixture = new ScenarioFixture("context/clock");
        var manifest = Path.Combine(fixture.Root, "app.yaml");
        File.WriteAllText(manifest, File.ReadAllText(manifest).Replace("features: [clock]", "features: [clock, other]"));
        var app = Path.Combine(fixture.Root, "features/clock/clock.app.yaml");
        File.WriteAllText(app, File.ReadAllText(app).Replace("      createdAt:", "      peer: { ref: Other.Node, required: true }\n      createdAt:"));
        fixture.Write("features/other/other.app.yaml", "entities:\n  Node:\n    fields:\n      key: { type: string, required: true, unique: true }\n");
        fixture.Write("features/clock/clock.scenarios.yaml", """
            scenarios:
              - name: Cross feature dependency
                given:
                  Entry: [{ key: K, peer: N }]
                  Other.Node: [{ key: N }]
                when: { command: Touch, on: K, as: { role: Manager } }
                expect: { Entry: [{ key: K, peer: N }] }
            """);
        Directory.Delete(Path.Combine(fixture.Root, "migrations"), true);
        var output = new StringWriter();
        Assert.True(Program.Run(["migrations", "add", fixture.Root, "cross_feature"], output, output) == 0, output.ToString());
        var result = Run("test", fixture.Root, "clock");
        Assert.Equal(0, result.Exit);
        Assert.Contains("Cross feature dependency", result.Out);
        Assert.Contains("1 scenario(s), 1 passed, 0 failed", result.Out);
    }

    [Fact]
    public void Validate_on_a_mistyped_owned_fixture_has_the_exact_Karu328_location_and_never_opens_storage()
    {
        using var fixture = new ScenarioFixture("command");
        var file = Path.Combine(fixture.Root, "features/clock/clock.scenarios.yaml");
        var source = File.ReadAllText(file);
        var offset = source.IndexOf("command: Touch", StringComparison.Ordinal);
        File.WriteAllText(file, source[..offset] + "command: Tuch" + source[(offset + "command: Touch".Length)..]);
        var before = File.ReadAllBytes(fixture.DeploymentFile);
        var result = Run("validate", fixture.Root);
        Assert.Equal(1, result.Exit);
        Assert.Equal("", result.Err);
        Assert.Equal("features/clock/clock.scenarios.yaml:4:22: error KARU328: scenario 'Default fixed clock': command 'Tuch' was not found in Clock; did you mean 'Touch'?" + Environment.NewLine +
            "1 error(s), 0 warning(s)" + Environment.NewLine, result.Out);
        Assert.Equal(before, File.ReadAllBytes(fixture.DeploymentFile));
    }

    [Theory]
    [InlineData("test")]
    [InlineData("test|--help")]
    [InlineData("test|folder|--all")]
    [InlineData("test|folder|feature|extra")]
    public void Invalid_argument_count_and_options_return_usage_two(string command)
    {
        var result = Run(command.Split('|'));
        Assert.Equal(2, result.Exit);
        Assert.Equal("", result.Out);
        Assert.Contains("Usage: karu", result.Err);
    }
}
