using Dapper;
using System.Data.Common;
using Karu.Data.Approvals;
using Karu.Data.Dialect;
using Karu.Data.Platform;
using Karu.Data.Records;
using Karu.Metamodel;
using Karu.Tests;

namespace Karu.Data.PostgreSql.Tests;

/// <summary>Code-built Catalogue.Product with a one- or multi-step Review approval (steps given by the test), a test clock,
/// users Manager and manager (role Manager) and Admin (role Admin, the escalation role). Escalation assignments are inserted
/// through the repository, as the escalation service (group 10) will.</summary>
internal sealed class ApprovalEscalationFixture : IDisposable, IApproverDirectory
{
    private const string DDL = "CREATE TABLE catalogue_product (id BIGSERIAL PRIMARY KEY, status TEXT, name TEXT, owner TEXT, deleted_at TIMESTAMPTZ); " +
        "INSERT INTO catalogue_product(id,status,name) VALUES (1,'Draft','Original'); SELECT setval(pg_get_serial_sequence('catalogue_product','id'),1)";
    public static readonly DateTime Start0 = new(2026, 11, 13, 9, 0, 0, DateTimeKind.Utc);
    private readonly ApprovalRepositoryFixture db = new();
    public TestClock Clock { get; } = new(Start0);
    public IDialectProvider Provider => db.Provider;
    public AppModel Model { get; }
    public EntityDef Product { get; }
    public ApprovalDef Definition { get; }
    public ApprovalRuntimeContext Runtime { get; }
    public ApprovalDecisionService Service { get; }
    public ApprovalRepository Repository { get; }
    public ApprovalAuditWriter Audit { get; }
    public PlatformUserStore Users { get; }
    public PlatformUser Manager { get; }
    public PlatformUser Manager2 { get; }
    public PlatformUser Admin { get; }
    public Dictionary<string, ApproverIdentity> Configured { get; } = new(StringComparer.Ordinal);

    public ApprovalEscalationFixture(params ApprovalStepDef[] steps)
    {
        (Model, Product, Definition) = BuildModel(steps);
        using (var connection = Open())
        {
            connection.Execute(DDL);
        }
        new PlatformMigrationRunner(Provider.PlatformMigrations).Initialize((c, t) => new PlatformRegistrySynchronizer(Provider).Synchronize(Model, c, t));
        Users = new(Provider);
        Manager = Users.Find("dev:Manager")!;
        Manager2 = Users.Find("dev:manager")!;
        Admin = Users.Upsert("dev:Admin", "Admin", null);
        Configure("dev:Manager", "Manager", "Reader");
        Configure("dev:manager", "Manager", "Reader");
        Configure("dev:Admin", "Admin", "Reader");
        Runtime = new(Users, this, "escalation-commit", name => "dev:" + name);
        Repository = new(Provider);
        Audit = new(Provider);
        Service = CreateService(Model);
    }

    public static ApprovalStepDef Step(string name, ApprovalRuleDef rule, string? escalateText = null, TimeSpan? after = null) =>
        new(name, rule, new ApprovalApproverDef(ApprovalApproverKind.Role, "Manager"), null,
            escalateText is null ? null : new ApprovalEscalationDef(after!.Value, escalateText, "Admin"));

