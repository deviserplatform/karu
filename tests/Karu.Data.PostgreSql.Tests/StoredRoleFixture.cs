using System.Data.Common;
using System.Globalization;
using System.Text.Json;
using Dapper;
using Karu.Data.Approvals;
using Karu.Data.Dialect;
using Karu.Data.Platform;
using Karu.Data.Records;
using Karu.Extensions.Sdk;
using Karu.Metamodel;
using Karu.Tests;

namespace Karu.Data.PostgreSql.Tests;

/// <summary>add-oidc-sign-in group 5: a code-built Catalogue.Product (ids 1..3, Draft) with approval Review (ManagerReview with
/// escalation role Admin after two days, optionally a second Manager step, or a resolver step), notification rules and the real
/// <see cref="PlatformUserDirectory"/> over users who sign in through <see cref="PlatformUserStore.SignIn"/> (no fake directory).
/// Only the Requester has signed in at the start. The PostgreSQL project holds the same fixture (only the DDL and data source differ).</summary>
internal sealed class StoredRoleFixture : IDisposable, IExtensionInvoker
{
    public static readonly DateTime Start0 = new(2026, 11, 13, 9, 0, 0, DateTimeKind.Utc);
    private readonly ApprovalRepositoryFixture db = new();
    public TestClock Clock { get; } = new(Start0);
    public IDialectProvider Provider => db.Provider;
    public AppModel Model { get; }
    public EntityDef Product { get; }
    public ApprovalDef Definition { get; }
    public PlatformUserStore Users { get; }
    public PlatformUserDirectory Directory { get; }
    public ApprovalRuntimeContext Runtime { get; }
    public ApprovalDecisionService Decisions { get; }
    public ApprovalPendingService Pending { get; }
    public ApprovalRecordService Records { get; }
    public ApprovalEscalationService Escalation { get; }
    public ApprovalRepository Repository { get; }
    public ApprovalAuditWriter Audit { get; }
    public List<string> Warnings { get; } = [];
    public List<string> ResolverSubjects { get; } = [];

    /// <param name="steps">"one": ManagerReview; "two": ManagerReview then SecondReview (both role Manager); "resolver": a resolver step.</param>
    public StoredRoleFixture(string steps = "one")
    {
        var fields = new FieldDef[]
        {
            new("status", FieldType.Enum, "status", Label.ForField("catalogue", "Product", "status"),
                enumValues: ["Draft", "Active"], readOnly: true, defaultValue: "Draft"),
            new("name", FieldType.String, "name", Label.ForField("catalogue", "Product", "name")),
            new("owner", FieldType.String, "owner", Label.ForField("catalogue", "Product", "owner"))
        };
        Product = new("catalogue", "Product", fields)
        {
            Permissions = new(["Reader", "Admin", "Manager"], ["Manager"], ["Manager"], ["Manager"]),
            StateMachines = [new("status", [new("Draft", ["Active"]), new("Active", [])])]
        };
        var finish = new CommandDef("Finish", "catalogue", Product.QualifiedName, CommandKind.Custom,
            new("status", ["Draft"], "Active"), null, [], [new("owner", SetToken.User)], ["System"]) { SystemOnly = true };
        var reject = new CommandDef("Reject", "catalogue", Product.QualifiedName, CommandKind.Custom, null, null,
            [], [new("owner", SetToken.User)], ["System"]) { SystemOnly = true };
        var resolver = new ContractDef("Pick", "catalogue", Karu.Metamodel.ContractKind.ApproverResolver, Product.QualifiedName, null, []);
        var first = steps == "resolver"
            ? new ApprovalApproverDef(ApprovalApproverKind.Resolver, resolver.QualifiedName, resolver)
            : new ApprovalApproverDef(ApprovalApproverKind.Role, "Manager");
        var stepDefs = new List<ApprovalStepDef>
        {
            new("ManagerReview", ApprovalRuleDef.Any, first, null, new ApprovalEscalationDef(TimeSpan.FromDays(2), "P2D", "Admin"))
        };
        if (steps == "two") stepDefs.Add(new("SecondReview", ApprovalRuleDef.Any, new ApprovalApproverDef(ApprovalApproverKind.Role, "Manager"), null));
        Definition = new("Review", "catalogue", Product.QualifiedName, "status", "Draft", stepDefs,
            new("Catalogue.Finish", []), new("Catalogue.Reject", []));
        NotificationDef Rule(string name, NotificationTriggerDef trigger, NotificationRecipientDef to, string text) =>
            new(name, "catalogue", trigger, to, new Label("catalogue.notifications." + char.ToLowerInvariant(name[0]) + name[1..], text), ["name"]);
        NotificationTriggerDef Requested() => new(NotificationTriggerKind.Approval, Definition.QualifiedName, ApprovalNotificationEvent.Requested);
        NotificationRecipientDef Role(string role) => new(NotificationRecipientKind.Role, role);
        NotificationDef[] rules =
        [
            Rule("RequestedSales", Requested(), Role("Sales"), "{name} awaits approval (sales)"),
            Rule("RequestedManagers", Requested(), Role("Manager"), "{name} awaits approval (managers)"),
            Rule("RequestedAuditors", Requested(), Role("Auditor"), "{name} awaits approval (auditors)"),
            Rule("Overdue", new(NotificationTriggerKind.Approval, Definition.QualifiedName, ApprovalNotificationEvent.Escalated, "ManagerReview"),
                new(NotificationRecipientKind.Approvers), "{name} is overdue for approval"),
        ];
        Model = new("storedroles", "Stored roles", [new FeatureDef("catalogue", "Catalogue", [Product])
        {
            Approvals = [Definition], Commands = [finish, reject], Contracts = [resolver], Notifications = rules
        }], new DataSourceDef("default", "postgresql", null)) { Roles = ["Manager", "Admin", "Reader", "Sales", "Auditor"] };
        using (var connection = Open())
            connection.Execute(/*DDL*/ "CREATE TABLE catalogue_product (id BIGSERIAL PRIMARY KEY, status TEXT, name TEXT, owner TEXT, deleted_at TIMESTAMPTZ); " +
                "INSERT INTO catalogue_product(id,status,name) VALUES (1,'Draft','Lamp'); INSERT INTO catalogue_product(id,status,name) VALUES (2,'Draft','Desk'); " +
                "INSERT INTO catalogue_product(id,status,name) VALUES (3,'Draft','Chair'); SELECT setval(pg_get_serial_sequence('catalogue_product','id'),3)");
        new PlatformMigrationRunner(Provider.PlatformMigrations).Initialize((c, t) => new PlatformRegistrySynchronizer(Provider).Synchronize(Model, c, t));
        Users = new(Provider);
        Directory = new(Provider, Users);
        Runtime = new(Users, Directory, "stored-role-commit", name => "dev:" + name);
        Repository = new(Provider);
        Audit = new(Provider);
        Decisions = new(Provider, Model, Runtime, this, Clock);
        Pending = new(Provider, Model, Runtime, Clock);
        Records = new(Provider, Model, Runtime, Clock);
        Escalation = new(Provider, Model, Runtime, null, Clock, Warnings.Add);
        SignIn("Requester", "Reader");
    }

