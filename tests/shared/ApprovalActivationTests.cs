using System.Text.Json;
using Dapper;
using Karu.Data.Approvals;
using Karu.Data.Platform;
using Karu.Data.Records;
using Karu.Metamodel;

namespace Karu.Tests;

[Collection("Approval writer gate")]
public sealed class ApprovalActivationTests
{
    [DbFact]
    public void Draft_default_entry_snapshots_order_and_activates_exactly_one_role_step()
    {
        using var db = new ApprovalRepositoryFixture();
        using var connection = db.Open();
        connection.Execute("CREATE TABLE catalogue_product (id INTEGER PRIMARY KEY, status TEXT, deleted_at TEXT NULL)");
        connection.Execute("INSERT INTO catalogue_product(id,status) VALUES (1,'Draft')");
        var status = new FieldDef("status", FieldType.Enum, "status", Label.ForField("catalogue", "Product", "status"),
            enumValues: ["Draft", "Active"], readOnly: true, defaultValue: "Draft");
        var entity = new EntityDef("catalogue", "Product", [status]);
        var approval = Def([new("First", ApprovalRuleDef.Any, Role("Manager")), new("Second", ApprovalRuleDef.All, Role("Manager"))]);
        var model = Model(entity, approval);
        var pipeline = new SavePipeline(db.Provider, model);
        var directory = new Directory();
        pipeline.ApprovalUsers = new PlatformUserStore(db.Provider);
        pipeline.ApproverDirectory = directory;
        var actor = pipeline.ApprovalUsers.Find("dev:Manager")!;
        var scope = new SaveScope(connection, connection.BeginTransaction(), new Caller("Manager", new HashSet<string> { "Manager" }), pipeline, "commit-10", actor);
        var engine = new ApprovalEngine(new ApprovalRepository(db.Provider), new ApprovalAuditWriter(db.Provider));
        var id = engine.Activate(scope, approval, entity, 1, (_, _, _, _) => { });
        var request = new ApprovalRepository(db.Provider).GetRequest(connection, scope.Transaction, id)!;
        var steps = new ApprovalRepository(db.Provider).Steps(connection, scope.Transaction, id);
        Assert.Equal("Pending", request.Status);
        Assert.Equal("commit-10", request.ModelCommit);
        Assert.Equal("status", request.TriggerField);
        Assert.Equal("Draft", request.TriggerState);
        Assert.Equal(new[] { 1, 2 }, steps.Select(s => s.StepNo));
        Assert.Equal(new[] { "Active", "Waiting" }, steps.Select(s => s.Status));
        Assert.Equal(2, new ApprovalRepository(db.Provider).Assignments(connection, scope.Transaction, steps[0].Id).Count);
        scope.Transaction.Rollback();
    }

    [DbFact]
    public void Conditional_skip_uses_sql_adr_semantics_and_insufficient_role_set_fails()
    {
        using var db = new ApprovalRepositoryFixture();
        using var connection = db.Open();
        connection.Execute("CREATE TABLE catalogue_product (id INTEGER PRIMARY KEY, status TEXT, deleted_at TEXT NULL)");
        connection.Execute("INSERT INTO catalogue_product(id,status) VALUES (1,'Draft')");
        var status = new FieldDef("status", FieldType.String, "status", Label.ForField("catalogue", "Product", "status"), readOnly: true);
        var entity = new EntityDef("catalogue", "Product", [status]);
        var approval = Def([new("Case", ApprovalRuleDef.Any, Role("Manager"), new CondCompare("status", CondOp.Eq, "draft")),
            new("NeedThree", ApprovalRuleDef.AtLeastCount(3), Role("Manager"))]);
        var model = Model(entity, approval);
        var pipeline = new SavePipeline(db.Provider, model) { ApprovalUsers = new PlatformUserStore(db.Provider), ApproverDirectory = new Directory() };
        var actor = pipeline.ApprovalUsers.Find("dev:Manager")!;
        var scope = new SaveScope(connection, connection.BeginTransaction(), new Caller("Manager", new HashSet<string>()), pipeline, "commit", actor);
        var engine = new ApprovalEngine(new ApprovalRepository(db.Provider), new ApprovalAuditWriter(db.Provider));
        var error = Assert.Throws<ApprovalUnavailableException>(() => engine.Activate(scope, approval, entity, 1,
            (_, _, _, _) => { }));
        Assert.Contains("too few eligible signed-in approvers", error.Message, StringComparison.Ordinal);
        scope.Transaction.Rollback();
        using var check = connection.BeginTransaction();
        Assert.Empty(new ApprovalRepository(db.Provider).Requests(connection, check, recordId: 1));
        check.Rollback();
        var emptyApproval = Def([new("Empty", ApprovalRuleDef.Any, Role("NoEligible"))]);
        using var emptyTx = connection.BeginTransaction();
        var emptyScope = new SaveScope(connection, emptyTx, new Caller("Manager", new HashSet<string>()), pipeline, "commit", actor);
        Assert.Throws<ApprovalUnavailableException>(() => engine.Activate(emptyScope, emptyApproval, entity, 1,
            (_, _, _, _) => { }));
        emptyTx.Rollback();
    }

