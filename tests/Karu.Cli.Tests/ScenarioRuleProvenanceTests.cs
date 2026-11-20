using System.Text.Json;
using Karu.Data.Records;
using Karu.Extensions.Sdk;
using Karu.Scenarios;

namespace Karu.Cli.Tests;

public sealed class ScenarioRuleProbeBuild : IDisposable
{
    internal ScenarioFixture Built { get; } = new();
    public ScenarioRuleProbeBuild()
    {
        try
        {
            Configure(Built);
            Built.Write("extensions/Catalogue.Extensions/ScenarioRules.cs", File.ReadAllText(Path.Combine(ScenarioFixture.Repository(), "tests/Karu.Cli.Tests/fixtures/scenarios/steps/Rules.cs.txt")));
            Built.BuildExtension("Catalogue.Extensions");
            var adapter = Path.Combine(Built.Root, "extensions/Customers.Extensions/FakeTaxRegistry.cs");
            File.WriteAllText(adapter, File.ReadAllText(adapter).Replace("        var number =", "        if (input.TaxNumber == \"throw\") throw new InvalidOperationException(\"secret-storage-connection-SQL\");\n        var number ="));
            Built.BuildExtension("Customers.Extensions");
        }
        catch { Built.Dispose(); throw; }
    }
    internal static void Configure(ScenarioFixture fixture)
    {
        var app = Path.Combine(fixture.Root, "features/catalogue/catalogue.app.yaml");
        File.WriteAllText(app, File.ReadAllText(app).Replace("contracts:\n", "contracts:\n" +
            "  TwinWarranty: { kind: rule, input: Product }\n  PassingWarranty: { kind: rule, input: Product }\n  ExplodingWarranty: { kind: rule, input: Product }\n  PriceChangeRule: { kind: rule, input: PriceChange }\n")
            .Replace("rules: [PremiumNeedsWarranty]", "rules: [PremiumNeedsWarranty, TwinWarranty, PassingWarranty, ExplodingWarranty]")
            .Replace("      percent: { type: decimal, required: true, min: -50, max: 100, precision: 5, scale: 2 }", "      percent: { type: decimal, required: true, min: -50, max: 100, precision: 5, scale: 2 }\n    rules: [PriceChangeRule]"));
        var customers = Path.Combine(fixture.Root, "features/customers/customers.app.yaml");
        File.WriteAllText(customers, File.ReadAllText(customers)
            .Replace("contracts:\n", "contracts:\n  AddressAllowed: { kind: rule, input: CustomerAddress }\n")
            .Replace("  CustomerAddress:\n", "  CustomerAddress:\n    rules: [AddressAllowed]\n"));
    }
    public void Dispose() => Built.Dispose();
}

[Collection(CliCollection.Name)]
public class ScenarioRuleProvenanceTests(ScenarioRuleProbeBuild built) : IClassFixture<ScenarioRuleProbeBuild>
{
    [Fact]
    public void Two_identical_message_rules_keep_distinct_names_passing_rules_do_not_and_next_step_resets()
    {
        using var fixture = StepFixture.Create(StepFixture.ProductGiven.Replace("'100.00'", "'1500.00'").Replace("warrantyMonths: 12", "warrantyMonths: 0"), """
            - { command: RepriceProduct, on: TV, input: { percent: '0.00' }, as: { role: Manager } }
            - { create: { entity: Product, set: {} }, as: { role: Manager } }
            """);
        Configure(fixture);
        using var suite = StepFixture.Prepare(fixture);
        using var context = StepFixture.Open(suite);
        var actions = new ScenarioSteps(context);
        var failed = actions.Execute("catalogue", context.Scenario.Steps[0]);
        Assert.Equal(ScenarioOutcome.Rejected, failed.Outcome);
        Assert.Equal(new[] { "Catalogue.PremiumNeedsWarranty", "Catalogue.TwinWarranty" }, failed.FailedRules);
        Assert.Equal(2, failed.Errors.Count(e => e.Code == "rule"));
        Assert.Single(failed.Errors.Select(e => e.Message).Distinct());
        var later = actions.Execute("catalogue", context.Scenario.Steps[1]);
        Assert.Equal(ScenarioOutcome.Rejected, later.Outcome);
        Assert.Empty(later.FailedRules);
    }

    [Fact]
    public void An_extension_failure_after_failed_rules_never_satisfies_a_rule_refusal_or_leaks_details()
    {
        using var fixture = StepFixture.Create(StepFixture.ProductGiven.Replace("sku: TV", "sku: THROW").Replace("'100.00'", "'1500.00'").Replace("warrantyMonths: 12", "warrantyMonths: 0"),
            "- { command: RepriceProduct, on: THROW, input: { percent: '0.00' }, as: { role: Manager } }");
        Configure(fixture);
        using var suite = StepFixture.Prepare(fixture);
        using var context = StepFixture.Open(suite);
        var failed = new ScenarioSteps(context).Execute("catalogue", context.Scenario.Steps[0]);
        Assert.Equal(ScenarioOutcome.UnexpectedFailure, failed.Outcome);
        Assert.Empty(failed.FailedRules);
        Assert.DoesNotContain("secret-storage", failed.Problem!.Actual);
        Assert.DoesNotContain("SQL", failed.Problem.Actual);
        Assert.Equal(1500d, Assert.Single(StepFixture.Rows(context, "Catalogue.Product"))["price"]);
    }

