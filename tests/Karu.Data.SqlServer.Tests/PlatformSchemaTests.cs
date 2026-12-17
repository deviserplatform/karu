using System.Globalization;
using System.Text.Json;
using Dapper;
using Karu.Data.Approvals;
using Karu.Data.Commands;
using Karu.Data.Jobs;
using Karu.Data.Migrations;
using Karu.Data.Platform;
using Karu.Data.Records;
using Karu.Data.Schema;
using Karu.Extensions.Sdk;
using Karu.Metamodel;
using static Karu.Data.SqlServer.Tests.TestSupport;

namespace Karu.Data.SqlServer.Tests;

/// <summary>sqlserver-dialect "Platform tables on SQL Server": the provider with a platform schema (design D13).</summary>
public sealed class PlatformSchemaTests
{
    private const string TableCount = "SELECT COUNT(*) FROM sys.tables WITH (NOLOCK) WHERE schema_id = SCHEMA_ID(@schema) AND name LIKE N'karu[_]%'";

    private static int Count(TestDb db, string schema)
    {
        using var c = db.Open();
        return c.QuerySingle<int>(TableCount, new { schema });
    }

    private static Dictionary<int, string> Checksums(TestDb db, SqlServerProvider provider, string schema)
    {
        using var c = db.Open();
        return c.Query($"SELECT \"version\" AS version, \"checksum\" AS checksum FROM \"{schema}\".\"{PlatformNames.PlatformJournal}\"")
            .ToDictionary(r => (int)r.version, r => (string)r.checksum);
    }

    [DbFact]
    public void Fresh_and_repeated_startup_creates_the_platform_tables_and_journal_in_the_platform_schema()
    {
        using var db = new TestDb();
        using var plainDb = new TestDb();
        var platform = db.Name + "_karu";
        var provider = db.NewProvider(platform);

        new PlatformMigrationRunner(provider.PlatformMigrations).Initialize();
        new PlatformMigrationRunner(provider.PlatformMigrations).Initialize();
        new PlatformMigrationRunner(plainDb.Provider.PlatformMigrations).Initialize();

        // 16 platform tables plus karu_platform_migrations.
        Assert.Equal(17, Count(db, platform));
        Assert.Equal(0, Count(db, db.Name));
        using (var c = db.Open())
        {
            Assert.Equal(1, c.QuerySingle<int>($"SELECT COUNT(*) FROM \"{platform}\".\"{PlatformNames.PlatformJournal}\""));
            // The platform schema belongs to the login that created it, and the login's default schema is unchanged.
            Assert.Equal(db.Name, c.QuerySingle<string>("SELECT SCHEMA_NAME()"));
            Assert.Equal(db.Name, c.QuerySingle<string>("SELECT USER_NAME(principal_id) FROM sys.schemas WHERE name = @platform", new { platform }));
        }
        // The checksum covers the text before the schema is set, so it is the same with and without a platform schema.
        Assert.Equal(Checksums(plainDb, plainDb.Provider, plainDb.Name), Checksums(db, provider, platform));
        Assert.Single(Checksums(db, provider, platform));
    }