    [DbFact]
    public void Two_step_any_then_all_threshold_and_failed_completion_roll_back_only_attempt()
    {
        using var db = new ApprovalRepositoryFixture();
        using var connection = db.Open();
        connection.Execute("CREATE TABLE catalogue_product (id INTEGER PRIMARY KEY, status TEXT, deleted_at TEXT NULL)");
        connection.Execute("INSERT INTO catalogue_product(id,status) VALUES (1,'Draft')");
        var status = new FieldDef("status", FieldType.String, "status", Label.ForField("catalogue", "Product", "status"));
        var entity = new EntityDef("catalogue", "Product", [status]);
        var approval = Def([new("First", ApprovalRuleDef.Any, Role("Manager")), new("Second", ApprovalRuleDef.All, Role("Manager"))]);
        var model = Model(entity, approval);
        var pipeline = new SavePipeline(db.Provider, model) { ApprovalUsers = new PlatformUserStore(db.Provider), ApproverDirectory = new Directory() };
        var actor = pipeline.ApprovalUsers.Find("dev:Manager")!;
        var repo = new ApprovalRepository(db.Provider);
        var engine = new ApprovalEngine(repo, new ApprovalAuditWriter(db.Provider));
        var caller = new Caller("Manager", new HashSet<string>());
        long requestId;
        using (var tx = connection.BeginTransaction())
        {
            var scope = new SaveScope(connection, tx, caller, pipeline, "commit", actor);
            requestId = engine.Activate(scope, approval, entity, 1, (_, _, _, _) => { });
            tx.Commit();
        }
        ApprovalStep firstStep;
        long firstAssignment;
        long siblingAssignment;
        using (var tx = connection.BeginTransaction())
        {
            firstStep = repo.Steps(connection, tx, requestId)[0];
            var initialAssignments = repo.Assignments(connection, tx, firstStep.Id);
            firstAssignment = initialAssignments[0].Id;
            siblingAssignment = initialAssignments[1].Id;
            tx.Commit();
        }
        using (var tx = connection.BeginTransaction())
        {
            var scope = new SaveScope(connection, tx, caller, pipeline, "commit", actor);
            engine.Decide(scope, repo.GetRequest(connection, tx, requestId)!, firstStep, repo.GetAssignment(connection, tx, firstAssignment)!,
                approval, entity, "Approved", "first", (_, _, _, _) => { });
            tx.Commit();
        }
        using (var tx = connection.BeginTransaction())
        {
            var steps = repo.Steps(connection, tx, requestId);
            Assert.Equal("Approved", steps[0].Status);
            Assert.Equal("Active", steps[1].Status);
            Assert.Equal(2, repo.Assignments(connection, tx, steps[1].Id).Count);
            var nextAssignments = repo.Assignments(connection, tx, steps[1].Id);
            var scope = new SaveScope(connection, tx, caller, pipeline, "commit", actor);
            engine.Decide(scope, repo.GetRequest(connection, tx, requestId)!, steps[1], nextAssignments[0], approval, entity,
                "Approved", "intermediate", (_, _, _, _) => { });
            Assert.Throws<InvalidOperationException>(() => engine.Decide(scope, repo.GetRequest(connection, tx, requestId)!, steps[1], nextAssignments[1],
                approval, entity, "Approved", "callback", (_, _, _, _) => throw new InvalidOperationException("injected callback")));
            tx.Rollback();
        }
        using (var tx = connection.BeginTransaction())
        {
            var steps = repo.Steps(connection, tx, requestId);
            Assert.Equal("Approved", repo.GetAssignment(connection, tx, firstAssignment)!.Status);
            Assert.Equal("Cancelled", repo.GetAssignment(connection, tx, siblingAssignment)!.Status);
            Assert.Equal("Approved", steps[0].Status);
            Assert.Equal("Active", steps[1].Status);
            Assert.Equal("Pending", repo.GetRequest(connection, tx, requestId)!.Status);
            Assert.All(repo.Assignments(connection, tx, steps[1].Id), a => Assert.Equal("Pending", a.Status));
            tx.Rollback();
        }
    }

