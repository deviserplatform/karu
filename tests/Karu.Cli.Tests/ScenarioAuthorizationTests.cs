using Karu.Scenarios;

namespace Karu.Cli.Tests;

[Collection(CliCollection.Name)]
public class ScenarioAuthorizationTests
{
    [Fact]
    public void Seeder_privilege_does_not_authorize_crud_or_custom_actions()
    {
        using var fixture = StepFixture.Create(StepFixture.ProductGiven, """
            - { create: { entity: Product, set: {} }, as: { role: Finance } }
            - { update: TV, entity: Product, set: { name: Changed }, as: { role: Finance } }
            - { delete: TV, entity: Product, as: { role: Manager } }
            - { command: RepriceProduct, on: TV, as: { role: Finance } }
            - { command: PublishProduct, on: TV, as: { role: Manager } }
            """);
        using var suite = StepFixture.Prepare(fixture);
        using var context = StepFixture.Open(suite);
        var actions = new ScenarioSteps(context);
        foreach (var step in context.Scenario.Steps) Assert.Equal(ScenarioOutcome.Forbidden, actions.Execute("catalogue", step).Outcome);
        Assert.Equal("Television", Assert.Single(StepFixture.Rows(context, "Catalogue.Product"))["name"]);
    }

    [Fact]
    public void Row_filter_hidden_records_remain_failures_after_platform_selector_resolution()
    {
        using var fixture = StepFixture.Create(StepFixture.ProductGiven.Replace("status: Active", "status: Draft"),
            "- { update: TV, entity: Product, set: { name: Changed }, as: { role: Warehouse } }");
        // Give Warehouse update so this specifically exercises its Draft-hiding filter, after access succeeds.
        var app = Path.Combine(fixture.Root, "features/catalogue/catalogue.app.yaml");
        File.WriteAllText(app, File.ReadAllText(app).Replace("update: [Manager]", "update: [Manager, Warehouse]"));
        using var suite = StepFixture.Prepare(fixture);
        using var context = StepFixture.Open(suite);
        var result = new ScenarioSteps(context).Execute("catalogue", context.Scenario.Steps[0]);
        Assert.Equal(ScenarioOutcome.UnexpectedFailure, result.Outcome);
        Assert.Contains("hidden", result.Problem!.Actual);
        Assert.Equal("Television", Assert.Single(StepFixture.Rows(context, "Catalogue.Product"))["name"]);
    }

    [Fact]
    public void System_commands_are_denied_even_in_a_model_without_ordinary_roles()
    {
        using var fixture = StepFixture.Create(StepFixture.ProductGiven,
            "- { command: PublishProduct, on: TV, as: { role: Manager } }");
        using var suite = StepFixture.Prepare(fixture);
        using var context = StepFixture.Open(suite);
        var caller = context.CallerFor(context.Scenario.Steps[0].Identity);
        // No-role metamodels still use the very same external-user Access boundary.
        var noRoles = suite.Model with { Roles = [] };
        Assert.False(noRoles.AccessChecks);
        Assert.False(Karu.Metamodel.Access.Allows(noRoles, suite.Model.FindCommand("catalogue", "PublishProduct")!, caller));
        Assert.Equal(ScenarioOutcome.Forbidden, new ScenarioSteps(context).Execute("catalogue", context.Scenario.Steps[0]).Outcome);
    }
}
