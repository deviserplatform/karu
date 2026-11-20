using System.Text.Json;
using Karu.Extensions.Sdk;
using Karu.Scenarios;

namespace Karu.Cli.Tests;

[Collection(CliCollection.Name)]
public class ScenarioExpectationTests
{
    [Theory]
    [InlineData("{ forbidden: true, Product: [{ sku: TV, status: Active, price: '100.0', brand: B }, { sku: TV }] }", true)]
    [InlineData("{ forbidden: true, Product: [{ status: Active }] }", false)]
    [InlineData("{ forbidden: true, Product: [{ sku: Missing }] }", false)]
    [InlineData("{ forbidden: true, Product: [] }", true)]
    [InlineData("{ forbidden: true, Product: [{ sku: TV, warrantyMonths: '12' }] }", false)]
    public void Partial_rows_are_typed_live_exact_one_matches_with_independent_duplicates_and_vacuous_empty_lists(string expect, bool passed)
    {
        using var fixture = StepFixture.Create(StepFixture.ProductGiven.Replace("Brand: [{ name: B }]", "Brand: [{ name: B }, { name: Extra }]")
            .Replace("Product: [{", "Product: [{ sku: OTHER, name: Other, brand: B, category: C, price: '20.00', warrantyMonths: 0, status: Active }, {"),
            "- { command: PublishProduct, on: TV, as: { role: Manager } }", expect);
        using var suite = StepFixture.Prepare(fixture);
        var result = Assert.Single(ScenarioRunner.Run(suite));
        Assert.Equal(passed, result.Passed);
        if (!passed) Assert.Contains(result.Mismatches, m => m.Expected.Contains("exactly one live", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("Bern", true)]
    [InlineData("Zurich", false)]
    public void Nested_parts_and_children_stay_under_their_owner(string city, bool passed)
    {
        using var fixture = StepFixture.Create("""
            Customers.Customer:
              - { number: C1, name: Ada, email: ada@example.test, billing: { line1: One, city: Bern, postalCode: '3000', country: CH }, addresses: [{ label: Home, address: { line1: One, city: Bern, postalCode: '3000', country: CH } }] }
              - { number: C2, name: Bea, email: bea@example.test, billing: { line1: Two, city: Zurich, postalCode: '8000', country: CH }, addresses: [{ label: Home, address: { line1: Two, city: Zurich, postalCode: '8000', country: CH } }] }
            """, "- { create: { entity: Product, set: {} }, as: { role: Finance } }",
            "{ forbidden: true, Customers.Customer: [{ number: C1, billing: { city: Bern }, addresses: [{ label: Home, address: { city: " + city + " } }] }] }");
        using var suite = StepFixture.Prepare(fixture);
        Assert.Equal(passed, Assert.Single(ScenarioRunner.Run(suite)).Passed);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Soft_deleted_rows_never_match_and_an_empty_list_does_not_assert_absence(bool empty)
    {
        using var fixture = StepFixture.Create("Brand: [{ name: Gone }]", "- { delete: Gone, entity: Brand, as: { user: admin.dev } }",
            empty ? "{ Brand: [] }" : "{ Brand: [{ name: Gone }] }");
        using var suite = StepFixture.Prepare(fixture);
        Assert.Equal(empty, Assert.Single(ScenarioRunner.Run(suite)).Passed);
    }

    [Fact]
    public void Non_stored_calculations_run_only_when_requested_and_after_stored_identity_filtering()
    {
        foreach (var calculated in new[] { false, true })
        {
            using var fixture = StepFixture.Create(StepFixture.ProductGiven.Replace("'100.00'", "'1500.00'")
                .Replace("Product: [{", "Product: [{ sku: OTHER, name: Other, brand: B, category: C, price: '20.00', warrantyMonths: 0, status: Active }, {"),
                "- { command: PublishProduct, on: TV, as: { role: Manager } }",
                calculated ? "{ forbidden: true, Product: [{ premium: true, sku: TV }] }" : "{ forbidden: true, Product: [{ sku: TV }] }");
            var app = Path.Combine(fixture.Root, "features/catalogue/catalogue.app.yaml");
            File.WriteAllText(app, File.ReadAllText(app).Replace(", stored: true", ""));
            Directory.Delete(Path.Combine(fixture.Root, "migrations"), true);
            var output = new StringWriter();
            Assert.True(Karu.Cli.Program.Run(["migrations", "add", fixture.Root, "calculated"], output, output) == 0, output.ToString());
            using var suite = StepFixture.Prepare(fixture);
            Counter? counter = null;
            using var context = suite.OpenCase(suite.Cases[0], inner => counter = new Counter(inner));
            new ScenarioSeeder(context).Seed("catalogue");
            Assert.Empty(new ScenarioExpectations(context).Check("catalogue"));
            Assert.Equal(calculated ? 1 : 0, counter!.Count);
        }
    }

    [Fact]
    public void Decimal_date_datetime_bool_null_and_yaml_12_strings_compare_logically()
    {
        using var fixture = new ScenarioFixture("context/clock");
        var app = Path.Combine(fixture.Root, "features/clock/clock.app.yaml");
        File.WriteAllText(app, File.ReadAllText(app).Replace("      createdAt:", "      amount: { type: decimal }\n      empty: { type: string }\n      flag: { type: bool }\n      day: { type: date }\n      text: { type: string }\n      createdAt:"));
        fixture.Write("features/clock/clock.scenarios.yaml", """
            scenarios:
              - name: Logical scalar values
                given: { Entry: [{ key: on, text: yes, empty: null, flag: true, amount: '1.20', day: '2026-01-01', createdAt: '2026-01-01T01:00:00+01:00' }] }
                when: { command: Touch, on: on, as: { role: Manager } }
                expect: { Entry: [{ key: on, text: yes, empty: null, flag: true, amount: '1.2', day: '2026-01-01', createdAt: '2026-01-01T00:00:00Z', updatedAt: '2026-01-01T00:00:00Z' }] }
            """);
        Directory.Delete(Path.Combine(fixture.Root, "migrations"), true);
        var output = new StringWriter();
        Assert.True(Karu.Cli.Program.Run(["migrations", "add", fixture.Root, "scalars"], output, output) == 0, output.ToString());
        using var suite = StepFixture.Prepare(fixture);
        Assert.True(Assert.Single(ScenarioRunner.Run(suite)).Passed);
    }

    [Fact]
    public void Stored_computed_fixture_values_are_observed_without_recalculation()
    {
        using var fixture = StepFixture.Create(StepFixture.ProductGiven.Replace("'100.00'", "'1500.00'").Replace("status: Active", "status: Active, premium: false"),
            "- { command: PublishProduct, on: TV, as: { role: Manager } }", "{ forbidden: true, Product: [{ sku: TV, premium: false }] }");
        using var suite = StepFixture.Prepare(fixture);
        Counter? counter = null;
        using var context = suite.OpenCase(suite.Cases[0], inner => counter = new Counter(inner));
        new ScenarioSeeder(context).Seed("catalogue");
        Assert.Empty(new ScenarioExpectations(context).Check("catalogue"));
        Assert.Equal(0, counter!.Count);
    }

    sealed class Counter(IExtensionInvoker inner) : IExtensionInvoker
    {
        public int Count { get; private set; }
        public Task<InvocationResult> InvokeAsync(string contract, JsonElement input, CancellationToken ct = default)
        { Count++; return inner.InvokeAsync(contract, input, ct); }
    }
}