    [Fact]
    public void Nested_subscriber_refusal_is_observed_once_but_its_wrapped_error_does_not_claim_rule_provenance()
    {
        using var fixture = StepFixture.Create(StepFixture.ProductGiven,
            "- { command: RepriceProduct, on: TV, input: { percent: '99.00' }, as: { role: Manager } }");
        Configure(fixture);
        using var suite = StepFixture.Prepare(fixture);
        Recorder? recorder = null;
        using var context = suite.OpenCase(suite.Cases[0], inner => new ScenarioRuleObserver(recorder = new Recorder(inner), suite.Model));
        new ScenarioSeeder(context).Seed("catalogue");
        var failed = new ScenarioSteps(context).Execute("catalogue", context.Scenario.Steps[0]);
        Assert.Equal(ScenarioOutcome.Rejected, failed.Outcome);
        Assert.Empty(failed.FailedRules);
        Assert.Equal(1, recorder!.Calls.Count(c => c == "Catalogue.PriceChangeRule"));
        Assert.Equal(100d, Assert.Single(StepFixture.Rows(context, "Catalogue.Product"))["price"]);
        Assert.Empty(StepFixture.Rows(context, "Catalogue.PriceChange"));
    }

    [Fact]
    public void Child_rule_without_a_field_correlates_to_its_owned_collection_index()
    {
        using var fixture = StepFixture.Create("{}", """
            - create:
                entity: Customers.Customer
                set:
                  number: C1
                  name: Ada
                  email: ada@example.test
                  billing: { line1: One, city: Bern, postalCode: '3000', country: CH }
                  addresses:
                    - { label: Forbidden, address: { line1: Two, city: Bern, postalCode: '3000', country: CH } }
              as: { role: Manager }
            """);
        Configure(fixture);
        using var suite = StepFixture.Prepare(fixture);
        using var context = StepFixture.Open(suite);
        var result = new ScenarioSteps(context).Execute("catalogue", context.Scenario.Steps[0]);
        Assert.Equal(ScenarioOutcome.Rejected, result.Outcome);
        Assert.Contains(result.Errors, e => e.Code == "rule" && e.Field == "addresses[0]");
        Assert.Equal(new[] { "Customers.AddressAllowed" }, result.FailedRules);
        Assert.Empty(StepFixture.Rows(context, "Customers.Customer"));
        Assert.Empty(StepFixture.Rows(context, "Customers.CustomerAddress"));
    }

    [Fact]
    public void Connector_failure_is_unexpected_and_never_exposes_adapter_exception_details()
    {
        using var fixture = StepFixture.Create("""
            Customers.Customer:
              - { number: C1, name: Ada, email: ada@example.test, segment: Business, taxNumber: throw, billing: { line1: One, city: Bern, postalCode: '3000', country: CH } }
            """, "- { command: Customers.VerifyTaxNumber, on: C1, as: { role: Manager } }\n- { create: { entity: Brand, set: { name: AfterFailure } }, as: { role: Manager } }");
        Configure(fixture);
        using var suite = StepFixture.Prepare(fixture);
        using var context = StepFixture.Open(suite);
        var result = new ScenarioSteps(context).Execute("catalogue", context.Scenario.Steps[0]);
        Assert.Equal(ScenarioOutcome.UnexpectedFailure, result.Outcome);
        Assert.DoesNotContain("secret-storage", result.Problem!.Actual);
        Assert.DoesNotContain("SQL", result.Problem.Actual);
        Assert.Empty(result.FailedRules);
        Assert.Equal("throw", Assert.Single(StepFixture.Rows(context, "Customers.Customer"))["taxNumber"]);
        Assert.Contains(context.PortCalls, call => call.Outcome == Karu.Extensions.PortCallOutcome.AdapterFailed);
        Assert.Equal(ScenarioOutcome.Success, new ScenarioSteps(context).Execute("catalogue", context.Scenario.Steps[1]).Outcome);
        Assert.Empty(context.PortCalls);
    }

    [Fact]
    public async Task Observer_forwards_exactly_once_and_requires_actual_rule_errors_before_attributing_a_name()
    {
        var invoker = new Recorder();
        using var observer = new ScenarioRuleObserver(invoker);
        var input = JsonSerializer.SerializeToElement(new { });
        await observer.InvokeAsync("Catalogue.One", input);
        await observer.InvokeAsync("Catalogue.Two", input);
        await observer.InvokeAsync("Catalogue.Pass", input);
        Assert.Equal(new[] { "Catalogue.One", "Catalogue.Two", "Catalogue.Pass" }, invoker.Calls);
        Assert.Empty(observer.Correlate([new("price", "handler", "Same")]));
        Assert.Equal(new[] { "Catalogue.One", "Catalogue.Two" }, observer.Correlate([new("price", "rule", "Same"), new("price", "rule", "Same")]));
        observer.Reset();
        Assert.Empty(observer.Correlate([new("price", "rule", "Same")]));
    }

    void Configure(ScenarioFixture fixture)
    {
        ScenarioRuleProbeBuild.Configure(fixture);
        fixture.ImportBuild(built.Built, "Catalogue.Extensions");
        fixture.ImportBuild(built.Built, "Customers.Extensions");
    }

    sealed class Recorder(IExtensionInvoker? inner = null) : IExtensionInvoker
    {
        public List<string> Calls { get; } = [];
        public Task<InvocationResult> InvokeAsync(string contract, JsonElement input, CancellationToken ct = default)
        {
            Calls.Add(contract);
            return inner?.InvokeAsync(contract, input, ct) ?? Task.FromResult(InvocationResult.ForOutcome(contract,
                contract.EndsWith("Pass", StringComparison.Ordinal) ? [] : [new RuleError("price", "Same")]));
        }
    }
}
