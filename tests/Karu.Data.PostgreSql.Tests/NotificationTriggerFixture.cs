using System.Data.Common;
using System.Globalization;
using System.Text.Json;
using Dapper;
using Karu.Data.Approvals;
using Karu.Data.Commands;
using Karu.Data.Dialect;
using Karu.Data.Notifications;
using Karu.Data.Platform;
using Karu.Data.Records;
using Karu.Data.Schema;
using Karu.Extensions.Sdk;
using Karu.Metamodel;

namespace Karu.Data.PostgreSql.Tests;

/// <summary>A notification row as the tests read it: definition, recipient subject, linked record, key and rendered text.</summary>
internal sealed record SeenNotification(long Id, string Definition, string Recipient, string? Entity, long? RecordId, string Key, string Text);

/// <summary>Counts wake-ups; each wake also runs a probe on a fresh connection, so a test sees what was committed by then.</summary>
internal sealed class CountingSignal(Func<long> probe) : INotificationSignal
{
    public List<long> Probes { get; } = [];
    public int Wakes => Probes.Count;
    public void Wake() => Probes.Add(probe());
}

/// <summary>
/// add-notifications group 7: a code-built catalogue (Product with a two-step approval Review, an event with and without
/// subscribers, a refusing subscriber, a nested event, a delete event) with notification rules of every trigger kind, over a
/// migrated platform database whose registries were synchronized. Users mgr1 and mgr2 (Manager), fin1 (Finance) and sales1
/// (Sales) are persisted ("signed in"); ghost (Sales) is configured but never persisted. The SQLite project holds the same
/// fixture (keep the two in step; only the data source name and the failure trigger differ).
/// </summary>
internal sealed class NotificationTriggerFixture : IDisposable, IExtensionInvoker, IApproverDirectory
{
    private readonly ApprovalRepositoryFixture db = new();
    public IDialectProvider Provider => db.Provider;
    public AppModel Model { get; }
    public EntityDef Product { get; }
    public ApprovalDef Definition { get; }
    public ApprovalRuntimeContext Runtime { get; }
    public CountingSignal Signal { get; }
    public RecordService Records { get; }
    public CommandService Commands { get; }
    public ApprovalDecisionService Decisions { get; }
    public ApprovalRepository Repository { get; }
    public PlatformUserStore Users { get; }
    public Dictionary<string, PlatformUser> SignedIn { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, ApproverIdentity> Configured { get; } = new(StringComparer.Ordinal);
    public List<string> Invocations { get; } = [];

    public const string Binding = "postgresql";

    public NotificationTriggerFixture(bool finance = true, bool skipAll = false, bool withRuntime = true)
    {
        FieldDef F(string name, FieldType type, bool required = false, IReadOnlyList<string>? values = null, bool readOnly = false, string? defaultValue = null) =>
            new(name, type, Naming.Column(name), Label.ForField("catalogue", "Product", name), required: required, enumValues: values,
                readOnly: readOnly, defaultValue: defaultValue, precision: 12, scale: 2);
        Product = new("catalogue", "Product",
        [
            F("sku", FieldType.String, required: true), F("name", FieldType.String), F("price", FieldType.Decimal),
            F("status", FieldType.Enum, required: true, values: ["Draft", "Active"], readOnly: true, defaultValue: "Draft"),
        ])
        {
            Permissions = new(["Manager", "Finance", "Sales"], ["Manager"], ["Manager"], ["Manager"]),
            StateMachines = [new("status", [new("Draft", ["Active"]), new("Active", [])])],
        };

        CommandDef Custom(string name, IReadOnlyList<string> emits, IReadOnlyList<FieldDef>? input = null,
            IReadOnlyList<SetDef>? sets = null, IReadOnlyList<string>? roles = null, TransitionDef? transition = null) =>
            new(name, "catalogue", Product.QualifiedName, CommandKind.Custom, transition, null, input ?? [], sets ?? [], roles ?? ["Manager"],
                emits: emits.Select(e => "Catalogue." + e).ToList());
        var priceInput = new FieldDef("price", FieldType.Decimal, "price", Label.ForField("catalogue", "Reprice", "price"), required: true, precision: 12, scale: 2);
        var reason = new FieldDef("reason", FieldType.String, "reason", Label.ForField("catalogue", "Finish", "reason"), max: 2000);
        var commands = new List<CommandDef>
        {
            Custom("Reprice", ["Repriced"], [priceInput], [new("price", SetToken.Input("price"))]),
            Custom("RepriceThenRefuse", ["Repriced", "Refused"], [priceInput], [new("price", SetToken.Input("price"))]),
            Custom("Ping", ["Quiet"], null, [new("name", SetToken.User)]),
            Custom("Refuse", ["Refused"], null, [new("name", SetToken.User)]),
            Custom("Stamp", ["Stamped"], null, [new("name", SetToken.User)], ["System"]) with { SystemOnly = true },
            Custom("Finish", [], [reason], [new("name", SetToken.Input("reason"))], ["System"], new("status", ["Draft"], "Active")) with { SystemOnly = true },
            Custom("Reject", [], [reason], [new("name", SetToken.Input("reason"))], ["System"]) with { SystemOnly = true },
            new("CreateProduct", "catalogue", Product.QualifiedName, CommandKind.Create, null, null, [], [], [], emits: ["Catalogue.Checked"]),
            new("DeleteProduct", "catalogue", Product.QualifiedName, CommandKind.Delete, null, null, [], [], [], emits: ["Catalogue.Removed"]),
        };
        Definition = new("Review", "catalogue", Product.QualifiedName, "status", "Draft",
        [
            new("ManagerReview", ApprovalRuleDef.Any, new(ApprovalApproverKind.Role, "Manager"), skipAll ? Never() : null),
            new("FinanceReview", ApprovalRuleDef.Any, new(ApprovalApproverKind.Role, "Finance"), skipAll ? Never() : null),
        ],
        new("Catalogue.Finish", [new("reason", new(ApprovalInputSourceKind.Comment))]),
        new("Catalogue.Reject", [new("reason", new(ApprovalInputSourceKind.Comment))]));

        EventDef Event(string name, params (string Name, FieldType Type)[] fields) =>
            new(name, "catalogue", fields.Select(f => new EventFieldDef(f.Name, f.Type)).ToList());
        var events = new[]
        {
            Event("Repriced", ("sku", FieldType.String), ("price", FieldType.Decimal)), Event("Quiet", ("sku", FieldType.String)),
            Event("Refused", ("sku", FieldType.String)), Event("Stamped", ("sku", FieldType.String)),
            Event("Checked", ("sku", FieldType.String)),
            Event("Removed", ("sku", FieldType.String), ("name", FieldType.String), ("price", FieldType.Decimal)),
        };

        NotificationDef Rule(string name, NotificationTriggerDef trigger, NotificationRecipientDef to, string text, params string[] placeholders) =>
            new(name, "catalogue", trigger, to, new Label("catalogue.notifications." + char.ToLowerInvariant(name[0]) + name[1..], text), placeholders);
        NotificationTriggerDef OnEvent(string name) => new(NotificationTriggerKind.Event, "Catalogue." + name);
        NotificationTriggerDef OnApproval(ApprovalNotificationEvent e, string? step = null) => new(NotificationTriggerKind.Approval, Definition.QualifiedName, e, step);
        NotificationRecipientDef Role(string role) => new(NotificationRecipientKind.Role, role);
        var approvers = new NotificationRecipientDef(NotificationRecipientKind.Approvers);
        var requester = new NotificationRecipientDef(NotificationRecipientKind.Requester);
        var rules = new[]
        {
            // Event rules, in model order: the two Repriced rules follow the subscriber's nested Stamped rule.
            Rule("RepricedSales", OnEvent("Repriced"), Role("Sales"), "Product {sku} repriced to {price}", "sku", "price"),
            Rule("RepricedManagers", OnEvent("Repriced"), Role("Manager"), "Product {sku} repriced to {price}", "sku", "price"),
            Rule("QuietSales", OnEvent("Quiet"), Role("Sales"), "Quiet {sku}", "sku"),
            Rule("RefusedSales", OnEvent("Refused"), Role("Sales"), "Refused {sku}", "sku"),
            Rule("StampedSales", OnEvent("Stamped"), Role("Sales"), "Stamped {sku}", "sku"),
            Rule("CheckedFinance", OnEvent("Checked"), Role("Finance"), "Checked {sku}", "sku"),
            Rule("RemovedManagers", OnEvent("Removed"), Role("Manager"), "Removed {sku} ({name}) at {price}", "sku", "name", "price"),
            // Approval rules.
            Rule("AwaitsAny", OnApproval(ApprovalNotificationEvent.Requested), approvers, "Product {sku} awaits your approval", "sku"),
            Rule("AwaitsManager", OnApproval(ApprovalNotificationEvent.Requested, "ManagerReview"), approvers, "Manager step of {sku}", "sku"),
            Rule("AwaitsFinance", OnApproval(ApprovalNotificationEvent.Requested, "FinanceReview"), approvers, "Finance step of {sku}", "sku"),
            Rule("DecidedAny", OnApproval(ApprovalNotificationEvent.Decided), requester, "Decision on {sku}", "sku"),
            Rule("DecidedFinance", OnApproval(ApprovalNotificationEvent.Decided, "FinanceReview"), Role("Sales"), "Finance decided {sku}", "sku"),
            Rule("Done", OnApproval(ApprovalNotificationEvent.Completed), requester, "Product {sku} is {status}", "sku", "status"),
        };
        Model = new("notifications", "Notifications", [new FeatureDef("catalogue", "Catalogue", [Product])
        {
            Approvals = [Definition], Commands = commands, Events = events, Notifications = rules,
            Subscribers =
            [
                new("Catalogue.Repriced", "Catalogue.Notice", "catalogue"), new("Catalogue.Refused", "Catalogue.Refuser", "catalogue"),
                new("Catalogue.Checked", "Catalogue.CheckSku", "catalogue"),
            ],
        }], new DataSourceDef("default", Binding, null)) { Roles = ["Manager", "Finance", "Sales"] };

        using (var c = Open())
            TestSupport.Exec(c, string.Join("\n", SchemaOperation.ForNewEntity(Product).Select(Provider.Ddl.Render)));
        Seed("NT-1", "Lamp", 100.00m);
        new PlatformMigrationRunner(Provider.PlatformMigrations).Initialize((c, t) => new PlatformRegistrySynchronizer(Provider).Synchronize(Model, c, t));

        Users = new(Provider);
        SignedIn["mgr1"] = SignIn("mgr1", "Manager");
        SignedIn["mgr2"] = SignIn("mgr2", "Manager");
        SignedIn["sales1"] = SignIn("sales1", "Sales");
        if (finance) SignedIn["fin1"] = SignIn("fin1", "Finance");
        Configure("dev:ghost", "Sales"); // configured, never signed in: no persisted user

        Signal = new CountingSignal(CommittedNotifications);
        Runtime = new(Users, this, "notification-commit", name => "dev:" + name, signal: Signal);
        Repository = new(Provider);
        Records = new(Provider, Model, this, withRuntime ? Runtime : null);
        Commands = new(Provider, Model, null, this, withRuntime ? Runtime : null);
        Decisions = new(Provider, Model, Runtime, this);
    }

    private static ConditionDef Never() => new CondCompare("sku", CondOp.Eq, "never");

    private PlatformUser SignIn(string name, string role)
    {
        var user = new PlatformUserStore(Provider).Upsert("dev:" + name, name, null);
        Configure(user.Subject, role);
        return user;
    }

    public void Configure(string subject, params string[] roles) => Configured[subject] = new(subject, subject, roles);
    public ApproverIdentity? Find(string subject) => Configured.GetValueOrDefault(subject);
    public IReadOnlyList<ApproverIdentity> ForRole(string role) => Configured.Values.Where(u => u.Roles.Contains(role, StringComparer.Ordinal)).ToArray();
    public bool HasRole(string subject, string role) => Find(subject)?.Roles.Contains(role, StringComparer.Ordinal) == true;

    public DbConnection Open() => db.Open();

    public Caller CallerFor(string name)
    {
        var roles = Configured["dev:" + name].Roles;
        return new(name, new HashSet<string>(roles, StringComparer.Ordinal));
    }

    public CommandDef Command(string name) => Model.Commands.Single(c => c.Name == name);

    public long Seed(string sku, string name, decimal price)
    {
        var stored = new Dictionary<string, object?>
        {
            ["sku"] = sku, ["name"] = name, ["price"] = Provider.Values.ToDb(Product.Field("price")!, price),
            ["status"] = "Draft",
        };
        var insert = Provider.Writes.Insert(Product, stored);
        using var c = Open();
        return Convert.ToInt64(c.ExecuteScalar(insert.Sql, new DynamicParameters(insert.Parameters)), CultureInfo.InvariantCulture);
    }

    public CommandResult Run(string command, long id, string input = "{}", string by = "mgr1", CommandService? service = null) =>
        (service ?? Commands).Run(Command(command), id, JsonDocument.Parse(input).RootElement.Clone(), CallerFor(by));

    public CreateResult Create(string sku, string by = "mgr1", RecordService? service = null) =>
        (service ?? Records).Create(Product, JsonDocument.Parse($$"""{"sku":"{{sku}}","name":"New","price":10.5}""").RootElement.Clone(), CallerFor(by));

    public long CreateOk(string sku, string by = "mgr1")
    {
        var created = Create(sku, by);
        Assert.True(created.IsValid, $"create {sku}: {string.Join(" | ", created.Errors.Select(e => e.Message))}");
        return Convert.ToInt64(created.Record!["id"], CultureInfo.InvariantCulture);
    }

    public long Request(long recordId)
    {
        using var c = Open(); using var t = c.BeginTransaction();
        return Repository.Requests(c, t, recordId: recordId).Single().Id;
    }

    public long PendingAssignment(long requestId, string user)
    {
        using var c = Open(); using var t = c.BeginTransaction();
        return Repository.Steps(c, t, requestId).SelectMany(s => Repository.Assignments(c, t, s.Id))
            .Single(a => a.ApproverId == SignedIn[user].Id && a.Status == "Pending").Id;
    }

    public int PendingAssignments(long requestId)
    {
        using var c = Open(); using var t = c.BeginTransaction();
        return Repository.Steps(c, t, requestId).SelectMany(s => Repository.Assignments(c, t, s.Id)).Count(a => a.Status == "Pending");
    }

    public ApprovalDecisionResult Decide(long requestId, string user, string decision = "Approved", string comment = "ok") =>
        Decisions.Decide(PendingAssignment(requestId, user), decision, comment, CallerFor(user));

    public List<SeenNotification> Notifications()
    {
        using var c = Open();
        return c.Query<(long Id, string Definition, string Recipient, string? Entity, long? RecordId, string Key, string Text)>(
            "SELECT n.id, d.qualified_name AS Definition, u.subject AS Recipient, e.qualified_name AS Entity, n.record_key AS RecordId, " +
            "n.message_key AS Key, n.message_text AS Text FROM karu_notification n " +
            "JOIN karu_notification_definition d ON d.id = n.definition_id JOIN karu_user u ON u.id = n.recipient_id " +
            "LEFT JOIN karu_entity_type e ON e.id = n.entity_type_id ORDER BY n.id")
            .Select(r => new SeenNotification(r.Id, r.Definition, r.Recipient.Replace("dev:", ""), r.Entity, r.RecordId, r.Key, r.Text)).ToList();
    }

    /// <summary>"Definition → recipient: text" per notification, in id order.</summary>
    public List<string> Lines() => Notifications().Select(n => $"{n.Definition.Replace("Catalogue.", "")} → {n.Recipient}: {n.Text}").ToList();

    public long CommittedNotifications()
    {
        using var c = Open();
        return Convert.ToInt64(c.ExecuteScalar("SELECT COUNT(*) FROM karu_notification"), CultureInfo.InvariantCulture);
    }

    public long Count(string table)
    {
        using var c = Open();
        return Convert.ToInt64(c.ExecuteScalar($"SELECT COUNT(*) FROM {table}"), CultureInfo.InvariantCulture);
    }

    public (string Status, string? Name, decimal? Price, bool Deleted) Business(long id)
    {
        using var c = Open();
        var row = c.QuerySingle($"SELECT status, name, price, deleted_at FROM catalogue_product WHERE id = {id}");
        return ((string)row.status, (string?)row.name, (decimal?)Provider.Values.FromDb(Product.Field("price")!, (object?)row.price), row.deleted_at is not null);
    }

    public Task<InvocationResult> InvokeAsync(string contract, JsonElement input, CancellationToken ct = default)
    {
        Invocations.Add(contract);
        var fields = input.GetProperty("fields");
        var result = contract switch
        {
            // The subscriber of Repriced runs Stamp on the product, whose Stamped rule fires inside the subscriber's dispatch.
            "Catalogue.Notice" => InvocationResult.ForSubscriber(contract, null,
                [new WriteRequest.Run("Catalogue.Stamp", input.GetProperty("source").GetProperty("id").GetInt64(), [])]),
            "Catalogue.Refuser" => InvocationResult.ForSubscriber(contract, "subscriber refused", []),
            "Catalogue.CheckSku" => InvocationResult.ForSubscriber(contract, fields.GetProperty("sku").GetString() == "REFUSE" ? "sku refused" : null, []),
            _ => throw new InvalidOperationException("Unknown fixture contract " + contract),
        };
        return Task.FromResult(result);
    }

    /// <summary>Makes every insert into karu_notification fail in the database ("private injected notification").</summary>
    public void InstallInsertFailure()
    {
        using var c = Open();
        TestSupport.Exec(c, "CREATE FUNCTION fail_notification_fn() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN RAISE EXCEPTION 'private injected notification'; END; $$; " +
            "CREATE TRIGGER fail_notification BEFORE INSERT ON karu_notification FOR EACH ROW EXECUTE FUNCTION fail_notification_fn();");
    }

    public void Dispose() => db.Dispose();
}