    [DbFact]
    public void Resolver_subjects_are_ordinal_deduplicated_and_unknown_users_fail_activation()
    {
        using var db = new ApprovalRepositoryFixture();
        using var connection = db.Open();
        connection.Execute("CREATE TABLE catalogue_product (id INTEGER PRIMARY KEY, status TEXT, deleted_at TEXT NULL)");
        connection.Execute("INSERT INTO catalogue_product(id,status) VALUES (1,'Draft')");
        var field = new FieldDef("status", FieldType.String, "status", Label.ForField("catalogue", "Product", "status"));
        var entity = new EntityDef("catalogue", "Product", [field]);
        var contract = new ContractDef("Pick", "catalogue", Karu.Metamodel.ContractKind.ApproverResolver, "Catalogue.Product", null, []);
        var step = new ApprovalStepDef("Resolved", ApprovalRuleDef.Any,
            new ApprovalApproverDef(ApprovalApproverKind.Resolver, contract.QualifiedName, contract));
        var approval = Def([step]);
        var model = Model(entity, approval);
        var repository = new ApprovalRepository(db.Provider);
        var engine = new ApprovalEngine(repository, new ApprovalAuditWriter(db.Provider));
        var pipeline = new SavePipeline(db.Provider, model, new ResolverInvoker(["dev:Manager", "dev:Manager"]))
        { ApprovalUsers = new PlatformUserStore(db.Provider), ApproverDirectory = new Directory() };
        var actor = pipeline.ApprovalUsers.Find("dev:Manager")!;
        using (var tx = connection.BeginTransaction())
        {
            var scope = new SaveScope(connection, tx, new Caller("Manager", new HashSet<string>()), pipeline, "commit", actor);
            var id = engine.Activate(scope, approval, entity, 1, (_, _, _, _) => { });
            var active = Assert.Single(repository.Steps(connection, tx, id));
            Assert.Single(repository.Assignments(connection, tx, active.Id));
            tx.Rollback();
        }
        var unknownPipeline = new SavePipeline(db.Provider, model, new ResolverInvoker(["dev:ghost"]))
        { ApprovalUsers = new PlatformUserStore(db.Provider), ApproverDirectory = new Directory() };
        using (var tx = connection.BeginTransaction())
        {
            var scope = new SaveScope(connection, tx, new Caller("Manager", new HashSet<string>()), unknownPipeline, "commit", actor);
            Assert.Throws<ExtensionFailedException>(() => engine.Activate(scope, approval, entity, 1,
                (_, _, _, _) => { }));
            tx.Rollback();
        }
    }

    [DbFact]
    public void Null_condition_matches_null_live_value_and_all_skipped_completes_in_same_transaction()
    {
        using var db = new ApprovalRepositoryFixture();
        using var connection = db.Open();
        connection.Execute("CREATE TABLE catalogue_product (id INTEGER PRIMARY KEY, status TEXT, deleted_at TEXT NULL)");
        connection.Execute("INSERT INTO catalogue_product(id,status) VALUES (1,NULL)");
        var field = new FieldDef("status", FieldType.String, "status", Label.ForField("catalogue", "Product", "status"));
        var entity = new EntityDef("catalogue", "Product", [field]);
        var approval = Def([new("Null", ApprovalRuleDef.Any, Role("Manager"), new CondCompare("status", CondOp.IsNull, null))]);
        // A true null condition activates; complementary false condition exercises all-skipped auto-completion.
        var model = Model(entity, approval);
        var pipeline = new SavePipeline(db.Provider, model) { ApprovalUsers = new PlatformUserStore(db.Provider), ApproverDirectory = new Directory() };
        var actor = pipeline.ApprovalUsers.Find("dev:Manager")!;
        var repo = new ApprovalRepository(db.Provider);
        var engine = new ApprovalEngine(repo, new ApprovalAuditWriter(db.Provider));
        using (var tx = connection.BeginTransaction())
        {
            var scope = new SaveScope(connection, tx, new Caller("Manager", new HashSet<string>()), pipeline, "commit", actor);
            var id = engine.Activate(scope, approval, entity, 1, (_, _, _, _) => { });
            Assert.Equal("Active", Assert.Single(repo.Steps(connection, tx, id)).Status);
            tx.Rollback();
        }
        var falseApproval = Def([new("NotNull", ApprovalRuleDef.Any, Role("Manager"), new CondCompare("status", CondOp.IsNull, false))]);
        var completionCalls = 0;
        using (var tx = connection.BeginTransaction())
        {
            var scope = new SaveScope(connection, tx, new Caller("Manager", new HashSet<string>()), pipeline, "commit", actor);
            var id = engine.Activate(scope, falseApproval, entity, 1, (_, request, _, _) =>
            { Assert.Equal("Approved", request.Status); ++completionCalls; });
            Assert.Equal("Approved", repo.GetRequest(connection, tx, id)!.Status);
            Assert.Equal("Skipped", Assert.Single(repo.Steps(connection, tx, id)).Status);
            tx.Rollback();
        }
        Assert.Equal(1, completionCalls);
    }

