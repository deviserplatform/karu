using System.Data.Common;
using System.Globalization;
using Dapper;
using Karu.Data.Approvals;
using Karu.Data.Dialect;
using Karu.Data.Platform;
using Karu.Data.Records;
using Karu.Metamodel;
using Karu.Tests;

namespace Karu.Data.PostgreSql.Tests;

/// <summary>Group 10: code-built Catalogue.Product (ids 1..N, all Draft) with approval Review (steps given by the test, role
/// Manager, escalation role Admin), optional <c>escalated</c> notification rules, users Manager/manager (Manager) signed in, Admin
/// (configured; signed in unless told otherwise), a test clock at 2026-11-13T09:00Z, a counting delivery signal and the escalation
/// service. The PostgreSQL project holds the same fixture (only the DDL, data source and failure trigger differ).</summary>
internal sealed class ApprovalEscalationRunFixture : IDisposable, IApproverDirectory
{
    public static readonly DateTime Start0 = new(2026, 11, 13, 9, 0, 0, DateTimeKind.Utc);
    private readonly ApprovalRepositoryFixture db = new();
    public TestClock Clock { get; } = new(Start0);
    public IDialectProvider Provider => db.Provider;
    public AppModel Model { get; }
    public EntityDef Product { get; }
    public ApprovalDef Definition { get; }
    public ApprovalRuntimeContext Runtime { get; }
    public CountingSignal Signal { get; }
    public ApprovalEscalationService Service { get; }
    public ApprovalDecisionService Decisions { get; }
    public ApprovalRepository Repository { get; }
    public ApprovalAuditWriter Audit { get; }
    public PlatformUserStore Users { get; }
    public PlatformUser Manager { get; }
    public PlatformUser Manager2 { get; }
    public PlatformUser? Admin { get; }
    public List<string> Warnings { get; } = [];
    public Dictionary<string, ApproverIdentity> Configured { get; } = new(StringComparer.Ordinal);

    /// <param name="rule">null: no notification rule; "approvers": escalated rule to the added approvers; "managers": escalated
    /// rule to role Manager.</param>
    public ApprovalEscalationRunFixture(ApprovalStepDef[] steps, int products = 2, string? rule = null, bool adminSignedIn = true)
    {
        (Model, Product, Definition) = Build(steps, rule);
        using (var connection = Open())
            connection.Execute("CREATE TABLE catalogue_product (id BIGSERIAL PRIMARY KEY, status TEXT, name TEXT, owner TEXT, deleted_at TIMESTAMPTZ); " +
                string.Join(' ', Enumerable.Range(1, products).Select(i => $"INSERT INTO catalogue_product(id,status,name) VALUES ({i},'Draft','Original{i}');")) +
                $" SELECT setval(pg_get_serial_sequence('catalogue_product','id'),{products})");
        new PlatformMigrationRunner(Provider.PlatformMigrations).Initialize((c, t) => new PlatformRegistrySynchronizer(Provider).Synchronize(Model, c, t));
        Users = new(Provider);
        Manager = Users.Find("dev:Manager")!;
        Manager2 = Users.Find("dev:manager")!;
        Configure("dev:Manager", "Manager", "Reader");
        Configure("dev:manager", "Manager", "Reader");
        Configure("dev:Admin", "Admin", "Reader");
        if (adminSignedIn) Admin = Users.Upsert("dev:Admin", "Admin", null);
        Signal = new CountingSignal(CommittedNotifications);
        Runtime = new(Users, this, "escalation-commit", name => "dev:" + name, signal: Signal);
        Repository = new(Provider);
        Audit = new(Provider);
        Decisions = new(Provider, Model, Runtime, null, Clock);
        Service = ServiceFor("escalation-commit");
    }

    public static ApprovalStepDef Step(string name, ApprovalRuleDef rule, bool escalate = true) =>
        new(name, rule, new ApprovalApproverDef(ApprovalApproverKind.Role, "Manager"), null,
            escalate ? new ApprovalEscalationDef(TimeSpan.FromDays(2), "P2D", "Admin") : null);

