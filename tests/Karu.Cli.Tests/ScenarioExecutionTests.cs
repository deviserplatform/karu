using Karu.Scenarios;

namespace Karu.Cli.Tests;

[Collection(CliCollection.Name)]
public class ScenarioExecutionTests
{
    [Theory]
    [InlineData("- { create: { entity: Brand, set: {} }, as: { role: Manager } }", "{ rejected: true, errors: [{ field: name }] }", true)]
    [InlineData("- { create: { entity: Brand, set: {} }, as: { role: Manager } }\n- { create: { entity: Brand, set: {} }, as: { role: Manager } }", "{ rejected: true, errors: [{ field: name }] }", false)]
    [InlineData("- { create: { entity: Brand, set: { name: Fine } }, as: { role: Manager } }", "{ rejected: true, errors: [{ field: name }] }", false)]
    [InlineData("- { create: { entity: Brand, set: {} }, as: { role: Finance } }", "{ forbidden: true }", true)]
    public void Only_an_actual_final_refusal_can_satisfy_the_expected_outcome(string steps, string expect, bool passed)
    {
        using var fixture = StepFixture.Create("{}", steps, expect);
        using var suite = StepFixture.Prepare(fixture);
        Assert.Equal(passed, Assert.Single(ScenarioRunner.Run(suite)).Passed);
    }

    [Theory]
    [InlineData("- { create: { entity: Product, set: { sku: NEW, name: New, brand: B, category: C, price: '1500.00', warrantyMonths: 0 } }, as: { role: Manager } }", "PremiumNeedsWarranty", true)]
    [InlineData("- { create: { entity: Product, set: {} }, as: { role: Manager } }", "PremiumNeedsWarranty", false)]
    [InlineData("- { command: DiscontinueProduct, on: TV, as: { role: Manager } }\n- { command: RepriceProduct, on: TV, input: { percent: '0.00' }, as: { role: Manager } }", "notAvailable", true)]
    [InlineData("- { delete: B, entity: Brand, as: { user: admin.dev } }", "referenced", true)]
    public void Named_and_reserved_rule_selectors_require_the_actual_attributed_refusal(string steps, string rule, bool passed)
    {
        using var fixture = StepFixture.Create(StepFixture.ProductGiven, steps, "{ rejected: true, errors: [{ rule: " + rule + " }] }");
        using var suite = StepFixture.Prepare(fixture);
        Assert.Equal(passed, Assert.Single(ScenarioRunner.Run(suite)).Passed);
    }

    [Fact]
    public void Refusal_error_selectors_are_partial_and_rows_are_still_checked_after_the_refusal()
    {
        using var fixture = StepFixture.Create(StepFixture.ProductGiven,
            "- { create: { entity: Product, set: {} }, as: { role: Manager } }",
            "{ rejected: true, errors: [{ field: sku }], Product: [{ sku: TV, status: Draft }], Brand: [{ name: Missing }] }");
        using var suite = StepFixture.Prepare(fixture);
        var result = Assert.Single(ScenarioRunner.Run(suite));
        Assert.False(result.Passed);
        Assert.Equal(2, result.Mismatches.Count);
        Assert.Equal(ScenarioOutcome.Rejected, result.Outcome);
    }

    [Fact]
    public void Independent_cases_continue_and_repeated_cases_use_fresh_data_users_time_and_directories()
    {
        using var fixture = new ScenarioFixture("context/clock");
        fixture.Write("features/clock/clock.scenarios.yaml", """
            scenarios:
              - name: First
                given: { Entry: [{ key: K }] }
                when: { command: Touch, on: K, as: { role: Manager } }
                expect: { Entry: [{ key: K, updatedAt: '2026-01-01T00:00:00Z' }] }
              - name: Broken
                given: { Entry: [{ key: K }] }
                when: { command: Touch, on: K, as: { role: Manager } }
                expect: { Entry: [{ key: Missing }] }
              - name: Last
                given: { Entry: [{ key: K }] }
                when: { command: Touch, on: K, as: { role: Manager } }
                expect: { Entry: [{ key: K, updatedAt: '2026-01-01T00:00:00Z' }] }
            """);
        var before = Directory.GetDirectories(Path.GetTempPath(), "karu-scenario-case-*").Order().ToArray();
        using var suite = StepFixture.Prepare(fixture);
        for (var i = 0; i < 2; i++)
        {
            var results = ScenarioRunner.Run(suite);
            Assert.Equal(new[] { "First", "Broken", "Last" }, results.Select(r => r.Name));
            Assert.Equal(new[] { true, false, true }, results.Select(r => r.Passed));
            Assert.Equal(before, Directory.GetDirectories(Path.GetTempPath(), "karu-scenario-case-*").Order());
        }
    }
}