    [DbFact]
    public void Failed_later_step_activation_rolls_back_last_attempt_but_preserves_prior_committed_decision()
    {
        using var db = new ApprovalRepositoryFixture();
        using var connection = db.Open();
        connection.Execute("CREATE TABLE catalogue_product (id INTEGER PRIMARY KEY, status TEXT, deleted_at TEXT NULL)");
        connection.Execute("INSERT INTO catalogue_product(id,status) VALUES (1,'Draft')");
        var field = new FieldDef("status", FieldType.String, "status", Label.ForField("catalogue", "Product", "status"));
        var entity = new EntityDef("catalogue", "Product", [field]);
        var approval = Def([new("AllTwo", ApprovalRuleDef.All, Role("Manager")), new("TooMany", ApprovalRuleDef.AtLeastCount(3), Role("Manager"))]);
        var pipeline = new SavePipeline(db.Provider, Model(entity, approval)) { ApprovalUsers = new PlatformUserStore(db.Provider), ApproverDirectory = new Directory() };
        var actor = pipeline.ApprovalUsers.Find("dev:Manager")!;
        var repo = new ApprovalRepository(db.Provider);
        var engine = new ApprovalEngine(repo, new ApprovalAuditWriter(db.Provider));
        var caller = new Caller("Manager", new HashSet<string>());
        long requestId;
        using (var tx = connection.BeginTransaction())
        {
            var scope = new SaveScope(connection, tx, caller, pipeline, "commit", actor);
            requestId = engine.Activate(scope, approval, entity, 1, (_, _, _, _) => { });
            tx.Commit();
        }
        using (var tx = connection.BeginTransaction())
        {
            var step = repo.Steps(connection, tx, requestId)[0];
            var assignments = repo.Assignments(connection, tx, step.Id);
            var scope = new SaveScope(connection, tx, caller, pipeline, "commit", actor);
            engine.Decide(scope, repo.GetRequest(connection, tx, requestId)!, step, assignments[0], approval, entity,
                "Approved", "prior", (_, _, _, _) => { });
            tx.Commit();
        }
        using (var tx = connection.BeginTransaction())
        {
            var steps = repo.Steps(connection, tx, requestId);
            var assignments = repo.Assignments(connection, tx, steps[0].Id);
            var scope = new SaveScope(connection, tx, caller, pipeline, "commit", actor);
            Assert.Throws<ApprovalUnavailableException>(() => engine.Decide(scope, repo.GetRequest(connection, tx, requestId)!, steps[0], assignments[1],
                approval, entity, "Approved", "trigger failure", (_, _, _, _) => { }));
            tx.Rollback();
        }
        using (var tx = connection.BeginTransaction())
        {
            var steps = repo.Steps(connection, tx, requestId);
            var assignments = repo.Assignments(connection, tx, steps[0].Id);
            Assert.Equal("Approved", assignments[0].Status);
            Assert.Equal("Pending", assignments[1].Status);
            Assert.Equal("Active", steps[0].Status);
            Assert.Equal("Waiting", steps[1].Status);
            Assert.Equal("Pending", repo.GetRequest(connection, tx, requestId)!.Status);
            tx.Rollback();
        }
    }