    public DbConnection Open() => db.Open();

    /// <summary>Signs the user in now with exactly these stored roles (a later call replaces them), subject <c>dev:name</c>.</summary>
    public PlatformUser SignIn(string name, params string[] roles) => Users.SignIn("dev:" + name, name, null, roles);

    public Caller CallerFor(string name) => new(name, new HashSet<string>(["Manager", "Reader", "Admin", "System"], StringComparer.Ordinal));

    /// <summary>Activates the approval of a product as <paramref name="caller"/> (default the Requester), on the test clock.</summary>
    public long Start(long recordId = 1, Caller? caller = null)
    {
        using var connection = Open();
        using var tx = Provider.BeginWriteTransaction(connection, ApprovalRuntimeContext.GateTimeout);
        var pipeline = new SavePipeline(Provider, Model, this, Clock);
        var scope = Runtime.Scope(connection, tx, caller ?? CallerFor("Requester"), pipeline);
        var requestId = new ApprovalEngine(Repository, Audit).Activate(scope, Definition, Product, recordId, ApprovalDecisionService.Complete);
        tx.Commit();
        return requestId;
    }

    public ApprovalRequest Request(long id) { using var c = Open(); using var t = c.BeginTransaction(); return Repository.GetRequest(c, t, id)!; }
    public ApprovalStep[] Steps(long id) { using var c = Open(); using var t = c.BeginTransaction(); return Repository.Steps(c, t, id).OrderBy(s => s.StepNo).ToArray(); }
    public ApprovalAssignment[] Assignments(long stepId) { using var c = Open(); using var t = c.BeginTransaction(); return Repository.Assignments(c, t, stepId).ToArray(); }
    public ApprovalAssignment AssignmentOf(long stepId, PlatformUser user, string source = "Approver") =>
        Assignments(stepId).Single(a => a.ApproverId == user.Id && a.Source == source);
    public long Requests() => Count("karu_approval_request");
    public string ProductStatus(long id = 1) { using var c = Open(); return c.QuerySingle<string>($"SELECT status FROM catalogue_product WHERE id={id}"); }

    public List<(string Definition, string Recipient, string Text)> Notifications()
    {
        using var c = Open();
        return c.Query<(string Definition, string Recipient, string Text)>(
            "SELECT d.qualified_name AS Definition, u.subject AS Recipient, n.message_text AS Text FROM karu_notification n " +
            "JOIN karu_notification_definition d ON d.id = n.definition_id JOIN karu_user u ON u.id = n.recipient_id ORDER BY n.id")
            .Select(r => (r.Definition.Replace("Catalogue.", ""), r.Recipient.Replace("dev:", ""), r.Text)).ToList();
    }

    public long Count(string table)
    {
        using var c = Open();
        return Convert.ToInt64(c.ExecuteScalar($"SELECT COUNT(*) FROM {table}"), CultureInfo.InvariantCulture);
    }

    public Task<InvocationResult> InvokeAsync(string contract, JsonElement input, CancellationToken ct = default) =>
        contract == "Catalogue.Pick" ? Task.FromResult(InvocationResult.ForApprovers(contract, ResolverSubjects.ToArray()))
            : throw new InvalidOperationException("Unknown fixture contract " + contract);

    public void Dispose() => db.Dispose();
}
