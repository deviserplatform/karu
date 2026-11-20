using Karu.Scenarios;

namespace Karu.Cli.Tests;

[Collection(CliCollection.Name)]
public class ScenarioReportingTests(ScenarioProbeBuild built) : IClassFixture<ScenarioProbeBuild>
{
    [Fact]
    public void Passing_output_has_the_exact_documented_result_and_count_lines()
    {
        using var fixture = StepFixture.Create("{}", "- { create: { entity: Brand, set: { name: Good } }, as: { role: Manager } }", "{ Brand: [{ name: Good }] }");
        using var suite = StepFixture.Prepare(fixture);
        var output = new StringWriter();
        ScenarioReporter.Write(ScenarioRunner.Run(suite), output);
        Assert.Equal("PASS features/catalogue/catalogue.scenarios.yaml:2 Engine actions" + Environment.NewLine +
            "1 scenario(s), 1 passed, 0 failed" + Environment.NewLine, output.ToString());
    }

    [Fact]
    public void Reports_one_positioned_result_per_case_with_all_mismatches_and_stable_expected_actual_output()
    {
        using var fixture = StepFixture.Create(StepFixture.ProductGiven,
            "- { command: PublishProduct, on: TV, as: { role: Manager } }",
            "{ forbidden: true, Product: [{ sku: TV, status: Draft }], Brand: [{ name: Missing }] }");
        using var suite = StepFixture.Prepare(fixture);
        var outputs = new List<string>();
        for (var i = 0; i < 2; i++)
        {
            var writer = new StringWriter();
            ScenarioReporter.Write(ScenarioRunner.Run(suite), writer);
            outputs.Add(writer.ToString());
        }
        Assert.Equal(outputs[0], outputs[1]);
        Assert.Single(outputs[0].Split('\n'), l => l.StartsWith("FAIL ", StringComparison.Ordinal));
        Assert.Equal(2, outputs[0].Split("expected:").Length - 1);
        Assert.Equal(2, outputs[0].Split("actual:").Length - 1);
        Assert.Contains("features/catalogue/catalogue.scenarios.yaml:", outputs[0]);
        Assert.Contains("1 scenario(s), 0 passed, 1 failed", outputs[0]);
        Assert.DoesNotContain(fixture.Root, outputs[0]);
        Assert.DoesNotContain("SELECT ", outputs[0]);
        Assert.DoesNotContain(" at Karu.", outputs[0]);
    }

    [Fact]
    public void A_real_throwing_disposer_changes_the_case_to_FAIL_and_still_removes_its_private_database()
    {
        using var fixture = new ScenarioFixture();
        fixture.ImportBuild(built.Fixture, "Customers.Extensions");
        fixture.ImportBuild(built.Fixture, "Catalogue.Extensions");
        fixture.Write("infra/connectors.yaml", """
            bindings:
              Customers.TaxRegistry:
                adapter: FakeTaxRegistry
                settings:
                  baseUrl: { setting: 'TaxRegistry:BaseUrl' }
                  apiKey: { secret: TAX_REGISTRY_API_KEY }
            """);
        fixture.Write("appsettings.json", "{\"TaxRegistry\":{\"BaseUrl\":\"https://example.invalid\"}}");
        var prepared = ScenarioPreparation.Prepare(fixture.Root, n => n == "TAX_REGISTRY_API_KEY" ? "fixture-secret" : null);
        Assert.True(prepared.Succeeded, string.Join('\n', prepared.Diagnostics));
        var suite = prepared.Suite!;
        var flag = Environment.GetEnvironmentVariable("SCENARIO_PROBE_FAIL_DISPOSE");
        var before = Directory.GetDirectories(Path.GetTempPath(), "karu-scenario-case-*").Order().ToArray();
        try
        {
            Environment.SetEnvironmentVariable("SCENARIO_PROBE_FAIL_DISPOSE", "true");
            var result = Assert.Single(ScenarioRunner.Run(suite));
            Assert.False(result.Passed);
            Assert.Equal(ScenarioPhase.Cleanup, result.Phase);
            var writer = new StringWriter();
            ScenarioReporter.Write([result], writer);
            Assert.StartsWith("FAIL ", writer.ToString());
            Assert.Equal(before, Directory.GetDirectories(Path.GetTempPath(), "karu-scenario-case-*").Order());
        }
        finally
        {
            Environment.SetEnvironmentVariable("SCENARIO_PROBE_FAIL_DISPOSE", null);
            try { suite.Dispose(); }
            finally { Environment.SetEnvironmentVariable("SCENARIO_PROBE_FAIL_DISPOSE", flag); }
        }
    }

    [Fact]
    public void A_wrong_status_is_reported_at_its_value_line_instead_of_the_case_header()
    {
        using var fixture = StepFixture.Create(StepFixture.ProductGiven,
            "- { command: PublishProduct, on: TV, as: { role: Manager } }", "\n      forbidden: true\n      Product:\n        - sku: TV\n          status: Draft");
        using var suite = StepFixture.Prepare(fixture);
        var expected = (Karu.Model.Scenarios.ScenarioMap)((Karu.Model.Scenarios.ScenarioList)suite.Cases[0].Expect["Product"]!).Items[0];
        var result = Assert.Single(ScenarioRunner.Run(suite));
        Assert.Equal(expected["status"]!.Source.Line, Assert.Single(result.Mismatches).Location.Line);
    }

    [Fact]
    public void Setup_and_cleanup_failures_never_report_PASS_and_control_characters_cannot_create_extra_result_lines()
    {
        var location = new ScenarioLocation("case.scenarios.yaml", 4, 1);
        var writer = new StringWriter();
        ScenarioReporter.Write([new("Name\nPASS spoof", location, false, ScenarioPhase.Cleanup, ScenarioOutcome.Success, [],
            [new(location, "released resources", "cleanup failed")])], writer);
        Assert.Single(writer.ToString().Split('\n'), l => l.StartsWith("FAIL ", StringComparison.Ordinal));
        Assert.DoesNotContain("\nPASS ", writer.ToString());
        using var fixture = StepFixture.Create("Brand: [{ name: Duplicate }, { name: Duplicate }]",
            "- { create: { entity: Brand, set: { name: Later } }, as: { role: Manager } }", "{ Brand: [] }");
        using var suite = StepFixture.Prepare(fixture);
        var result = Assert.Single(ScenarioRunner.Run(suite));
        Assert.False(result.Passed);
        Assert.Equal(ScenarioPhase.Setup, result.Phase);
    }
}
