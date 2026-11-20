using Dapper;
using Karu.Data.Audit;
using Karu.Scenarios;

namespace Karu.Cli.Tests;

internal static class StepFixture
{
    internal const string ProductGiven = """
        Product: [{ sku: TV, name: Television, brand: B, category: C, price: '100.00', warrantyMonths: 12, status: Active }]
        Brand: [{ name: B }]
        Category: [{ name: C }]
        """;
    public static ScenarioFixture Create(string given, string steps, string expect = "{ Product: [{ sku: TV }] }")
    {
        var fixture = new ScenarioFixture();
        fixture.Write("features/catalogue/catalogue.scenarios.yaml", "scenarios:\n  - name: Engine actions\n    given: " + (given == "{}" ? "{}\n" : "\n" + Indent(given, 6) + "\n") +
            "    when:\n" + Indent(steps, 6) + "\n    expect: " + expect + "\n");
        return fixture;
    }
    static string Indent(string text, int count) => string.Join('\n', text.Split('\n').Select(l => new string(' ', count) + l));
    public static ScenarioPreparedSuite Prepare(ScenarioFixture fixture) => ScenarioSeedTests.Prepare(fixture);
    public static ScenarioContext Open(ScenarioPreparedSuite suite)
    {
        var context = suite.OpenCase(suite.Cases[0], inner => new ScenarioRuleObserver(inner, suite.Model));
        new ScenarioSeeder(context).Seed("catalogue");
        return context;
    }
    public static IReadOnlyList<Dictionary<string, object?>> Rows(ScenarioContext context, string name)
    {
        using var connection = context.Provider.Connections.Open();
        return new ScenarioRecordResolver(context.Provider, context.Model).Rows(context.Model.FindEntity(name)!, connection);
    }
}

[Collection(CliCollection.Name)]
public class ScenarioStepTests
{
    [Fact]
    public void A_real_command_runs_handler_calculation_rules_event_subscriber_and_audit()
    {
        using var fixture = StepFixture.Create(StepFixture.ProductGiven,
            "- { command: RepriceProduct, on: TV, input: { percent: '10.00' }, as: { role: Manager } }");
        using var suite = StepFixture.Prepare(fixture);
        using var context = StepFixture.Open(suite);
        var result = new ScenarioSteps(context).Execute("catalogue", context.Scenario.Steps[0]);
        Assert.Equal(ScenarioOutcome.Success, result.Outcome);
        Assert.Empty(result.FailedRules);
        var product = Assert.Single(StepFixture.Rows(context, "Catalogue.Product"));
        Assert.Equal(110d, product["price"]);
        Assert.Equal(0L, product["premium"]);
        var change = Assert.Single(StepFixture.Rows(context, "Catalogue.PriceChange"));
        Assert.Equal(product["id"], change["product"]);
        Assert.Equal(110d, change["price"]);
        Assert.Equal(10d, change["percent"]);
        using var connection = context.Provider.Connections.Open();
        var audits = new AuditTrailWriter(context.Provider).ReadForRecord(connection, null, "Catalogue.Product", (long)product["id"]!);
        Assert.NotEmpty(audits);
        Assert.All(audits, a => Assert.Equal(context.Clock.GetUtcNow().UtcDateTime, a.Entry.OccurredAt));
        Assert.NotEmpty(new AuditTrailWriter(context.Provider).ReadForRecord(connection, null, "Catalogue.PriceChange", (long)change["id"]!));
    }

    [Fact]
    public void Crud_uses_committed_transactions_and_live_unique_selectors_from_earlier_steps()
    {
        using var fixture = StepFixture.Create("{}", """
            - { create: { entity: Brand, set: { name: First } }, as: { role: Manager } }
            - { update: First, entity: Brand, set: { name: Second } , as: { role: Manager } }
            - { delete: Second, entity: Brand, as: { user: owner.dev } }
            """, "{ Brand: [] }");
        using var suite = StepFixture.Prepare(fixture);
        using var context = StepFixture.Open(suite);
        var actions = new ScenarioSteps(context);
        foreach (var step in context.Scenario.Steps) Assert.Equal(ScenarioOutcome.Success, actions.Execute("catalogue", step).Outcome);
        Assert.Empty(StepFixture.Rows(context, "Catalogue.Brand"));
        using var connection = context.Provider.Connections.Open();
        Assert.Equal(3, new AuditTrailWriter(context.Provider).ReadForRecord(connection, null, "Catalogue.Brand", 1).Count);
    }

