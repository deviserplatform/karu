using System.Data.Common;
using System.Globalization;
using System.Text.Json;
using Dapper;
using Karu.Data.Approvals;
using Karu.Data.Commands;
using Karu.Data.Dialect;
using Karu.Data.Jobs;
using Karu.Data.Platform;
using Karu.Data.Records;
using Karu.Data.Schema;
using Karu.Extensions.Sdk;
using Karu.Metamodel;
using Karu.Metamodel.Infra;
using Karu.Tests;

namespace Karu.Data.Sqlite.Tests;

/// <summary>
/// A code-built model for the job runner and context (add-jobs-and-escalation group 8): Catalogue.Product with a row filter
/// that hides Draft products from callers without Manager, System commands <c>Refresh</c> (a rule refuses the product named
/// Blocked; emits <c>Refreshed</c>, whose subscriber writes a <c>StockNote</c> and whose notification goes to Managers),
/// <c>SetStock</c> (input), <c>Enter</c> (Active to Draft, which starts the <c>Review</c> approval), <c>Finish</c> and
/// <c>Reject</c> (the approval's completions), the Manager-only <c>Rename</c>, and the queries <c>ActiveProducts</c> and
/// <c>AllProducts</c>. The runtime platform context is given to the services, so audit and notifications are on. The
/// PostgreSQL project holds a copy; keep the two in step.
/// </summary>
internal sealed class JobFixture : IDisposable, IExtensionInvoker, IApproverDirectory
{
    public const string Commit = "job-commit";
    private readonly TestSupport.TempDb _db = new();
    public IDialectProvider Provider => _db.Provider;
    public TestClock Clock { get; } = new(new DateTime(2026, 11, 13, 2, 0, 0, DateTimeKind.Utc));
    public AppModel Model { get; }
    public EntityDef Product { get; }
    public EntityDef StockNote { get; }
    public ApprovalDef Review { get; }
    public ApprovalRuntimeContext Runtime { get; }
    public RecordService Records { get; }
    public CommandService Commands { get; }
    public JobRunStore Store { get; }
    public PlatformUser ManagerUser { get; }
    public List<string> Invocations { get; } = [];

    public static readonly JobDef Job = new("NightlyRefresh", "0 0 2 * * ?", "RefreshFlags");
    public static readonly JobContractDef Contract = new("RefreshFlags", ["Catalogue.ActiveProducts"], ["Catalogue.Refresh", "Catalogue.SetStock"]);
    public static readonly JobContractDef EnterContract = new("EnterAll", [], ["Catalogue.Enter", "Catalogue.Refresh"]);

