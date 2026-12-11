using System.Text.Json;
using Dapper;
using Karu.Data.Approvals;
using Karu.Data.Platform;
using Karu.Data.Records;
using Karu.Metamodel;

namespace Karu.Data.PostgreSql.Tests;

[Collection("Approval writer gate")]
public sealed class ApprovalScopeTests
{
    [PostgresFact]
    public void Scope_carries_actor_commit_correlation_and_shared_approval_bound_independent_of_events()
    {
        using var db = new PgSchema();
        var pipeline = new SavePipeline(db.Provider, TestSupport.Catalogue());
        using var connection = db.Open();
        using var tx = connection.BeginTransaction();
        var caller = new Caller("manager.dev", new HashSet<string> { "Manager" });
        var actor = new PlatformUser(42, "dev:manager.dev", "manager.dev", null, DateTime.UtcNow, DateTime.UtcNow);
        var root = new SaveScope(connection, tx, caller, pipeline, "commit-sentinel", actor);
        Assert.Null(root.PlatformOrigin);
        var trusted = root.AsTrustedPlatform(requestId: 9);
        var nested = trusted.Nested("Catalogue.Event", "Catalogue.Subscriber");
        Assert.Same(tx, nested.Transaction);
        Assert.Same(connection, nested.Connection);
        Assert.Same(caller, nested.Caller);
        Assert.Same(actor, nested.InitiatingActor);
        Assert.Equal("commit-sentinel", nested.ModelCommit);
        Assert.Equal(9, nested.PlatformOrigin!.AuditCorrelation);
        Assert.Equal("dev:manager.dev", nested.PlatformOrigin.InitiatingSubject);
        Assert.Same(root.ApprovalChain, nested.ApprovalChain);
        Assert.Equal(1, nested.Depth);
        for (var i = 0; i < 16; ++i) nested.ApprovalChain.Advance("Catalogue.Approval");
        Assert.Equal(0, root.Depth);
        Assert.Throws<ExtensionFailedException>(() => root.ApprovalChain.Advance("Catalogue.Overflow"));
        Assert.Null(new SaveScope(connection, tx, Caller.Unrestricted, pipeline).PlatformOrigin);
    }

    [PostgresFact]
    public void Runtime_context_resolves_only_persisted_current_actor_without_granting_authority()
    {
        using var db = new PgSchema();
        new PlatformMigrationRunner(db.Provider.PlatformMigrations).Initialize();
        var users = new PlatformUserStore(db.Provider);
        var actor = users.Upsert("dev:manager.dev", "manager.dev", null);
        var directory = new CurrentDirectory();
        var context = new ApprovalRuntimeContext(users, directory, "unavailable-sentinel", name => "dev:" + name);
        var pipeline = new SavePipeline(db.Provider, TestSupport.Catalogue());
        using var connection = db.Open();
        using var tx = db.Provider.BeginWriteTransaction(connection, ApprovalRuntimeContext.GateTimeout);
        var caller = new Caller("manager.dev", new HashSet<string> { "System" });
        var scope = context.Scope(connection, tx, caller, pipeline);
        Assert.Equal(actor.Id, scope.InitiatingActor!.Id);
        Assert.Same(caller, scope.Caller);
        Assert.Equal("unavailable-sentinel", scope.ModelCommit);
        Assert.Null(scope.PlatformOrigin);
        Assert.Null(context.Scope(connection, tx, Caller.Unrestricted, pipeline).InitiatingActor);
        Assert.Null(context.Scope(connection, tx, new Caller("unsigned.dev", new HashSet<string>()), pipeline).InitiatingActor);
        Assert.Equal(1, connection.QuerySingle<int>("SELECT count(*) FROM karu_user", transaction: tx));
        tx.Rollback();
    }

