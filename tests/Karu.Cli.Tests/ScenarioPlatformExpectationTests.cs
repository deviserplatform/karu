using Karu.Scenarios;

namespace Karu.Cli.Tests;

[Collection(CliCollection.Name)]
public class ScenarioPlatformExpectationTests
{
    const string Given = "Brand: [{ name: B }]\nCategory: [{ name: C }]";
    const string Create = "- { create: { entity: Product, set: { sku: TV, name: Television, brand: B, category: C, price: '100.00', warrantyMonths: 12 } }, as: { role: Manager } }";
    const string Manager = "- { approve: { record: TV, step: ManagerReview }, as: { user: manager.dev } }";

    [Theory]
    [InlineData("", "Requested", "Waiting", "Draft")]
    [InlineData(Manager, "Approved", "Requested", "Draft")]
    [InlineData(Manager + "\n- { approve: { record: TV, step: FinanceReview }, as: { user: finance.dev } }", "Approved", "Approved", "Active")]
    [InlineData(Manager + "\n- { reject: { record: TV, step: FinanceReview, comment: Declined }, as: { user: finance.dev } }", "Approved", "Rejected", "Draft")]
    [InlineData("- { reject: { record: TV, step: ManagerReview }, as: { user: manager.dev } }", "Rejected", "Cancelled", "Draft")]
    public void Business_step_states_project_one_step_not_its_several_any_assignments(string decisions, string manager, string finance, string status)
    {
        using var fixture = StepFixture.Create(Given, Create + (decisions.Length == 0 ? "" : "\n" + decisions),
            "{ Product: [{ sku: TV, status: " + status + " }], Approval: [{ record: TV, step: ManagerReview, state: " + manager + " }, { record: TV, step: FinanceReview, state: " + finance + " }] }");
        ScenarioApprovalStepTests.TwoSteps(fixture);
        using var suite = StepFixture.Prepare(fixture);
        var result = Assert.Single(ScenarioRunner.Run(suite));
        Assert.True(result.Passed, string.Join('\n', result.Mismatches));
    }

    [Fact]
    public void Conditional_future_step_projects_Skipped()
    {
        using var fixture = StepFixture.Create(Given, Create + "\n" + Manager,
            "{ Approval: [{ record: TV, step: FinanceReview, state: Skipped }], Product: [{ sku: TV, status: Active }] }");
        ScenarioApprovalStepTests.TwoSteps(fixture);
        var app = Path.Combine(fixture.Root, "features/catalogue/catalogue.app.yaml");
        File.WriteAllText(app, File.ReadAllText(app).Replace("      - name: FinanceReview", "      - name: FinanceReview\n        when: { status: Active }"));
        using var suite = StepFixture.Prepare(fixture);
        var result = Assert.Single(ScenarioRunner.Run(suite));
        Assert.True(result.Passed, string.Join('\n', result.Mismatches));
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void Named_and_synthetic_recipients_match_exact_stored_messages_and_duplicates_fail(bool duplicate, bool passed)
    {
        var steps = Create + (duplicate ? "\n- { delete: TV, entity: Product, as: { user: admin.dev } }\n" + Create : "");
        using var fixture = StepFixture.Create(Given, steps,
            "{ Notification: [{ to: manager.dev, message: 'Product TV (Television) awaits your approval' }, { to: { role: Manager }, message: 'Product TV (Television) awaits your approval' }] }");
        using var suite = StepFixture.Prepare(fixture);
        var result = Assert.Single(ScenarioRunner.Run(suite));
        Assert.Equal(passed, result.Passed);
        if (duplicate) Assert.All(result.Mismatches, p => Assert.Contains("2 stored notifications", p.Actual));
    }
    [Fact]
    public void Out_of_band_exit_projects_Cancelled_and_settled_request_histories_remain_ambiguous()
    {
        foreach (var history in new[] { false, true })
        {
            var steps = Create + (history ? "\n" + Manager + "\n- { approve: { record: TV, step: FinanceReview }, as: { user: finance.dev } }\n- { command: Reopen, on: TV, as: { role: Manager } }"
                : "\n- { command: ExitDraft, on: TV, as: { role: Manager } }");
            using var fixture = StepFixture.Create(Given, steps, "{ Approval: [{ record: TV, step: ManagerReview, state: " + (history ? "Requested" : "Cancelled") + " }] }");
            ScenarioApprovalStepTests.TwoSteps(fixture);
            var app = Path.Combine(fixture.Root, "features/catalogue/catalogue.app.yaml");
            File.WriteAllText(app, File.ReadAllText(app)
                .Replace("commands:\n", "commands:\n  ExitDraft: { on: Product, transition: { from: Draft, to: Active } }\n  Reopen: { on: Product, transition: { from: Active, to: Draft } }\n")
                .Replace("permissions:\n", "permissions:\n  ExitDraft: [Manager]\n  Reopen: [Manager]\n")
                .Replace("    Active: [Discontinued]", "    Active: [Draft, Discontinued]"));
            using var suite = StepFixture.Prepare(fixture);
            var result = Assert.Single(ScenarioRunner.Run(suite));
            Assert.Equal(!history, result.Passed);
            if (history) Assert.Contains(result.Mismatches, m => m.Actual.Contains("2 approval requests", StringComparison.Ordinal));
        }
    }

    [Fact]
    public void Notification_matching_observes_pending_delivery_without_processing_or_waiting_for_it()
    {
        using var fixture = StepFixture.Create(Given, Create,
            "{ Notification: [{ to: manager.dev, message: 'Product TV (Television) awaits your approval' }] }");
        using var suite = StepFixture.Prepare(fixture);
        using var context = StepFixture.Open(suite);
        Assert.Equal(ScenarioOutcome.Success, new ScenarioSteps(context).Execute("catalogue", context.Scenario.Steps[0]).Outcome);
        using var connection = context.Provider.Connections.Open();
        var query = context.Provider.QueryCompiler.Compile(new Karu.Data.Platform.PlatformQuery(Karu.Data.Platform.PlatformTable.NotificationDelivery,
            [Karu.Data.Platform.PlatformColumn.Id], Conditions: [(Karu.Data.Platform.PlatformColumn.Status, "Pending")], Count: true));
        var before = Dapper.SqlMapper.ExecuteScalar<long>(connection, query.Sql, new Dapper.DynamicParameters(query.Parameters));
        Assert.True(before > 0);
        Assert.Empty(new ScenarioExpectations(context).Check("catalogue"));
        Assert.Equal(before, Dapper.SqlMapper.ExecuteScalar<long>(connection, query.Sql, new Dapper.DynamicParameters(query.Parameters)));
    }

}