    [DbFact]
    public void First_rejection_cancels_pending_assignments_and_later_steps_without_rewriting_settled_history()
    {
        using var db = new ApprovalRepositoryFixture();
        using var connection = db.Open();
        connection.Execute("CREATE TABLE catalogue_product (id INTEGER PRIMARY KEY, status TEXT, deleted_at TEXT NULL)");
        connection.Execute("INSERT INTO catalogue_product(id,status) VALUES (1,'Draft')");
        var field = new FieldDef("status", FieldType.String, "status", Label.ForField("catalogue", "Product", "status"));
        var entity = new EntityDef("catalogue", "Product", [field]);
        var approval = Def([new("First", ApprovalRuleDef.Any, Role("Manager")), new("Second", ApprovalRuleDef.Any, Role("Manager"))]);
        var pipeline = new SavePipeline(db.Provider, Model(entity, approval)) { ApprovalUsers = new PlatformUserStore(db.Provider), ApproverDirectory = new Directory() };
        var actor = pipeline.ApprovalUsers.Find("dev:Manager")!;
        var repo = new ApprovalRepository(db.Provider);
        var engine = new ApprovalEngine(repo, new ApprovalAuditWriter(db.Provider));
        var caller = new Caller("Manager", new HashSet<string>());
        using (var tx = connection.BeginTransaction())
        {
            var scope = new SaveScope(connection, tx, caller, pipeline, "commit", actor);
            var requestId = engine.Activate(scope, approval, entity, 1, (_, _, _, _) => { });
            var steps = repo.Steps(connection, tx, requestId);
            var assignments = repo.Assignments(connection, tx, steps[0].Id);
            engine.Decide(scope, repo.GetRequest(connection, tx, requestId)!, steps[0], assignments[0], approval, entity,
                "Rejected", "no", (_, request, _, _) => Assert.Equal("Rejected", request.Status));
            Assert.Equal("Rejected", repo.GetRequest(connection, tx, requestId)!.Status);
            Assert.Equal("Cancelled", repo.GetStep(connection, tx, steps[0].Id)!.Status);
            Assert.Equal("Cancelled", repo.GetStep(connection, tx, steps[1].Id)!.Status);
            Assert.Equal("Rejected", repo.GetAssignment(connection, tx, assignments[0].Id)!.Status);
            Assert.Equal("Cancelled", repo.GetAssignment(connection, tx, assignments[1].Id)!.Status);
            tx.Rollback();
        }
    }

    [DbFact]
    public void Any_all_and_at_least_thresholds_are_exact_counts()
    {
        Assert.Equal(1, ApprovalEngine.Required(ApprovalRuleDef.Any, 4));
        Assert.Equal(4, ApprovalEngine.Required(ApprovalRuleDef.All, 4));
        Assert.Equal(3, ApprovalEngine.Required(ApprovalRuleDef.AtLeastCount(3), 5));
        Assert.True(ApprovalEngine.Required(ApprovalRuleDef.AtLeastCount(3), 5) <= 5);
        Assert.False(ApprovalEngine.Required(ApprovalRuleDef.AtLeastCount(6), 5) <= 5);
    }

    private sealed class ResolverInvoker(IReadOnlyList<string> subjects) : Karu.Extensions.Sdk.IExtensionInvoker
    {
        public Task<Karu.Extensions.Sdk.InvocationResult> InvokeAsync(string contract, JsonElement input, CancellationToken ct = default) =>
            Task.FromResult(Karu.Extensions.Sdk.InvocationResult.ForApprovers(contract, subjects));
    }

    private static AppModel Model(EntityDef entity, ApprovalDef approval) => new("m", "M",
        [new FeatureDef("catalogue", "Catalogue", [entity]) { Approvals = [approval] }], new DataSourceDef("default", Dialect.Name, null));
    private static ApprovalDef Def(IReadOnlyList<ApprovalStepDef> steps) => new("Review", "catalogue", "Catalogue.Product", "status", "Draft", steps,
        new ApprovalCompletionDef("Catalogue.Finish", []), new ApprovalCompletionDef("Catalogue.Reject", []));
    private static ApprovalApproverDef Role(string name) => new(ApprovalApproverKind.Role, name);

    private sealed class Directory : IApproverDirectory
    {
        private static readonly ApproverIdentity Manager = new("dev:Manager", "Manager", ["Manager"]);
        private static readonly ApproverIdentity ManagerLower = new("dev:manager", "manager", ["Manager"]);
        public ApproverIdentity? Find(string subject) => subject switch { "dev:Manager" => Manager, "dev:manager" => ManagerLower, _ => null };
        public IReadOnlyList<ApproverIdentity> ForRole(string role) => role == "Manager" ? [Manager, ManagerLower] : [];
        public bool HasRole(string subject, string role) => role == "Manager" && subject is "dev:Manager" or "dev:manager";
    }
}