    [PostgresFact]
    public void Subscriber_System_command_reuses_root_gate_and_preserves_user_and_atomicity()
    {
        foreach (var refuse in new[] { false, true })
        {
            using var db = new PgSchema();
            using var connection = db.Open();
            connection.Execute("CREATE TABLE catalogue_product (id BIGSERIAL PRIMARY KEY, name TEXT, owner TEXT, deleted_at TIMESTAMPTZ)");
            var name = new FieldDef("name", FieldType.String, "name", Label.ForField("catalogue", "Product", "name"), required: true);
            var owner = new FieldDef("owner", FieldType.String, "owner", Label.ForField("catalogue", "Product", "owner"));
            var value = new FieldDef("value", FieldType.String, "value", Label.ForField("catalogue", "Change", "value"), required: true);
            var entity = new EntityDef("catalogue", "Product", [name, owner]);
            var change = new CommandDef("Change", "catalogue", entity.QualifiedName, CommandKind.Custom, null, null,
                [value], [new("name", SetToken.Input("value"))], [], emits: ["Catalogue.Changed"]);
            var system = new CommandDef("Stamp", "catalogue", entity.QualifiedName, CommandKind.Custom, null,
                refuse ? new CondCompare("name", CondOp.Eq, "never") : null,
                [], [new("owner", SetToken.User)], []) { SystemOnly = true };
            var model = new AppModel("m", "M", [new FeatureDef("catalogue", "Catalogue", [entity])
            {
                Commands = [change, system], Events = [new EventDef("Changed", "catalogue", [])],
                Subscribers = [new SubscriberDef("Catalogue.Changed", "Catalogue.StampSubscriber", "catalogue")]
            }], new DataSourceDef("default", "postgresql", null));
            var records = new RecordService(db.Provider, model);
            var seed = records.Create(entity, JsonSerializer.SerializeToElement(new { name = "Original" }));
            var id = Convert.ToInt64(seed.Record!["id"]);
            var invoker = new StampSubscriber(id);
            new PlatformMigrationRunner(db.Provider.PlatformMigrations).Initialize((c, t) => new PlatformRegistrySynchronizer(db.Provider).Synchronize(model, c, t)); // Runtime contexts include historical approval storage and the audit trail needs the entity types.
            var approvals = new ApprovalRuntimeContext(new PlatformUserStore(db.Provider), new CurrentDirectory(), "commit", n => n);
            var transactions = new List<System.Data.Common.DbTransaction>();
            var services = new Karu.Data.Commands.CommandService(db.Provider, model, extensions: invoker, approvals: approvals)
            {
                BeforeWrite = (_, tx) => transactions.Add(tx)
            };
            var caller = new Caller("initiator", new HashSet<string>());
            var result = services.Run(change, id, JsonSerializer.SerializeToElement(new { value = "Changed" }), caller);
            Assert.Equal(1, invoker.Calls);
            if (refuse)
            {
                Assert.Equal(Karu.Data.Commands.CommandStatus.Invalid, result.Status);
                Assert.Equal("subscriber", Assert.Single(result.Errors).Code);
                Assert.Equal("Original", connection.QuerySingle<string>("SELECT name FROM catalogue_product"));
                Assert.Null(connection.QuerySingleOrDefault<string>("SELECT owner FROM catalogue_product"));
                Assert.Single(transactions);
            }
            else
            {
                Assert.Equal(Karu.Data.Commands.CommandStatus.Ok, result.Status);
                Assert.Equal("Changed", connection.QuerySingle<string>("SELECT name FROM catalogue_product"));
                Assert.Equal("initiator", connection.QuerySingle<string>("SELECT owner FROM catalogue_product"));
                Assert.Equal(2, transactions.Count);
                Assert.Same(transactions[0], transactions[1]);
            }
        }
    }

    private sealed class StampSubscriber(long id) : Karu.Extensions.Sdk.IExtensionInvoker
    {
        public int Calls { get; private set; }
        public Task<Karu.Extensions.Sdk.InvocationResult> InvokeAsync(string contract, JsonElement input, CancellationToken ct = default)
        {
            ++Calls;
            return Task.FromResult(Karu.Extensions.Sdk.InvocationResult.ForSubscriber(contract, null,
                [new Karu.Extensions.Sdk.WriteRequest.Run("Catalogue.Stamp", id, [])]));
        }
    }

    private sealed class CurrentDirectory : IApproverDirectory
    {
        public ApproverIdentity? Find(string subject) => subject is "dev:manager.dev" or "dev:unsigned.dev" ? new(subject, subject, []) : null;
        public IReadOnlyList<ApproverIdentity> ForRole(string role) => [];
        public bool HasRole(string subject, string role) => false;
    }

    [PostgresFact]
    public void Only_internal_platform_scope_can_run_System_and_it_keeps_business_checks_and_root_rollback()
    {
        using var db = new PgSchema();
        using var connection = db.Open();
        connection.Execute("CREATE TABLE catalogue_product (id BIGSERIAL PRIMARY KEY, name TEXT, deleted_at TIMESTAMPTZ)");
        var name = new FieldDef("name", FieldType.String, "name", Label.ForField("catalogue", "Product", "name"), required: true);
        var entity = new EntityDef("catalogue", "Product", [name]);
        var value = new FieldDef("value", FieldType.String, "value", Label.ForField("catalogue", "Finish", "value"), required: true);
        var command = new CommandDef("Finish", "catalogue", entity.QualifiedName, CommandKind.Custom, null,
            new CondCompare("name", CondOp.Eq, "Original"), [value], [new("name", SetToken.Input("value"))], []) { SystemOnly = true };
        var model = new AppModel("m", "M", [new FeatureDef("catalogue", "Catalogue", [entity]) { Commands = [command] }], new DataSourceDef("default", "postgresql", null));
        var pipeline = new SavePipeline(db.Provider, model);
        using (var tx = db.Provider.BeginWriteTransaction(connection, TimeSpan.FromSeconds(5)))
        {
            var root = new SaveScope(connection, tx, Caller.Unrestricted, pipeline, "commit");
            var created = pipeline.Create(root, entity, JsonSerializer.SerializeToElement(new { name = "Original" }));
            Assert.True(created.IsOk);
            var id = created.Id!.AsInt64();
            var input = JsonSerializer.SerializeToElement(new { value = "Changed" });
            var denied = pipeline.Run(root, command, id, input);
            Assert.False(denied.IsOk);
            Assert.Equal("forbidden", Assert.Single(denied.Errors).Code);
            Assert.Equal("Original", connection.QuerySingle<string>("SELECT name FROM catalogue_product", transaction: tx));
            var trusted = root.AsTrustedPlatform(requestId: 7);
            Assert.False(pipeline.Run(trusted, command, id, JsonSerializer.SerializeToElement(new { })).IsOk);
            Assert.True(pipeline.Run(trusted, command, id, input).IsOk);
            Assert.False(pipeline.Run(trusted, command, id, input).IsOk); // availability still checked
            Assert.Equal("Changed", connection.QuerySingle<string>("SELECT name FROM catalogue_product", transaction: tx));
            tx.Rollback(); // nested writes did not commit independently
        }
        Assert.Equal(0, connection.QuerySingle<int>("SELECT count(*) FROM catalogue_product"));
    }
}
