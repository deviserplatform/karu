using System.Collections.Concurrent;
using System.Data.Common;
using System.Text.Json;
using Dapper;
using Karu.Data.Approvals;
using Karu.Data.Dialect;
using Karu.Data.Platform;
using Karu.Data.Records;
using Karu.Extensions.Sdk;
using Karu.Metamodel;

namespace Karu.Data.PostgreSql.Tests;

internal sealed class ApprovalDecisionFixture : IDisposable, IExtensionInvoker, IApproverDirectory
{
    private readonly ApprovalRepositoryFixture db = new();
    public IDialectProvider Provider => db.Provider;
    public AppModel Model { get; }
    public EntityDef Product { get; }
    public EntityDef Effect { get; }
    public ApprovalDef Definition { get; }
    public ApprovalRuntimeContext Runtime { get; }
    public ApprovalDecisionService Service { get; }
    public ApprovalRepository Repository { get; }
    public ApprovalAuditWriter Audit { get; }
    public PlatformUserStore Users { get; }
    public List<PlatformUser> SignedIn { get; } = [];
    public Dictionary<string, ApproverIdentity> Configured { get; } = new(StringComparer.Ordinal);
    public ConcurrentQueue<(string Contract, JsonElement Input)> Invocations { get; } = new();
    public ConcurrentQueue<(DbConnection Connection, DbTransaction Transaction)> Writes { get; } = new();
    public string Failure { get; set; } = "";
    public Action<DbConnection>? GateObserver { get; set; }
    public Action<DbConnection, DbTransaction>? WriteObserver { get; set; }
    public int StagedEffectsObserved { get; private set; }

    public ApprovalDecisionFixture(ApprovalRuleDef? rule = null, bool resolver = false, int maxReason = 2000,
        bool requiredReason = false, bool autoSkip = false, bool roles = true)
    {
        var fields = new FieldDef[]
        {
            new("status", FieldType.Enum, "status", Label.ForField("catalogue", "Product", "status"),
                enumValues: ["Draft", "Active"], readOnly: true, defaultValue: "Draft"),
            new("name", FieldType.String, "name", Label.ForField("catalogue", "Product", "name")),
            new("owner", FieldType.String, "owner", Label.ForField("catalogue", "Product", "owner")),
            new("score", FieldType.Int, "score", Label.ForField("catalogue", "Product", "score"), computed: "Catalogue.Score", stored: true)
        };
        Product = new("catalogue", "Product", fields)
        {
            Permissions = new(["Reader"], ["Manager"], ["Manager"], ["Manager"]),
            StateMachines = [new("status", [new("Draft", ["Active"]), new("Active", [])])]
        };
        Effect = new("catalogue", "Effect", [new("note", FieldType.String, "note", Label.ForField("catalogue", "Effect", "note"), required: true)]);
        var reason = new FieldDef("reason", FieldType.String, "reason", Label.ForField("catalogue", "Finish", "reason"), required: requiredReason, max: maxReason);
        var finish = new CommandDef("Finish", "catalogue", Product.QualifiedName, CommandKind.Custom,
            new("status", ["Draft"], "Active"), new CondCompare("name", CondOp.Ne, "blocked"),
            [reason], [new("name", SetToken.Input("reason")), new("owner", SetToken.User)], ["System"],
            "Catalogue.FinishHandler", ["Catalogue.Finished"]) { SystemOnly = true, Rules = ["Catalogue.Validate"] };
        var reject = new CommandDef("Reject", "catalogue", Product.QualifiedName, CommandKind.Custom, null, null,
            [reason], [new("name", SetToken.Input("reason")), new("owner", SetToken.User)], ["System"], "Catalogue.RejectHandler") { SystemOnly = true };
        var stamp = new CommandDef("Stamp", "catalogue", Product.QualifiedName, CommandKind.Custom, null, null,
            [], [new("owner", SetToken.User)], ["System"]) { SystemOnly = true };
        var resolverContract = new ContractDef("Pick", "catalogue", Karu.Metamodel.ContractKind.ApproverResolver, Product.QualifiedName, null, []);
        var source = resolver ? new ApprovalApproverDef(ApprovalApproverKind.Resolver, resolverContract.QualifiedName, resolverContract)
            : new ApprovalApproverDef(ApprovalApproverKind.Role, "Manager");
        Definition = new("Review", "catalogue", Product.QualifiedName, "status", "Draft",
            [new("Review", rule ?? ApprovalRuleDef.Any, source, autoSkip ? new CondCompare("name", CondOp.Eq, "never") : null)],
            new("Catalogue.Finish", [new("reason", new(ApprovalInputSourceKind.Comment))]),
            new("Catalogue.Reject", [new("reason", new(ApprovalInputSourceKind.Comment))]));
        Model = new("decisions", "Decisions", [new FeatureDef("catalogue", "Catalogue", [Product, Effect])
        {
            Approvals = [Definition], Commands = [finish, reject, stamp], Contracts = [resolverContract],
            Events = [new("Finished", "catalogue", [new("name", FieldType.String), new("owner", FieldType.String)])],
            Subscribers = [new("Catalogue.Finished", "Catalogue.Subscriber", "catalogue"), new("Catalogue.Finished", "Catalogue.After", "catalogue")]
        }], new DataSourceDef("default", "postgresql", null)) { Roles = roles ? ["Manager", "Reader"] : [] };
        using (var connection = Open())
        {
            connection.Execute("CREATE TABLE catalogue_product (id BIGSERIAL PRIMARY KEY, status TEXT, name TEXT, owner TEXT, score INTEGER, deleted_at TIMESTAMPTZ); " +
                "CREATE TABLE catalogue_effect (id BIGSERIAL PRIMARY KEY, note TEXT NOT NULL, deleted_at TIMESTAMPTZ); " +
                "INSERT INTO catalogue_product(id,status,name,score) VALUES (1,'Draft','Original',3); SELECT setval(pg_get_serial_sequence('catalogue_product','id'),1)");
        }
        new PlatformMigrationRunner(Provider.PlatformMigrations).Initialize((c, t) => new PlatformRegistrySynchronizer(Provider).Synchronize(Model, c, t));
        Users = new(Provider);
        foreach (var name in new[] { "Manager", "manager" })
        {
            var user = Users.Find("dev:" + name)!;
            SignedIn.Add(user);
            Configure(user.Subject, "Manager", "Reader");
        }
        Runtime = new(Users, this, "decision-commit", name => "dev:" + name);
        Repository = new(Provider);
        Audit = new(Provider);
        Service = CreateService();
    }