    [DbFact]
    public void Migrate_creates_the_application_journal_in_the_platform_schema_and_status_reads_a_missing_schema_as_nothing_applied()
    {
        using var db = new TestDb();
        var platform = db.Name + "_karu";
        var provider = db.NewProvider(platform);
        var dir = Path.Combine(Path.GetTempPath(), "karu-ssps-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, "0001_create_t.sql"), "CREATE TABLE \"t\" (\"id\" int NOT NULL);\n");
            var snapshot = Path.Combine(dir, "model-snapshot.json");

            var before = MigrationStatus.Check(provider, null, dir, snapshot, ModelSnapshot.Empty);
            var pending = Assert.Single(before);
            Assert.Equal(MigrationProblemKind.PendingScript, pending.Kind);

            var result = new MigrationRunner(provider).Migrate(dir);
            Assert.True(result.Succeeded, result.Failure?.Message);
            Assert.Equal(["0001_create_t.sql"], result.Applied);

            using (var c = db.Open())
            {
                Assert.Equal(1, c.QuerySingle<int>($"SELECT COUNT(*) FROM \"{platform}\".\"{PlatformNames.Journal}\""));
                Assert.Equal(0, c.QuerySingle<int>("SELECT COUNT(*) FROM sys.tables WITH (NOLOCK) WHERE schema_id = SCHEMA_ID() AND name = @name", new { name = PlatformNames.Journal }));
                Assert.Equal(1, c.QuerySingle<int>("SELECT COUNT(*) FROM sys.tables WITH (NOLOCK) WHERE schema_id = SCHEMA_ID() AND name = N't'"));
            }
            Assert.Empty(MigrationStatus.Check(provider, null, dir, snapshot, ModelSnapshot.Empty));
        }
        finally { Directory.Delete(dir, true); }
    }

    // ---- Features work end to end -------------------------------------------------------------------------------------------------

    /// <summary>
    /// The shared job fixture's catalogue, adapted to <see cref="TestDb"/> and a platform schema: Catalogue.Product with a state machine,
    /// the approval <c>Review</c> (any Manager; Finish when approved, Reject when rejected), a notification to the approvers, and the
    /// idempotent command <c>Reprice</c>. The runtime platform context is given to the services, so audit and notifications are on.
    /// </summary>
    private sealed class Features : IDisposable, IExtensionInvoker, IApproverDirectory
    {
        public const string Commit = "features-commit";
        private readonly TestDb _db;
        public string Platform { get; }
        public SqlServerProvider Provider { get; }
        public AppModel Model { get; }
        public EntityDef Product { get; }
        public CommandDef Reprice { get; }
        public ApprovalRuntimeContext Runtime { get; }
        public RecordService Records { get; }
        public CommandService Commands { get; }
        public ApprovalDecisionService Decisions { get; }
        public JobRunStore Jobs { get; }
        public Caller Manager { get; } = new("manager.dev", new HashSet<string>(["Manager", "System"], StringComparer.Ordinal));

        public Features(TestDb db)
        {
            _db = db;
            Platform = db.Name + "_karu";
            Provider = db.NewProvider(Platform);
            FieldDef F(string name, FieldType type, bool required = false, IReadOnlyList<string>? values = null, bool readOnly = false, string? @default = null) =>
                new(name, type, Naming.Column(name), Label.ForField("catalogue", "Product", name), required: required, enumValues: values,
                    precision: 12, scale: 2, readOnly: readOnly, defaultValue: @default, max: type == FieldType.String ? 200 : null);
            Product = new("catalogue", "Product",
            [
                F("sku", FieldType.String, required: true), F("name", FieldType.String), F("price", FieldType.Decimal),
                F("status", FieldType.Enum, values: ["Draft", "Active"], readOnly: true, @default: "Draft"),
            ])
            { Permissions = new(["Manager"], ["Manager"], ["Manager"], ["Manager"]), StateMachines = [new("status", [new("Draft", ["Active"]), new("Active", [])])] };

            CommandDef System(string name, TransitionDef? transition, IReadOnlyList<FieldDef> input, IReadOnlyList<SetDef> sets) =>
                new(name, "catalogue", Product.QualifiedName, CommandKind.Custom, transition, null, input, sets, [], null, []) { SystemOnly = true };
            var reason = new FieldDef("reason", FieldType.String, "reason", Label.ForField("catalogue", "Finish", "reason"), max: 2000);
            var requestKey = new FieldDef("requestKey", FieldType.String, Naming.Column("requestKey"), Label.ForField("catalogue", "Reprice", "requestKey"), required: true, max: 64);
            var price = new FieldDef("price", FieldType.Decimal, Naming.Column("price"), Label.ForField("catalogue", "Reprice", "price"), required: true, precision: 12, scale: 2);
            Reprice = new CommandDef("Reprice", "catalogue", Product.QualifiedName, CommandKind.Custom, null, null, [requestKey, price],
                [new("price", SetToken.Input("price"))], ["Manager"]) { Idempotent = "requestKey" };
            var review = new ApprovalDef("Review", "catalogue", Product.QualifiedName, "status", "Draft",
                [new("Review", ApprovalRuleDef.Any, new(ApprovalApproverKind.Role, "Manager"))],
                new("Catalogue.Finish", [new("reason", new(ApprovalInputSourceKind.Comment))]),
                new("Catalogue.Reject", [new("reason", new(ApprovalInputSourceKind.Comment))]));
            var awaits = new NotificationDef("AwaitsApproval", "catalogue", new(NotificationTriggerKind.Approval, review.QualifiedName, ApprovalNotificationEvent.Requested, null),
                new(NotificationRecipientKind.Approvers), new Label("catalogue.notifications.awaitsApproval", "Product {sku} awaits your approval"), ["sku"]);
            Model = new("features", "Features",
            [
                new FeatureDef("catalogue", "Catalogue", [Product], [])
                {
                    Commands =
                    [
                        System("Finish", new("status", ["Draft"], "Active"), [reason], [new("name", SetToken.Input("reason"))]),
                        System("Reject", null, [reason], [new("name", SetToken.Input("reason"))]),
                        Reprice,
                    ],
                    Approvals = [review], Notifications = [awaits],
                },
            ], new DataSourceDef("default", SqlServerProvider.DialectName, null)) { Roles = ["Manager"] };

            using (var c = db.Open()) Exec(c, DdlTests.Render(Provider, Product));
            new PlatformMigrationRunner(Provider.PlatformMigrations).Initialize((c, t) => new PlatformRegistrySynchronizer(Provider).Synchronize(Model, c, t));
            var users = new PlatformUserStore(Provider);
            users.Upsert("dev:manager.dev", "manager.dev", null);
            Runtime = new(users, this, Commit, name => "dev:" + name);
            Records = new(Provider, Model, this, Runtime);
            Commands = new(Provider, Model, extensions: this, approvals: Runtime);
            Decisions = new(Provider, Model, Runtime, this);
            Jobs = new(Provider);
        }

        public Task<InvocationResult> InvokeAsync(string contract, JsonElement input, CancellationToken ct = default) =>
            throw new InvalidOperationException("The catalogue has no extension contract: " + contract);

        public ApproverIdentity? Find(string subject) => subject == "dev:manager.dev" ? new(subject, subject, ["Manager"]) : null;
        public IReadOnlyList<ApproverIdentity> ForRole(string role) => role == "Manager" ? [new("dev:manager.dev", "dev:manager.dev", ["Manager"])] : [];
        public bool HasRole(string subject, string role) => Find(subject)?.Roles.Contains(role, StringComparer.Ordinal) == true;

        /// <summary>A platform table of the platform schema, quoted.</summary>
        public string Q(string table) => $"\"{Platform}\".\"{table}\"";

        public T Scalar<T>(string sql, object? args = null)
        {
            using var c = _db.Open();
            return c.QuerySingle<T>(sql, args);
        }

        public void Dispose() { }
    }

    private static JsonElement Json(object value) => JsonSerializer.SerializeToElement(value);

    [DbFact]
    public async Task Features_work_end_to_end_and_every_platform_relation_lives_in_the_platform_schema()
    {
        using var db = new TestDb();
        using var f = new Features(db);

        // Create: audit entry, approval request, notification for the approver.
        var created = f.Records.Create(f.Product, Json(new { sku = "PS-1", name = "Lamp", price = 10m }), f.Manager);
        Assert.True(created.IsValid, string.Join("; ", created.Errors.Select(e => $"{e.Field}:{e.Message}")));
        var id = Convert.ToInt64(created.Record!["id"], CultureInfo.InvariantCulture);
        Assert.Equal("Draft", created.Record["status"]);
        Assert.True(f.Scalar<int>($"SELECT COUNT(*) FROM {f.Q("karu_audit_entry")} WHERE record_key = @key", new { key = id.ToString(CultureInfo.InvariantCulture) }) > 0);
        Assert.Equal("Pending", f.Scalar<string>($"SELECT status FROM {f.Q("karu_approval_request")} WHERE record_key = @key", new { key = id.ToString(CultureInfo.InvariantCulture) }));
        Assert.Equal("Product PS-1 awaits your approval", f.Scalar<string>($"SELECT message_text FROM {f.Q("karu_notification")}"));

        // Approval: the manager decides, the System command publishes.
        var assignment = f.Scalar<long>($"SELECT id FROM {f.Q("karu_approval_assignment")} WHERE status = 'Pending'");
        var decided = f.Decisions.Decide(assignment, "Approved", "ok", f.Manager);
        Assert.Equal(ApprovalDecisionStatus.Approved, decided.Status);
        Assert.Equal("Active", f.Records.Get(f.Product, id, f.Manager)!["status"]);
        Assert.Equal("Completed", f.Scalar<string>($"SELECT TOP 1 action FROM {f.Q("karu_approval_audit")} ORDER BY id DESC"));

        // Idempotent command: the second request with the same key is a replay and writes nothing.
        var auditBefore = f.Scalar<int>($"SELECT COUNT(*) FROM {f.Q("karu_audit_entry")}");
        var first = f.Commands.Run(f.Reprice, id, Json(new { requestKey = "k-1", price = 12.5m }), f.Manager);
        Assert.True(first.IsOk, string.Join("; ", first.Errors));
        Assert.Equal(auditBefore + 1, f.Scalar<int>($"SELECT COUNT(*) FROM {f.Q("karu_audit_entry")}"));
        var replay = f.Commands.Run(f.Reprice, id, Json(new { requestKey = "k-1", price = 12.5m }), f.Manager);
        Assert.True(replay.IsOk, string.Join("; ", replay.Errors));
        Assert.Equal(12.5m, Convert.ToDecimal(replay.Record!["price"], CultureInfo.InvariantCulture));
        Assert.Equal(auditBefore + 1, f.Scalar<int>($"SELECT COUNT(*) FROM {f.Q("karu_audit_entry")}"));
        Assert.Equal(1, f.Scalar<int>($"SELECT COUNT(*) FROM {f.Q("karu_command_request")}"));

        // Job: a run is recorded in the platform schema.
        var runner = new JobRunner(f.Jobs, Features.Commit);
        var outcome = await runner.RunAsync("Ticker", _ => Task.CompletedTask);
        Assert.Equal(JobRunState.Succeeded, outcome.State);
        var run = Assert.Single(f.Jobs.Runs("Ticker"));
        Assert.Equal("Succeeded", run.Status);
        Assert.Equal(1, f.Scalar<int>($"SELECT COUNT(*) FROM {f.Q("karu_job_run")}"));

        // No karu_ relation in the default schema; every platform relation in the platform schema.
        Assert.Equal(0, Count(db, db.Name));
        Assert.Equal(18, PlatformNames.All.Count);
        Assert.Equal(PlatformNames.All.Count - 1, Count(db, f.Platform)); // karu_migrations is the application's journal and not created here
        Assert.Equal(1, f.Scalar<int>("SELECT COUNT(*) FROM sys.tables WITH (NOLOCK) WHERE schema_id = SCHEMA_ID() AND name = N'catalogue_product'"));
    }
}