    [Fact]
    public void Failed_later_action_preserves_earlier_commit_and_missing_selector_is_never_a_refusal()
    {
        using var fixture = StepFixture.Create("{}", """
            - { create: { entity: Brand, set: { name: Saved } }, as: { role: Manager } }
            - { create: { entity: Brand, set: {} }, as: { role: Manager } }
            - { delete: Missing, entity: Brand, as: { user: owner.dev } }
            """, "{ Brand: [{ name: Saved }] }");
        using var suite = StepFixture.Prepare(fixture);
        using var context = StepFixture.Open(suite);
        var actions = new ScenarioSteps(context);
        Assert.Equal(ScenarioOutcome.Success, actions.Execute("catalogue", context.Scenario.Steps[0]).Outcome);
        var refusal = actions.Execute("catalogue", context.Scenario.Steps[1]);
        Assert.Equal(ScenarioOutcome.Rejected, refusal.Outcome);
        Assert.Contains(refusal.Errors, e => e.Field == "name" && e.Code == "required");
        var missing = actions.Execute("catalogue", context.Scenario.Steps[2]);
        Assert.Equal(ScenarioOutcome.UnexpectedFailure, missing.Outcome);
        Assert.Equal(context.Scenario.Steps[2].Selector!.Source.Line, missing.Problem!.Location.Line);
        Assert.Equal("Saved", Assert.Single(StepFixture.Rows(context, "Catalogue.Brand"))["name"]);
    }

    [Fact]
    public void Crud_dispatch_uses_an_explicit_kind_command_automatically()
    {
        using var fixture = new ScenarioFixture("context/clock");
        var app = Path.Combine(fixture.Root, "features/clock/clock.app.yaml");
        File.WriteAllText(app, File.ReadAllText(app).Replace("commands:\n", "commands:\n  RemoveEntry: { kind: delete, on: Entry, availableWhen: { key: Allowed } }\n"));
        fixture.Write("features/clock/clock.scenarios.yaml", """
            scenarios:
              - name: Explicit kind
                given: { Entry: [{ key: Blocked }, { key: Allowed }] }
                when:
                  - { delete: Blocked, entity: Entry, as: { role: Manager } }
                  - { delete: Allowed, entity: Entry, as: { role: Manager } }
                expect: { Entry: [{ key: Blocked }] }
            """);
        using var suite = StepFixture.Prepare(fixture);
        using var context = suite.OpenCase(suite.Cases[0]);
        new ScenarioSeeder(context).Seed("clock");
        var actions = new ScenarioSteps(context);
        var refused = actions.Execute("clock", context.Scenario.Steps[0]);
        Assert.Equal(ScenarioOutcome.Rejected, refused.Outcome);
        Assert.Contains(refused.Errors, e => e.Code == "notAvailable");
        Assert.Equal(ScenarioOutcome.Success, actions.Execute("clock", context.Scenario.Steps[1]).Outcome);
        Assert.Equal("Blocked", Assert.Single(StepFixture.Rows(context, "Clock.Entry"))["key"]);
    }

    [Theory]
    [InlineData(".5", "0002")]
    [InlineData("1.", "+02")]
    [InlineData("+0001.20e+2", "2")]
    public void Yaml_numbers_reach_normal_engine_validation_without_Json_spelling_failures(string amount, string count)
    {
        using var fixture = new ScenarioFixture("context/clock");
        var app = Path.Combine(fixture.Root, "features/clock/clock.app.yaml");
        File.WriteAllText(app, File.ReadAllText(app).Replace("    on: Entry", "    on: Entry\n    input: { amount: { type: decimal }, count: { type: int } }"));
        fixture.Write("features/clock/clock.scenarios.yaml", "scenarios:\n  - name: Numeric spelling\n    given: { Entry: [{ key: K }] }\n" +
            "    when: { command: Touch, on: K, input: { amount: " + amount + ", count: " + count + " }, as: { role: Manager } }\n    expect: { Entry: [{ key: K }] }\n");
        using var suite = StepFixture.Prepare(fixture);
        using var context = suite.OpenCase(suite.Cases[0]);
        new ScenarioSeeder(context).Seed("clock");
        var result = new ScenarioSteps(context).Execute("clock", context.Scenario.Steps[0]);
        Assert.Equal(ScenarioOutcome.Success, result.Outcome);
    }

    [Fact]
    public void Built_in_business_conflicts_retain_exact_error_codes()
    {
        using var fixture = StepFixture.Create(StepFixture.ProductGiven, """
            - { command: DiscontinueProduct, on: TV, as: { role: Manager } }
            - { command: RepriceProduct, on: TV, input: { percent: '10.00' }, as: { role: Manager } }
            - { delete: B, entity: Brand, as: { user: owner.dev } }
            """);
        using var suite = StepFixture.Prepare(fixture);
        using var context = StepFixture.Open(suite);
        var actions = new ScenarioSteps(context);
        Assert.Equal(ScenarioOutcome.Success, actions.Execute("catalogue", context.Scenario.Steps[0]).Outcome);
        var unavailable = actions.Execute("catalogue", context.Scenario.Steps[1]);
        Assert.Equal(ScenarioOutcome.Rejected, unavailable.Outcome);
        Assert.Contains(unavailable.Errors, e => e.Code == "notAvailable");
        var referenced = actions.Execute("catalogue", context.Scenario.Steps[2]);
        Assert.Equal(ScenarioOutcome.Rejected, referenced.Outcome);
        Assert.Contains(referenced.Errors, e => e.Code == "referenced");
        Assert.Equal("Discontinued", Assert.Single(StepFixture.Rows(context, "Catalogue.Product"))["status"]);
        Assert.Empty(StepFixture.Rows(context, "Catalogue.PriceChange"));
    }
}