    private static (AppModel, EntityDef, ApprovalDef) Build(ApprovalStepDef[] steps, string? rule)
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
        NotificationDef[] rules = rule switch
        {
            null => [],
            "approvers" => [new("Overdue", "catalogue", new(NotificationTriggerKind.Approval, definition.QualifiedName, ApprovalNotificationEvent.Escalated, steps[0].Name),
                new(NotificationRecipientKind.Approvers), new Label("catalogue.notifications.overdue", "{name} is overdue for approval"), ["name"])],
            "managers" => [new("OverdueManagers", "catalogue", new(NotificationTriggerKind.Approval, definition.QualifiedName, ApprovalNotificationEvent.Escalated),
                new(NotificationRecipientKind.Role, "Manager"), new Label("catalogue.notifications.overdueManagers", "{name} is overdue"), ["name"])],
            _ => throw new ArgumentException("Unknown rule " + rule)
        };
        var model = new AppModel("escalation", "Escalation", [new FeatureDef("catalogue", "Catalogue", [product])
        {
            Approvals = [definition], Commands = [finish, reject], Notifications = rules
        }], new DataSourceDef("default", "postgresql", null)) { Roles = ["Manager", "Admin", "Reader"] };
        return (model, product, definition);
    }

    public ApprovalEscalationService ServiceFor(string commit)
    {
        var runtime = commit == "escalation-commit" && Runtime is not null ? Runtime : new ApprovalRuntimeContext(Users, this, commit, name => "dev:" + name, signal: Signal);
        return new(Provider, Model, runtime, null, Clock, Warnings.Add);
    }

    public DbConnection Open() => db.Open();
    public void Configure(string subject, params string[] roles) => Configured[subject] = new(subject, subject, roles);
    public ApproverIdentity? Find(string subject) => Configured.GetValueOrDefault(subject);
    public IReadOnlyList<ApproverIdentity> ForRole(string role) => Configured.Values.Where(u => u.Roles.Contains(role, StringComparer.Ordinal)).ToArray();
    public bool HasRole(string subject, string role) => Find(subject)?.Roles.Contains(role, StringComparer.Ordinal) == true;
    public Caller CallerFor(string name) => new(name, new HashSet<string>(["Manager", "Reader", "Admin", "System"], StringComparer.Ordinal));

    /// <summary>A user who signs in now with the given roles.</summary>
    public PlatformUser SignIn(string name, params string[] roles)
    {
        Configure("dev:" + name, roles);
        return Users.Upsert("dev:" + name, name, null);
    }

    /// <summary>Activates the approval of product <paramref name="recordId"/> as Manager, on the test clock.</summary>
    public long Start(long recordId = 1)
    {
        using var connection = Open();
        using var tx = Provider.BeginWriteTransaction(connection, ApprovalRuntimeContext.GateTimeout);
        var pipeline = new SavePipeline(Provider, Model, null, Clock);
        var scope = Runtime.Scope(connection, tx, CallerFor("Manager"), pipeline);
        var requestId = new ApprovalEngine(Repository, Audit).Activate(scope, Definition, Product, recordId, ApprovalDecisionService.Complete);
        tx.Commit();
        return requestId;
    }

    public ApprovalRequest Request(long id) { using var c = Open(); using var t = c.BeginTransaction(); return Repository.GetRequest(c, t, id)!; }
    public ApprovalStep[] Steps(long id) { using var c = Open(); using var t = c.BeginTransaction(); return Repository.Steps(c, t, id).ToArray(); }
    public ApprovalAssignment[] Assignments(long stepId) { using var c = Open(); using var t = c.BeginTransaction(); return Repository.Assignments(c, t, stepId).ToArray(); }
    public ApprovalAuditRecord[] AuditRows(long id) { using var c = Open(); using var t = c.BeginTransaction(); return Audit.ReadForRequest(c, t, id).ToArray(); }
    public int EscalatedAudits(long id) => AuditRows(id).Count(r => r.Entry.Action == ApprovalAuditWriter.Escalated);
    public string ProductStatus(long id = 1) { using var c = Open(); return c.QuerySingle<string>($"SELECT status FROM catalogue_product WHERE id={id}"); }

    public ApprovalAssignment[] EscalationAssignments(long stepId) => Assignments(stepId).Where(a => a.Source == "Escalation").ToArray();

    public void Cancel(long requestId, bool steps)
    {
        using var c = Open(); using var t = c.BeginTransaction();
        Assert.True(Repository.TransitionRequest(c, t, requestId, "Pending", "Cancelled", Clock.UtcNow));
        if (steps) Repository.CancelSteps(c, t, requestId, Clock.UtcNow);
        t.Commit();
    }

    public List<(string Definition, string Recipient, string Text)> Notifications()
    {
        using var c = Open();
        return c.Query<(string Definition, string Recipient, string Text)>(
            "SELECT d.qualified_name AS Definition, u.subject AS Recipient, n.message_text AS Text FROM karu_notification n " +
            "JOIN karu_notification_definition d ON d.id = n.definition_id JOIN karu_user u ON u.id = n.recipient_id ORDER BY n.id")
            .Select(r => (r.Definition, r.Recipient.Replace("dev:", ""), r.Text)).ToList();
    }

    public long CommittedNotifications() => Count("karu_notification");

    public long Count(string table)
    {
        using var c = Open();
        return Convert.ToInt64(c.ExecuteScalar($"SELECT COUNT(*) FROM {table}"), CultureInfo.InvariantCulture);
    }

    /// <summary>Makes inserts into karu_notification fail in the database for <paramref name="recordId"/> only.</summary>
    public void InstallInsertFailure(long recordId)
    {
        using var c = Open();
        c.Execute($"CREATE FUNCTION fail_notification_fn() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN IF NEW.record_key = '{recordId}' THEN RAISE EXCEPTION 'private injected notification'; END IF; RETURN NEW; END; $$; " +
            "CREATE TRIGGER fail_notification BEFORE INSERT ON karu_notification FOR EACH ROW EXECUTE FUNCTION fail_notification_fn();");
    }

    public void RemoveInsertFailure()
    {
        using var c = Open();
        c.Execute("DROP TRIGGER IF EXISTS fail_notification ON karu_notification; DROP FUNCTION IF EXISTS fail_notification_fn();");
    }

    public void Dispose() => db.Dispose();
}