    public JobFixture()
    {
        FieldDef P(string name, FieldType type, bool required = false, IReadOnlyList<string>? values = null, bool readOnly = false, string? @default = null) =>
            new(name, type, Naming.Column(name), Label.ForField("catalogue", "Product", name), required: required, enumValues: values,
                precision: 12, scale: 2, readOnly: readOnly, defaultValue: @default, max: type == FieldType.String ? 200 : null);
        Product = new("catalogue", "Product",
        [
            P("sku", FieldType.String, required: true), P("name", FieldType.String), P("price", FieldType.Decimal), P("stock", FieldType.Int),
            P("status", FieldType.Enum, values: ["Draft", "Active"], readOnly: true, @default: "Draft"),
            P("refreshedAt", FieldType.DateTime),
        ])
        {
            RowFilter = "Catalogue.ProductsForRole",
            StateMachines = [new("status", [new("Draft", ["Active"]), new("Active", ["Draft"])])],
        };
        StockNote = new("catalogue", "StockNote", [new("note", FieldType.String, "note", Label.ForField("catalogue", "StockNote", "note"), required: true, max: 200)]);

        // Built like MetamodelBuilder builds a [System] permission: no roles, SystemOnly set.
        CommandDef System(string name, TransitionDef? transition = null, IReadOnlyList<FieldDef>? input = null, IReadOnlyList<SetDef>? sets = null,
            IReadOnlyList<string>? emits = null) =>
            new(name, "catalogue", Product.QualifiedName, CommandKind.Custom, transition, null, input ?? [], sets ?? [], [], null, emits ?? [])
            { SystemOnly = true };
        var stock = new FieldDef("stock", FieldType.Int, "stock", Label.ForField("catalogue", "SetStock", "stock"), required: true);
        var reason = new FieldDef("reason", FieldType.String, "reason", Label.ForField("catalogue", "Finish", "reason"), max: 2000);
        var refresh = System("Refresh", sets: [new("refreshedAt", SetToken.Now)], emits: ["Catalogue.Refreshed"]) with { Rules = ["Catalogue.Validate"] };
        var commands = new[]
        {
            refresh,
            System("SetStock", input: [stock], sets: [new("stock", SetToken.Input("stock"))]),
            System("Enter", new("status", ["Active"], "Draft")),
            System("Finish", new("status", ["Draft"], "Active"), [reason], [new("name", SetToken.Input("reason"))]),
            System("Reject", null, [reason], [new("name", SetToken.Input("reason"))]),
            new CommandDef("Rename", "catalogue", Product.QualifiedName, CommandKind.Custom, null, null, [], [new("name", SetToken.User)], ["Manager"]),
        };
        Review = new("Review", "catalogue", Product.QualifiedName, "status", "Draft",
            [new("Review", ApprovalRuleDef.Any, new(ApprovalApproverKind.Role, "Manager"))],
            new("Catalogue.Finish", [new("reason", new(ApprovalInputSourceKind.Comment))]),
            new("Catalogue.Reject", [new("reason", new(ApprovalInputSourceKind.Comment))]));
        var refreshedNote = new NotificationDef("RefreshedManagers", "catalogue", new(NotificationTriggerKind.Event, "Catalogue.Refreshed"),
            new(NotificationRecipientKind.Role, "Manager"), new Label("catalogue.notifications.refreshedManagers", "Product {sku} refreshed"), ["sku"]);
        var select = new[] { "sku", "name", "price", "stock", "status" };
        var queries = new[]
        {
            new QueryDef("ActiveProducts", "catalogue", Product.QualifiedName, select, new CondCompare("status", CondOp.Eq, "Active"), [new OrderDef("sku")]),
            new QueryDef("AllProducts", "catalogue", Product.QualifiedName, [.. select, "refreshedAt"], null, [new OrderDef("sku")]),
        };
        Model = new("jobs", "Jobs",
        [
            new FeatureDef("catalogue", "Catalogue", [Product, StockNote], queries)
            {
                Commands = commands, Approvals = [Review], Notifications = [refreshedNote],
                Events = [new("Refreshed", "catalogue", [new EventFieldDef("sku", FieldType.String)])],
                Subscribers = [new("Catalogue.Refreshed", "Catalogue.NoteRefresh", "catalogue")],
            },
        ], new DataSourceDef("default", "sqlite", null)) { Roles = ["Manager"] };

        Provider.RegisterTypeHandlers();
        using (var connection = Open())
            foreach (var entity in new[] { Product, StockNote })
                connection.Execute(string.Join("\n", SchemaOperation.ForNewEntity(entity).Select(Provider.Ddl.Render)));
        new PlatformMigrationRunner(Provider.PlatformMigrations).Initialize((c, t) => new PlatformRegistrySynchronizer(Provider).Synchronize(Model, c, t));
        var users = new PlatformUserStore(Provider);
        ManagerUser = users.Upsert("dev:manager.dev", "manager.dev", null);
        Runtime = new(users, this, Commit, name => "dev:" + name);
        Records = new(Provider, Model, this, Runtime);
        Commands = new(Provider, Model, Clock, this, Runtime);
        Store = new(Provider);
    }

    public DbConnection Open() => _db.Open();
    public Caller AsManager => new("manager.dev", new HashSet<string> { "Manager" });

    public CommandDef Command(string name) => Model.Commands.Single(c => c.Name == name);

    public PlatformJobContext Context(JobContractDef? contract = null, long runId = 0, CancellationToken token = default) =>
        new(Job, contract ?? Contract, Model, Records, Commands, runId, Clock, token);

    /// <summary>A contract that lists <c>AllProducts</c> (and no command), to show the row filter.</summary>
    public JobContractDef EnterContractWithAll() => new("ReadAll", ["Catalogue.AllProducts"], []);