    public void ResetObservations() { Invocations.Clear(); Writes.Clear(); StagedEffectsObserved = 0; }
    public DbConnection Open() => db.Open();
    public void Configure(string subject, params string[] roles) => Configured[subject] = new(subject, subject, roles);
    public Action<string>? DirectoryObserver { get; set; }
    public ApproverIdentity? Find(string subject) { DirectoryObserver?.Invoke(subject); return Configured.GetValueOrDefault(subject); }
    public IReadOnlyList<ApproverIdentity> ForRole(string role) => Configured.Values.Where(u => u.Roles.Contains(role, StringComparer.Ordinal)).ToArray();
    public bool HasRole(string subject, string role) => Find(subject)?.Roles.Contains(role, StringComparer.Ordinal) == true;
    public Caller CallerFor(int index = 0) => new(SignedIn[index].DisplayName, new HashSet<string>(["Manager", "Reader", "System"], StringComparer.Ordinal));
    public ApprovalDecisionService CreateService(string? commit = null, AppModel? model = null) =>
        new(Provider, model ?? Model, commit is null ? Runtime : new(Users, this, commit, n => "dev:" + n), this)
        {
            BeforeGate = connection => GateObserver?.Invoke(connection),
            BeforeWrite = (connection, transaction) => { Writes.Enqueue((connection, transaction)); WriteObserver?.Invoke(connection, transaction); }
        };

    public long Start()
    {
        using var connection = Open();
        using var tx = Provider.BeginWriteTransaction(connection, ApprovalRuntimeContext.GateTimeout);
        var pipeline = new SavePipeline(Provider, Model, this);
        pipeline.BeforeWrite = (c, t) => { Writes.Enqueue((c, t)); WriteObserver?.Invoke(c, t); };
        var scope = Runtime.Scope(connection, tx, CallerFor(), pipeline);
        var requestId = new ApprovalEngine(Repository, Audit).Activate(scope, Definition, Product, 1, ApprovalDecisionService.Complete);
        tx.Commit();
        return requestId;
    }

    public ApprovalRequest Request(long id)
    {
        using var c = Open(); using var t = c.BeginTransaction();
        return Repository.GetRequest(c, t, id)!;
    }
    public ApprovalAssignment[] Assignments(long id)
    {
        using var c = Open(); using var t = c.BeginTransaction();
        var step = Repository.Steps(c, t, id).Single();
        return Repository.Assignments(c, t, step.Id).ToArray();
    }
    public ApprovalAuditRecord[] AuditRows(long id)
    {
        using var c = Open(); using var t = c.BeginTransaction();
        return Audit.ReadForRequest(c, t, id).ToArray();
    }

