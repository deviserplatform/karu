using Dapper;
using Karu.Data.Approvals;
using Karu.Data.Audit;
using Karu.Data.Notifications;
using Karu.Scenarios;

namespace Karu.Cli.Tests;

[Collection(CliCollection.Name)]
public class ScenarioApprovalStepTests
{
    const string Create = "- { create: { entity: Product, set: { sku: TV, name: Television, brand: B, category: C, price: '100.00', warrantyMonths: 12 } }, as: { user: manager.dev } }";
    const string Given = "Brand: [{ name: B }]\nCategory: [{ name: C }]";
    internal static void TwoSteps(ScenarioFixture fixture, string rule = "any")
    {
        var path = Path.Combine(fixture.Root, "features/catalogue/catalogue.app.yaml");
        File.WriteAllText(path, File.ReadAllText(path)
            .Replace("    onApproved: PublishProduct", "      - name: FinanceReview\n        approvers: { role: Finance }\n        rule: " + rule + "\n    onApproved: PublishProduct")
            .Replace("read: [Sales, Warehouse, Support, Manager, Admin]", "read: [Sales, Warehouse, Support, Manager, Admin, Finance]"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Sequential_decisions_keep_intermediate_Draft_and_preserve_comments_and_actors(bool reject)
    {
        using var fixture = StepFixture.Create(Given, Create + "\n" + """
            - { approve: { record: TV, step: ManagerReview }, as: { user: manager.dev } }
            """ + "\n- { " + (reject ? "reject" : "approve") + ": { record: TV, step: FinanceReview, comment: Final review }, as: { user: finance.dev } }");
        TwoSteps(fixture);
        using var suite = StepFixture.Prepare(fixture);
        using var context = StepFixture.Open(suite);
        var actions = new ScenarioSteps(context);
        Assert.Equal(ScenarioOutcome.Success, actions.Execute("catalogue", context.Scenario.Steps[0]).Outcome);
        Assert.Equal(ScenarioOutcome.Success, actions.Execute("catalogue", context.Scenario.Steps[1]).Outcome);
        Assert.Equal("Draft", Assert.Single(StepFixture.Rows(context, "Catalogue.Product"))["status"]);
        var repo = new ApprovalRepository(context.Provider);
        using (var connection = context.Provider.Connections.Open())
        using (var tx = connection.BeginTransaction())
        {
            var request = Assert.Single(repo.Requests(connection, tx));
            var steps = repo.Steps(connection, tx, request.Id);
            Assert.Equal(new[] { "Approved", "Active" }, steps.Select(s => s.Status));
            Assert.Equal("", repo.Assignments(connection, tx, steps[0].Id).Single(a => a.Status == "Approved").Comment);
        }
        Assert.Equal(ScenarioOutcome.Success, actions.Execute("catalogue", context.Scenario.Steps[2]).Outcome);
        Assert.Equal(reject ? "Draft" : "Active", Assert.Single(StepFixture.Rows(context, "Catalogue.Product"))["status"]);
        using var after = context.Provider.Connections.Open();
        using var read = after.BeginTransaction();
        var final = Assert.Single(repo.Requests(after, read));
        Assert.Equal(reject ? "Rejected" : "Approved", final.Status);
        var finance = repo.Assignments(after, read, repo.Steps(after, read, final.Id)[1].Id).Single(a => a.Status == (reject ? "Rejected" : "Approved"));
        Assert.Equal("Final review", finance.Comment);
        Assert.Equal(context.Users.Find("dev:finance.dev")!.Id, finance.ApproverId);
        Assert.NotEmpty(new ApprovalAuditWriter(context.Provider).ReadForRequest(after, read, final.Id));
    }

    [Fact]
    public void All_step_includes_named_and_synthetic_users_and_needs_every_decision()
    {
        using var fixture = StepFixture.Create(Given, Create + "\n" + """
            - { approve: { record: TV, step: ManagerReview }, as: { user: manager.dev } }
            - { approve: { record: TV, step: FinanceReview }, as: { user: finance.dev } }
            - { approve: { record: TV, step: FinanceReview }, as: { role: Finance } }
            """);
        TwoSteps(fixture, "all");
        using var suite = StepFixture.Prepare(fixture);
        using var context = StepFixture.Open(suite);
        var actions = new ScenarioSteps(context);
        for (var i = 0; i < 3; i++) Assert.Equal(ScenarioOutcome.Success, actions.Execute("catalogue", context.Scenario.Steps[i]).Outcome);
        Assert.Equal("Draft", Assert.Single(StepFixture.Rows(context, "Catalogue.Product"))["status"]);
        Assert.Equal(ScenarioOutcome.Success, actions.Execute("catalogue", context.Scenario.Steps[3]).Outcome);
        Assert.Equal("Active", Assert.Single(StepFixture.Rows(context, "Catalogue.Product"))["status"]);
    }

    [Fact]
    public void Missing_non_owner_and_cancelled_targets_never_become_expected_refusals()
    {
        using var fixture = StepFixture.Create(Given, Create + "\n" + """
            - { approve: { record: TV, step: ManagerReview }, as: { user: finance.dev } }
            - { approve: { record: Missing, step: ManagerReview }, as: { user: manager.dev } }
            - { delete: TV, entity: Product, as: { user: admin.dev } }
            - { approve: { record: TV, step: ManagerReview }, as: { user: manager.dev } }
            """);
        using var suite = StepFixture.Prepare(fixture);
        using var context = StepFixture.Open(suite);
        var actions = new ScenarioSteps(context);
        Assert.Equal(ScenarioOutcome.Success, actions.Execute("catalogue", context.Scenario.Steps[0]).Outcome);
        Assert.Equal(ScenarioOutcome.UnexpectedFailure, actions.Execute("catalogue", context.Scenario.Steps[1]).Outcome);
        Assert.Equal(ScenarioOutcome.UnexpectedFailure, actions.Execute("catalogue", context.Scenario.Steps[2]).Outcome);
        Assert.Equal(ScenarioOutcome.Success, actions.Execute("catalogue", context.Scenario.Steps[3]).Outcome);
        Assert.Equal(ScenarioOutcome.UnexpectedFailure, actions.Execute("catalogue", context.Scenario.Steps[4]).Outcome);
        using var connection = context.Provider.Connections.Open();
        using var tx = connection.BeginTransaction();
        Assert.Equal("Cancelled", Assert.Single(new ApprovalRepository(context.Provider).Requests(connection, tx)).Status);
    }

    [Fact]
    public void Decision_service_rechecks_persisted_roles_and_does_not_trust_the_original_scenario_caller()
    {
        using var fixture = StepFixture.Create(Given, Create + "\n" +
            "- { approve: { record: TV, step: ManagerReview }, as: { user: manager.dev } }");
        using var suite = StepFixture.Prepare(fixture);
        using var context = StepFixture.Open(suite);
        var actions = new ScenarioSteps(context);
        Assert.Equal(ScenarioOutcome.Success, actions.Execute("catalogue", context.Scenario.Steps[0]).Outcome);
        context.Users.SignIn("dev:manager.dev", "manager.dev", null, ["Sales"]);
        Assert.Contains("Manager", context.CallerFor(context.Scenario.Steps[1].Identity).Roles);
        Assert.Equal(ScenarioOutcome.Forbidden, actions.Execute("catalogue", context.Scenario.Steps[1]).Outcome);
        using var connection = context.Provider.Connections.Open();
        using var tx = connection.BeginTransaction();
        Assert.Equal("Pending", Assert.Single(new ApprovalRepository(context.Provider).Requests(connection, tx)).Status);
    }

    [Fact]
    public void Multiple_request_histories_and_seeded_targets_without_requests_are_ambiguous_or_missing_failures()
    {
        using var fixture = StepFixture.Create(Given, Create + "\n" +
            "- { approve: { record: TV, step: ManagerReview }, as: { user: manager.dev } }");
        using var suite = StepFixture.Prepare(fixture);
        using var context = StepFixture.Open(suite);
        var actions = new ScenarioSteps(context);
        Assert.Equal(ScenarioOutcome.Success, actions.Execute("catalogue", context.Scenario.Steps[0]).Outcome);
        using (var connection = context.Provider.Connections.Open())
        using (var tx = connection.BeginTransaction())
        {
            var repository = new ApprovalRepository(context.Provider);
            var first = Assert.Single(repository.Requests(connection, tx));
            Assert.True(repository.TransitionRequest(connection, tx, first.Id, "Pending", "Cancelled", context.Clock.GetUtcNow().UtcDateTime));
            repository.CancelSteps(connection, tx, first.Id, context.Clock.GetUtcNow().UtcDateTime);
            repository.CreateRequest(connection, tx, new ApprovalRequestCreate(first.DefinitionId, first.RecordId, "Pending",
                first.ModelCommit, first.RequestedBy, first.RequestedAt, first.TriggerField, first.TriggerState),
                [new ApprovalStepCreate(1, "ManagerReview", "any", "Role", "Manager")]);
            tx.Commit();
        }
        var ambiguous = actions.Execute("catalogue", context.Scenario.Steps[1]);
        Assert.Equal(ScenarioOutcome.UnexpectedFailure, ambiguous.Outcome);
        Assert.Contains("2 requests", ambiguous.Problem!.Actual);
        Assert.Equal(context.Scenario.Steps[1].Selector!.Source.Line, ambiguous.Problem.Location.Line);

        using var seedFixture = StepFixture.Create(StepFixture.ProductGiven.Replace("status: Active", "status: Draft"),
            "- { approve: { record: TV, step: ManagerReview }, as: { user: manager.dev } }");
        using var seededSuite = StepFixture.Prepare(seedFixture);
        using var seeded = StepFixture.Open(seededSuite);
        var missing = new ScenarioSteps(seeded).Execute("catalogue", seeded.Scenario.Steps[0]);
        Assert.Equal(ScenarioOutcome.UnexpectedFailure, missing.Outcome);
        Assert.Contains("0 requests", missing.Problem!.Actual);
    }

    [Fact]
    public void A_model_changed_decision_is_an_unexpected_failure_and_leaves_the_pending_request_unchanged()
    {
        using var fixture = StepFixture.Create(StepFixture.ProductGiven.Replace("status: Active", "status: Draft"),
            "- { approve: { record: TV, step: ManagerReview }, as: { user: manager.dev } }");
        using var suite = StepFixture.Prepare(fixture);
        using var context = StepFixture.Open(suite);
        using (var connection = context.Provider.Connections.Open())
        using (var tx = connection.BeginTransaction())
        {
            var repository = new ApprovalRepository(context.Provider);
            var definition = repository.FindDefinition(connection, tx, "Catalogue.ProductApproval")!;
            var actor = context.Users.Find("dev:manager.dev")!;
            var row = Assert.Single(new ScenarioRecordResolver(context.Provider, context.Model).Rows(context.Model.FindEntity("Catalogue.Product")!, connection, tx));
            var request = repository.CreateRequest(connection, tx, new ApprovalRequestCreate(definition.Id, (long)row["id"]!, "Pending",
                "older-model-commit", actor.Id, context.Clock.GetUtcNow().UtcDateTime, "status", "Draft"),
                [new ApprovalStepCreate(1, "ManagerReview", "any", "Role", "Manager")]);
            var step = Assert.Single(repository.Steps(connection, tx, request));
            Assert.True(repository.ActivateStep(connection, tx, step.Id, context.Clock.GetUtcNow().UtcDateTime));
            repository.AddAssignment(connection, tx, step.Id, actor.Id);
            tx.Commit();
        }
        var failed = new ScenarioSteps(context).Execute("catalogue", context.Scenario.Steps[0]);
        Assert.Equal(ScenarioOutcome.UnexpectedFailure, failed.Outcome);
        Assert.Contains("model has changed", failed.Problem!.Actual);
        Assert.Empty(failed.FailedRules);
        using var after = context.Provider.Connections.Open();
        using var read = after.BeginTransaction();
        Assert.Equal("Pending", Assert.Single(new ApprovalRepository(context.Provider).Requests(after, read)).Status);
    }

    [Fact]
    public void Final_completion_rule_refusal_rolls_back_decision_notifications_and_audit()
    {
        using var fixture = StepFixture.Create(Given, Create + "\n" + """
            - { approve: { record: TV, step: ManagerReview }, as: { user: manager.dev } }
            - { approve: { record: TV, step: FinanceReview }, as: { user: finance.dev } }
            """);
        TwoSteps(fixture);
        using var suite = StepFixture.Prepare(fixture);
        using var context = StepFixture.Open(suite);
        var actions = new ScenarioSteps(context);
        Assert.Equal(ScenarioOutcome.Success, actions.Execute("catalogue", context.Scenario.Steps[0]).Outcome);
        Assert.Equal(ScenarioOutcome.Success, actions.Execute("catalogue", context.Scenario.Steps[1]).Outcome);
        var entity = context.Model.FindEntity("Catalogue.Product")!;
        var row = Assert.Single(StepFixture.Rows(context, entity.QualifiedName));
        var repository = new ApprovalRepository(context.Provider);
        int auditCount;
        using (var connection = context.Provider.Connections.Open())
        using (var tx = connection.BeginTransaction())
        {
            var write = context.Provider.Writes.Update(entity, (long)row["id"]!, new Dictionary<string, object?> { ["price"] = 1500d, ["warrantyMonths"] = 0L });
            connection.Execute(write.Sql, new DynamicParameters(write.Parameters), tx);
            var request = Assert.Single(repository.Requests(connection, tx));
            auditCount = new ApprovalAuditWriter(context.Provider).ReadForRequest(connection, tx, request.Id).Count;
            tx.Commit();
        }
        var inbox = new NotificationInboxService(context.Provider, context.Model, context.Approvals, context.Clock);
        var counts = context.Identities.Select(i => inbox.List(i.Caller).Items.Count).ToArray();
        var failed = actions.Execute("catalogue", context.Scenario.Steps[2]);
        Assert.Equal(ScenarioOutcome.Rejected, failed.Outcome);
        Assert.Contains("Catalogue.PremiumNeedsWarranty", failed.FailedRules);
        Assert.Contains(failed.Errors, e => e.Code == "rule" && e.Field == "warrantyMonths");
        Assert.Equal("Draft", Assert.Single(StepFixture.Rows(context, entity.QualifiedName))["status"]);
        Assert.Equal(counts, context.Identities.Select(i => inbox.List(i.Caller).Items.Count));
        using var after = context.Provider.Connections.Open();
        using var read = after.BeginTransaction();
        var pending = Assert.Single(repository.Requests(after, read));
        Assert.Equal("Pending", pending.Status);
        Assert.Equal("Active", repository.Steps(after, read, pending.Id)[1].Status);
        Assert.Equal(auditCount, new ApprovalAuditWriter(context.Provider).ReadForRequest(after, read, pending.Id).Count);
        Assert.All(repository.Assignments(after, read, repository.Steps(after, read, pending.Id)[1].Id), a => Assert.Equal("Pending", a.Status));
    }
}