    public JobRunner Runner(Action<string>? log = null) => new(Store, Commit, Clock, log);

    /// <summary>Creates a product through a record service without the runtime context (so seeding leaves no audit entry and starts no approval) and moves it to <paramref name="status"/> directly in storage.</summary>
    public long Seed(string sku, string name, int stock = 1, string status = "Active")
    {
        var body = JsonSerializer.SerializeToElement(new { sku, name, price = 9.5m, stock });
        var created = new RecordService(Provider, Model, this).Create(Product, body, AsManager); // no runtime context: no audit, no approval for seed data
        if (!created.IsValid) throw new InvalidOperationException(string.Join("; ", created.Errors.Select(e => $"{e.Field}:{e.Message}")));
        var id = Convert.ToInt64(created.Record!["id"], CultureInfo.InvariantCulture);
        using var c = Open();
        c.Execute("UPDATE catalogue_product SET status=@status WHERE id=@id", new { status, id });
        return id;
    }

    public (string Status, string? Name, int Stock, DateTime? RefreshedAt) Business(long id)
    {
        var record = Records.Get(Product, id, AsManager) ?? throw new InvalidOperationException($"Product {id} does not exist.");
        return ((string)record["status"]!, record["name"] as string, Convert.ToInt32(record["stock"], CultureInfo.InvariantCulture), record["refreshedAt"] as DateTime?);
    }

    public string[] NotificationTexts()
    {
        using var c = Open();
        return c.Query<string>("SELECT message_text FROM karu_notification ORDER BY id").ToArray();
    }

    public long Count(string table)
    {
        using var c = Open();
        return Convert.ToInt64(c.ExecuteScalar($"SELECT COUNT(*) FROM {table}"), CultureInfo.InvariantCulture);
    }

    public (long Id, string Action, string? Command, string ActorKind, long? ActorId, long? Cause, string Entity)[] AuditEntries()
    {
        using var c = Open();
        return c.Query<(long Id, string Action, string? Command, string ActorKind, long? ActorId, long? Cause, string Entity)>(
            "SELECT e.id AS Id, e.action AS Action, e.command_name AS Command, e.actor_kind AS ActorKind, e.actor_id AS ActorId, e.cause_entry_id AS Cause, t.qualified_name AS Entity " +
            "FROM karu_audit_entry e JOIN karu_entity_type t ON t.id = e.entity_type_id ORDER BY e.id").ToArray();
    }

    public Task<InvocationResult> InvokeAsync(string contract, JsonElement input, CancellationToken ct = default)
    {
        Invocations.Add(contract);
        switch (contract)
        {
            case "Catalogue.ProductsForRole":
                var manager = input.GetProperty("roles").EnumerateArray().Any(r => r.GetString() == "Manager");
                return Task.FromResult(InvocationResult.ForRowFilter(contract, manager ? null
                    : JsonDocument.Parse("""{"field":"status","op":"ne","value":"Draft"}""").RootElement.Clone()));
            case "Catalogue.Validate":
                var blocked = input.TryGetProperty("name", out var name) && name.ValueKind == JsonValueKind.String && name.GetString() == "Blocked";
                return Task.FromResult(InvocationResult.ForOutcome(contract, blocked ? [new("name", "rule refused")] : []));
            case "Catalogue.NoteRefresh":
                return Task.FromResult(InvocationResult.ForSubscriber(contract, null,
                    [new WriteRequest.Create(StockNote.QualifiedName, [new("note", JsonSerializer.SerializeToElement("refreshed"))])]));
            default: throw new InvalidOperationException("Unknown fixture contract " + contract);
        }
    }

    public ApproverIdentity? Find(string subject) => subject == "dev:manager.dev" ? new(subject, subject, ["Manager"]) : null;
    public IReadOnlyList<ApproverIdentity> ForRole(string role) => role == "Manager" ? [new("dev:manager.dev", "dev:manager.dev", ["Manager"])] : [];
    public bool HasRole(string subject, string role) => Find(subject)?.Roles.Contains(role, StringComparer.Ordinal) == true;

    public void Dispose() => _db.Dispose();
}