    public (string Status, string? Name, string? Owner, long Score, int Effects) Business()
    {
        using var c = Open();
        var row = c.QuerySingle("SELECT status,name,owner,score FROM catalogue_product WHERE id=1");
        return ((string)row.status, (string?)row.name, (string?)row.owner, Convert.ToInt64(row.score), c.ExecuteScalar<int>("SELECT count(*) FROM catalogue_effect"));
    }

    public WriteOutcome BaselineFinish(string comment)
    {
        using var c = Open(); using var t = Provider.BeginWriteTransaction(c, ApprovalRuntimeContext.GateTimeout);
        var pipeline = new SavePipeline(Provider, Model, this);
        pipeline.BeforeWrite = (connection, transaction) => { Writes.Enqueue((connection, transaction)); WriteObserver?.Invoke(connection, transaction); };
        var scope = Runtime.Scope(c, t, CallerFor(1), pipeline).AsTrustedPlatform(); // Ordinary trusted core, no approval correlation.
        var result = pipeline.Run(scope, Model.Commands.Single(command => command.Name == "Finish"), 1, JsonSerializer.SerializeToElement(new { reason = comment }));
        t.Rollback();
        return result;
    }

    public void InstallStorageFailure(string kind)
    {
        using var c = Open();
        c.Execute(kind == "audit"
            ? "CREATE FUNCTION fail_approval_audit_fn() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN IF NEW.action='Completed' THEN RAISE EXCEPTION 'private injected audit'; END IF; RETURN NEW; END; $$; CREATE TRIGGER fail_approval_audit BEFORE INSERT ON karu_approval_audit FOR EACH ROW EXECUTE FUNCTION fail_approval_audit_fn();"
            : "CREATE FUNCTION fail_effect_write_fn() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN RAISE EXCEPTION 'private injected storage'; END; $$; CREATE TRIGGER fail_effect_write BEFORE INSERT ON catalogue_effect FOR EACH ROW EXECUTE FUNCTION fail_effect_write_fn();");
    }
    public void RemoveStorageFailure()
    {
        using var c = Open();
        c.Execute("DROP TRIGGER IF EXISTS fail_approval_audit ON karu_approval_audit; DROP FUNCTION IF EXISTS fail_approval_audit_fn(); DROP TRIGGER IF EXISTS fail_effect_write ON catalogue_effect; DROP FUNCTION IF EXISTS fail_effect_write_fn();");
    }

    public Task<InvocationResult> InvokeAsync(string contract, JsonElement input, CancellationToken ct = default)
    {
        Invocations.Enqueue((contract, input.Clone()));
        InvocationResult result;
        switch (contract)
        {
            case "Catalogue.Pick": result = InvocationResult.ForApprovers(contract, SignedIn.Select(u => u.Subject).ToArray()); break;
            case "Catalogue.Score":
                result = Failure == "calculation" ? InvocationResult.ForFailure(contract, Karu.Extensions.Sdk.ContractKind.Calculation, "private calculation cause")
                    : InvocationResult.ForValue(contract, JsonSerializer.SerializeToElement(42)); break;
            case "Catalogue.Validate":
                result = InvocationResult.ForOutcome(contract, Failure == "rule" ? [new("name", "rule refused")] : []); break;
            case "Catalogue.FinishHandler":
            case "Catalogue.RejectHandler":
                result = Failure == "handlerException" ? InvocationResult.ForFailure(contract, Karu.Extensions.Sdk.ContractKind.CommandHandler, "private handler cause")
                    : InvocationResult.ForHandler(contract, Failure == "handler" ? [new("name", "handler refused")] : [], []); break;
            case "Catalogue.Subscriber":
                result = InvocationResult.ForSubscriber(contract, null, [new WriteRequest.Create(Effect.QualifiedName,
                    [new("note", JsonSerializer.SerializeToElement(input.GetProperty("fields").GetProperty("owner").GetString()))]),
                    new WriteRequest.Run("Catalogue.Stamp", 1, [])]); break;
            case "Catalogue.After":
                if (!Writes.IsEmpty)
                {
                    var current = Writes.Last();
                    StagedEffectsObserved = current.Connection.ExecuteScalar<int>("SELECT count(*) FROM catalogue_effect", transaction: current.Transaction);
                }
                result = Failure == "subscriberException" ? InvocationResult.ForFailure(contract, Karu.Extensions.Sdk.ContractKind.EventHandler, "private subscriber cause")
                    : InvocationResult.ForSubscriber(contract, Failure == "subscriber" ? "subscriber refused" : null, []); break;
            default: throw new InvalidOperationException("Unknown fixture contract " + contract);
        }
        return Task.FromResult(result);
    }

    public void Dispose() => db.Dispose();
}