    public static (AppModel Model, EntityDef Product, ApprovalDef Definition) BuildModel(ApprovalStepDef[] steps)
    {
        var fields = new FieldDef[]
        {
            new("status", FieldType.Enum, "status", Label.ForField("catalogue", "Product", "status"),
                enumValues: ["Draft", "Active"], readOnly: true, defaultValue: "Draft"),
            new("name", FieldType.String, "name", Label.ForField("catalogue", "Product", "name")),
            new("owner", FieldType.String, "owner", Label.ForField("catalogue", "Product", "owner"))
        };
        var product = new EntityDef("catalogue", "Product", fields)
        {
            Permissions = new(["Reader", "Admin"], ["Manager"], ["Manager"], ["Manager"]),
            StateMachines = [new("status", [new("Draft", ["Active"]), new("Active", [])])]
        };
        var finish = new CommandDef("Finish", "catalogue", product.QualifiedName, CommandKind.Custom,
            new("status", ["Draft"], "Active"), null, [], [new("owner", SetToken.User)], ["System"]) { SystemOnly = true };
        var reject = new CommandDef("Reject", "catalogue", product.QualifiedName, CommandKind.Custom, null, null,
            [], [new("owner", SetToken.User)], ["System"]) { SystemOnly = true };
        var definition = new ApprovalDef("Review", "catalogue", product.QualifiedName, "status", "Draft", steps,
            new("Catalogue.Finish", []), new("Catalogue.Reject", []));
        var model = new AppModel("escalation", "Escalation", [new FeatureDef("catalogue", "Catalogue", [product])
        {
            Approvals = [definition], Commands = [finish, reject]
        }], new DataSourceDef("default", "postgresql", null)) { Roles = ["Manager", "Admin", "Reader"] };
        return (model, product, definition);
    }

    public DbConnection Open() => db.Open();
    public void Configure(string subject, params string[] roles) => Configured[subject] = new(subject, subject, roles);
    public ApproverIdentity? Find(string subject) => Configured.GetValueOrDefault(subject);
    public IReadOnlyList<ApproverIdentity> ForRole(string role) => Configured.Values.Where(u => u.Roles.Contains(role, StringComparer.Ordinal)).ToArray();
    public bool HasRole(string subject, string role) => Find(subject)?.Roles.Contains(role, StringComparer.Ordinal) == true;
    public Caller CallerFor(string name) => new(name, new HashSet<string>(["Manager", "Reader", "Admin", "System"], StringComparer.Ordinal));
    public ApprovalDecisionService CreateService(AppModel model) => new(Provider, model, Runtime, null, Clock);

    /// <summary>Activates the approval of product 1 as Manager through the engine, with the pipeline on the test clock.</summary>
    public long Start()
    {
        using var connection = Open();
        using var tx = Provider.BeginWriteTransaction(connection, ApprovalRuntimeContext.GateTimeout);
        var pipeline = new SavePipeline(Provider, Model, null, Clock);
        var scope = Runtime.Scope(connection, tx, CallerFor("Manager"), pipeline);
        var requestId = new ApprovalEngine(Repository, Audit).Activate(scope, Definition, Product, 1, ApprovalDecisionService.Complete);
        tx.Commit();
        return requestId;
    }

    /// <summary>Adds an escalation assignment for <paramref name="user"/> on the Active step and marks it escalated.</summary>
    public long Escalate(long stepId, PlatformUser user)
    {
        using var c = Open(); using var t = c.BeginTransaction();
        var id = Repository.AddAssignment(c, t, stepId, user.Id, "Escalation");
        Assert.True(Repository.MarkEscalated(c, t, stepId, Clock.UtcNow));
        t.Commit();
        return id;
    }

    public ApprovalRequest Request(long id) { using var c = Open(); using var t = c.BeginTransaction(); return Repository.GetRequest(c, t, id)!; }
    public ApprovalStep[] Steps(long id) { using var c = Open(); using var t = c.BeginTransaction(); return Repository.Steps(c, t, id).ToArray(); }
    public ApprovalAssignment[] Assignments(long stepId) { using var c = Open(); using var t = c.BeginTransaction(); return Repository.Assignments(c, t, stepId).ToArray(); }
    public ApprovalAssignment AssignmentOf(long stepId, PlatformUser user, string source = "Approver") => Assignments(stepId).Single(a => a.ApproverId == user.Id && a.Source == source);
    public ApprovalAuditRecord[] AuditRows(long id) { using var c = Open(); using var t = c.BeginTransaction(); return Audit.ReadForRequest(c, t, id).ToArray(); }
    public string ProductStatus() { using var c = Open(); return c.QuerySingle<string>("SELECT status FROM catalogue_product WHERE id=1"); }

    public void Dispose() => db.Dispose();
}
