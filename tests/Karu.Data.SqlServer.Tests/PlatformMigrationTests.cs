using System.Data.Common;
using Dapper;
using Karu.Data.Dialect;
using Karu.Data.Platform;
using static Karu.Data.SqlServer.Tests.TestSupport;

namespace Karu.Data.SqlServer.Tests;

/// <summary>One migrated test database shared by the tests of a class. Creating and dropping 17 tables per test would make the
/// server's catalog the bottleneck of the parallel test run (deadlocks between DDL and catalog scans), so the checks of a class run
/// against one database and every test seeds rows of its own.</summary>
public sealed class MigratedPlatform : IDisposable
{
    private int _next;

    public MigratedPlatform()
    {
        Db = new TestDb();
        new PlatformMigrationRunner(Db.Provider.PlatformMigrations).Initialize();
    }

    public TestDb Db { get; }

    public void Dispose() => Db.Dispose();

    /// <summary>Rows of this test only: a user, an entity type, an approval definition and an Approved request. Every name is unique.</summary>
    public Seed NewSeed(DbConnection c)
    {
        var n = Interlocked.Increment(ref _next).ToString(System.Globalization.CultureInfo.InvariantCulture);
        var user = c.QuerySingle<long>("INSERT INTO karu_user(subject, display_name, first_seen_at, last_seen_at) OUTPUT INSERTED.id VALUES (@s, N'Name', '2026-01-01T00:00:00.123Z', '2026-01-01T00:00:00.123Z')", new { s = "Case" + n });
        var entity = c.QuerySingle<long>("INSERT INTO karu_entity_type(qualified_name) OUTPUT INSERTED.id VALUES (@n)", new { n = "Sales.Order" + n });
        var definition = c.QuerySingle<long>("INSERT INTO karu_approval_definition(qualified_name, entity_type_id) OUTPUT INSERTED.id VALUES (@n, @entity)", new { n = "Sales.OrderApproval" + n, entity });
        var request = c.QuerySingle<long>(
            "INSERT INTO karu_approval_request(definition_id, record_key, status, model_commit, requested_by, requested_at, trigger_field, trigger_state) OUTPUT INSERTED.id " +
            "VALUES (@definition, N'9223372036854770000', 'Approved', N'commit', @user, '2026-01-01T00:00:00.123Z', N'status', N'Draft')", new { definition, user });
        return new(user, entity, definition, request, n);
    }

    public sealed record Seed(long User, long Entity, long Definition, long Request, string Suffix);
}

/// <summary>sqlserver-dialect "Platform tables on SQL Server" (design D13): the version-7 script on a real server.</summary>
public sealed class PlatformMigrationTests(MigratedPlatform platform) : IClassFixture<MigratedPlatform>
{
    private const string TableCount = "SELECT COUNT(*) FROM sys.tables WITH (NOLOCK) WHERE schema_id = SCHEMA_ID() AND name LIKE N'karu[_]%'";

    private TestDb Db => platform.Db;

    private static void Initialize(TestDb db) => new PlatformMigrationRunner(db.Provider.PlatformMigrations).Initialize();

    [DbFact]
    public void Fresh_database_holds_16_tables_and_one_journal_row_for_version_7()
    {
        using var c = Db.Open();
        // The 16 platform tables plus karu_platform_migrations.
        Assert.Equal(17, c.QuerySingle<int>(TableCount));
        Assert.Equal(16, PlatformNames.All.Count - 2);
        foreach (var name in PlatformNames.All.Where(n => n != PlatformNames.Journal))
            Assert.Equal(1, c.QuerySingle<int>("SELECT COUNT(*) FROM sys.tables WITH (NOLOCK) WHERE schema_id = SCHEMA_ID() AND name = @name", new { name }));
        var row = c.QuerySingle<(int Version, string Name)>($"SELECT \"version\" AS Version, \"name\" AS Name FROM \"{PlatformNames.PlatformJournal}\"");
        Assert.Equal((7, "0007_platform.sql"), row);
        Assert.Equal(1, c.QuerySingle<int>($"SELECT COUNT(*) FROM \"{PlatformNames.PlatformJournal}\""));
    }

    [DbFact]
    public void A_second_start_applies_nothing()
    {
        using var c = Db.Open();
        var before = c.QuerySingle<(int Version, string Checksum, DateTimeOffset AppliedAt)>($"SELECT \"version\" AS Version, \"checksum\" AS Checksum, \"applied_at\" AS AppliedAt FROM \"{PlatformNames.PlatformJournal}\"");

        Initialize(Db);
        Initialize(Db);

        var after = c.QuerySingle<(int Version, string Checksum, DateTimeOffset AppliedAt)>($"SELECT \"version\" AS Version, \"checksum\" AS Checksum, \"applied_at\" AS AppliedAt FROM \"{PlatformNames.PlatformJournal}\"");
        Assert.Equal(before, after);
        Assert.Equal(17, c.QuerySingle<int>(TableCount));
        // The checksum covers the script as written, placeholder included.
        var script = Assert.Single(Db.Provider.PlatformMigrations.Scripts);
        Assert.Contains("$(karu_schema).", script.Sql);
        Assert.Equal(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(script.Sql))), before.Checksum);
    }

    [DbFact]
    public void Concurrent_initializers_share_one_platform_migration()
    {
        using var db = new TestDb();
        using var start = new ManualResetEventSlim(false);
        Task Run() => Task.Run(() =>
        {
            var provider = db.NewProvider();
            start.Wait();
            new PlatformMigrationRunner(provider.PlatformMigrations).Initialize();
        });
        var first = Run(); var second = Run();
        start.Set();
        Task.WaitAll(first, second);
        using var c = db.Open();
        Assert.Equal(1, c.QuerySingle<int>($"SELECT COUNT(*) FROM \"{PlatformNames.PlatformJournal}\""));
        Assert.Equal(17, c.QuerySingle<int>(TableCount));
    }

    [DbFact]
    public void A_failed_callback_or_script_rolls_back_the_tables_and_the_journal()
    {
        using var db = new TestDb();
        var provider = db.Provider;
        Assert.Throws<InvalidOperationException>(() => new PlatformMigrationRunner(provider.PlatformMigrations).Initialize((connection, transaction) =>
        {
            connection.Execute("INSERT INTO karu_entity_type(qualified_name) VALUES(N'Rolled.Back')", transaction: transaction);
            throw new InvalidOperationException("callback");
        }));
        using (var c = db.Open())
            Assert.Equal(0, c.QuerySingle<int>(TableCount));

        var failed = new ScriptOverride(provider.PlatformMigrations, "CREATE TABLE half_created (id int);\nGO\nTHIS IS NOT SQL;");
        var error = Assert.Throws<PlatformMigrationException>(() => new PlatformMigrationRunner(failed).Initialize());
        Assert.Equal("Platform migration 'test.sql' failed.", error.Message);
        using (var c = db.Open())
            Assert.Equal(0, c.QuerySingle<int>("SELECT COUNT(*) FROM sys.tables WITH (NOLOCK) WHERE schema_id = SCHEMA_ID() AND name IN (N'karu_platform_migrations', N'half_created')"));
    }

    private sealed class ScriptOverride(IPlatformMigrationProvider inner, string sql) : IPlatformMigrationProvider
    {
        public IReadOnlyList<PlatformScript> Scripts { get; } = [new(1, "test.sql", sql)];
        public string CreateJournal => inner.CreateJournal;
        public string ReadJournal => inner.ReadJournal;
        public string InsertJournal => inner.InsertJournal;
        public IMigrationSessionSql? Session => inner.Session;
        public string Prepare(string text) => inner.Prepare(text);
        public DbConnection OpenConnection() => inner.OpenConnection();
        public DbTransaction BeginInitialization(DbConnection connection) => inner.BeginInitialization(connection);
    }

    private static string Step(long request, string rule, string kind = "Role", string? role = "Manager", int no = 1) =>
        $"INSERT INTO karu_approval_step(request_id, step_no, step_name, \"rule\", status, approver_kind, approver_role) VALUES ({request}, {no}, N'S', N'{rule}', 'Waiting', '{kind}', {(role is null ? "NULL" : "N'" + role + "'")})";

    [DbTheory]
    [InlineData("any", true)]
    [InlineData("all", true)]
    [InlineData("atLeast 2", true)]
    [InlineData("atLeast 12", true)]
    [InlineData("atLeast 10", true)]
    [InlineData("atLeast 0", false)]
    [InlineData("atLeast x", false)]
    [InlineData("atLeast 2x", false)]
    [InlineData("atLeast ", false)]
    [InlineData("atLeast -1", false)]
    [InlineData("none", false)]
    public void The_rule_check_refuses_what_PostgreSQL_refuses(string rule, bool accepted)
    {
        using var c = Db.Open();
        var seed = platform.NewSeed(c);
        if (accepted) Assert.Equal(1, c.Execute(Step(seed.Request, rule)));
        else Assert.ThrowsAny<DbException>(() => c.Execute(Step(seed.Request, rule)));
    }

    [DbFact]
    public void The_approver_check_pairs_the_kind_with_the_role()
    {
        using var c = Db.Open();
        var r = platform.NewSeed(c).Request;
        Assert.Equal(1, c.Execute(Step(r, "any", "Role", "Manager", 1)));
        Assert.Equal(1, c.Execute(Step(r, "any", "Resolver", null, 2)));
        Assert.ThrowsAny<DbException>(() => c.Execute(Step(r, "any", "Role", null, 3)));
        Assert.ThrowsAny<DbException>(() => c.Execute(Step(r, "any", "Role", "", 4)));
        Assert.ThrowsAny<DbException>(() => c.Execute(Step(r, "any", "Resolver", "Manager", 5)));
        Assert.ThrowsAny<DbException>(() => c.Execute(Step(r, "any", "Role", "Manager", 1))); // (request_id, step_no) is unique
    }

    [DbFact]
    public void Target_entity_type_and_record_key_come_together_or_not_at_all()
    {
        using var c = Db.Open();
        var seed = platform.NewSeed(c);
        string Audit(string type, string key) =>
            "INSERT INTO karu_approval_audit(request_id, action, actor_kind, target_entity_type_id, target_record_key, request_model_commit, execution_model_commit, occurred_at) " +
            $"VALUES ({seed.Request}, 'Requested', 'System', {type}, {key}, N'c', N'c', '2026-01-01T00:00:00Z')";
        Assert.Equal(1, c.Execute(Audit("NULL", "NULL")));
        Assert.Equal(1, c.Execute(Audit(seed.Entity.ToString(), "N'7'")));
        Assert.ThrowsAny<DbException>(() => c.Execute(Audit(seed.Entity.ToString(), "NULL")));
        Assert.ThrowsAny<DbException>(() => c.Execute(Audit("NULL", "N'7'")));
        string Action(string action) =>
            $"INSERT INTO karu_approval_audit(request_id, action, actor_kind, request_model_commit, execution_model_commit, occurred_at) VALUES ({seed.Request}, '{action}', 'System', N'c', N'c', '2026-01-01T00:00:00Z')";
        Assert.Equal(1, c.Execute(Action("Escalated")));
        Assert.ThrowsAny<DbException>(() => c.Execute(Action("Unknown")));
    }

    [DbFact]
    public void A_delivery_is_Sent_exactly_when_it_has_a_sent_at()
    {
        using var c = Db.Open();
        var seed = platform.NewSeed(c);
        var definition = c.QuerySingle<long>("INSERT INTO karu_notification_definition(qualified_name) OUTPUT INSERTED.id VALUES (@n)", new { n = "Sales.Note" + seed.Suffix });
        var channels = Enumerable.Range(1, 6).Select(i => c.QuerySingle<long>("INSERT INTO karu_notification_channel(name) OUTPUT INSERTED.id VALUES (@n)", new { n = $"c{i}-{seed.Suffix}" })).ToArray();
        var notification = c.QuerySingle<long>("INSERT INTO karu_notification(definition_id, recipient_id, message_key, message_text, created_at) OUTPUT INSERTED.id VALUES (@definition, @user, N'k', N't', '2026-01-01T00:00:00Z')", new { definition, user = seed.User });
        var channel = 0;
        string Delivery(string status, string sentAt, string next = "'2026-01-01T00:00:00Z'") =>
            $"INSERT INTO karu_notification_delivery(notification_id, channel_id, status, next_attempt_at, sent_at) VALUES ({notification}, {channels[channel++]}, '{status}', {next}, {sentAt})";
        Assert.Equal(1, c.Execute(Delivery("Sent", "'2026-01-01T00:00:00Z'")));
        Assert.ThrowsAny<DbException>(() => c.Execute(Delivery("Sent", "NULL")));
        Assert.ThrowsAny<DbException>(() => c.Execute(Delivery("Failed", "'2026-01-01T00:00:00Z'")));
        Assert.ThrowsAny<DbException>(() => c.Execute(Delivery("Pending", "NULL", "NULL"))); // Pending needs next_attempt_at
        Assert.Equal(1, c.Execute(Delivery("Failed", "NULL")));
    }

    [DbFact]
    public void A_job_run_is_Running_exactly_when_it_has_no_finished_at()
    {
        using var c = Db.Open();
        string Run(string status, string finished, string summary = "NULL") =>
            $"INSERT INTO karu_job_run(job_name, started_at, finished_at, status, error_summary, model_commit) VALUES (N'J', '2026-01-01T00:00:00Z', {finished}, '{status}', {summary}, N'c')";
        Assert.Equal(1, c.Execute(Run("Running", "NULL")));
        Assert.Equal(1, c.Execute(Run("Succeeded", "'2026-01-01T00:00:01Z'")));
        Assert.ThrowsAny<DbException>(() => c.Execute(Run("Running", "'2026-01-01T00:00:01Z'")));
        Assert.ThrowsAny<DbException>(() => c.Execute(Run("Failed", "NULL")));
        Assert.ThrowsAny<DbException>(() => c.Execute(Run("Succeeded", "'2026-01-01T00:00:01Z'", "N'boom'")));
        Assert.Equal(1, c.Execute(Run("Failed", "'2026-01-01T00:00:01Z'", $"N'{new string('x', 1000)}'")));
        Assert.ThrowsAny<DbException>(() => c.Execute(Run("Failed", "'2026-01-01T00:00:01Z'", $"N'{new string('x', 1001)}'")));
    }

    [DbFact]
    public void The_escalation_columns_come_together_or_not_at_all()
    {
        using var c = Db.Open();
        var request = platform.NewSeed(c).Request;
        var no = 0;
        string Step2(string after, string role, string at, string escalated) =>
            "INSERT INTO karu_approval_step(request_id, step_no, step_name, \"rule\", status, approver_kind, approver_role, escalate_after, escalate_role, escalate_at, escalated_at) " +
            $"VALUES ({request}, {++no}, N'S', 'any', 'Active', 'Role', N'Manager', {after}, {role}, {at}, {escalated})";
        const string T = "'2026-01-01T00:00:00Z'";
        Assert.Equal(1, c.Execute(Step2("NULL", "NULL", "NULL", "NULL")));
        Assert.Equal(1, c.Execute(Step2("N'PT1H'", "N'Boss'", T, "NULL")));
        Assert.Equal(1, c.Execute(Step2("N'PT1H'", "N'Boss'", T, T)));
        Assert.ThrowsAny<DbException>(() => c.Execute(Step2("N'PT1H'", "NULL", T, "NULL")));   // role missing
        Assert.ThrowsAny<DbException>(() => c.Execute(Step2("NULL", "N'Boss'", "NULL", "NULL"))); // role without after
        Assert.ThrowsAny<DbException>(() => c.Execute(Step2("N'PT1H'", "N'Boss'", "NULL", "NULL"))); // escalate_at missing
        Assert.ThrowsAny<DbException>(() => c.Execute(Step2("NULL", "NULL", T, "NULL")));         // escalate_at without after
        Assert.ThrowsAny<DbException>(() => c.Execute(Step2("NULL", "NULL", "NULL", T)));         // escalated without a due time
    }

    [DbFact]
    public void A_450_character_record_key_with_a_256_character_request_key_inserts_into_the_command_requests()
    {
        using var c = Db.Open();
        var seed = platform.NewSeed(c);
        string Insert(string record, string request, string command = "Reprice") =>
            $"INSERT INTO karu_command_request(entity_type_id, record_key, command_name, request_key, input_hash, created_at) VALUES ({seed.Entity}, N'{record}', N'{command}', N'{request}', N'{new string('a', 64)}', '2026-01-01T00:00:00Z')";
        Assert.Equal(1, c.Execute(Insert(new string('r', 450), new string('k', 256))));
        Assert.ThrowsAny<DbException>(() => c.Execute(Insert(new string('r', 450), new string('k', 256)))); // the unique key
        Assert.Equal(1, c.Execute(Insert(new string('r', 450), new string('k', 255))));
        Assert.ThrowsAny<DbException>(() => c.Execute(Insert(new string('r', 451), "k")));   // nvarchar(450)
        Assert.ThrowsAny<DbException>(() => c.Execute(Insert("7", new string('k', 257))));    // nvarchar(256)
        Assert.ThrowsAny<DbException>(() => c.Execute(Insert("", "k")));                      // non-empty
        Assert.ThrowsAny<DbException>(() => c.Execute(Insert("7", "k", new string('c', 129)))); // nvarchar(128)
        Assert.ThrowsAny<DbException>(() => c.Execute(
            $"INSERT INTO karu_command_request(entity_type_id, record_key, command_name, request_key, input_hash, created_at) VALUES ({seed.Entity}, N'7', N'C', N'k', N'short', '2026-01-01T00:00:00Z')"));
    }

    [DbFact]
    public void Text_is_compared_in_binary_collation_and_the_other_checks_hold()
    {
        using var c = Db.Open();
        var seed = platform.NewSeed(c);
        var n = seed.Suffix;
        // Names differing only in case are different (binary collation, as with COLLATE "C"); the same name is refused.
        Assert.Equal(1, c.Execute("INSERT INTO karu_entity_type(qualified_name) VALUES (@n)", new { n = "sales.order" + n }));
        Assert.ThrowsAny<DbException>(() => c.Execute("INSERT INTO karu_entity_type(qualified_name) VALUES (@n)", new { n = "Sales.Order" + n }));
        Assert.ThrowsAny<DbException>(() => c.Execute("INSERT INTO karu_approval_definition(qualified_name, entity_type_id) VALUES (N'Other.Missing', -999)"));
        // The Pending request of one record is unique; an Approved one or another record's is not.
        string Request(string status, string key = "9223372036854770000") =>
            $"INSERT INTO karu_approval_request(definition_id, record_key, status, model_commit, requested_by, requested_at, trigger_field, trigger_state) VALUES ({seed.Definition}, N'{key}', '{status}', N'c', {seed.User}, '2026-01-01T00:00:00Z', N'a', N'b')";
        Assert.Equal(1, c.Execute(Request("Pending")));
        Assert.ThrowsAny<DbException>(() => c.Execute(Request("Pending")));
        Assert.Equal(1, c.Execute(Request("Pending", "42")));
        Assert.Equal(1, c.Execute(Request("Approved")));
        Assert.ThrowsAny<DbException>(() => c.Execute(Request("Unknown", "3")));
        Assert.Equal(123, c.QuerySingle<int>("SELECT DATEPART(millisecond, requested_at) FROM karu_approval_request WHERE id = @id", new { id = seed.Request }));
        // Roles: non-empty, never System, once per user.
        Assert.Equal(1, c.Execute("INSERT INTO karu_user_role(user_id, role) VALUES (@u, N'Manager')", new { u = seed.User }));
        Assert.ThrowsAny<DbException>(() => c.Execute("INSERT INTO karu_user_role(user_id, role) VALUES (@u, N'System')", new { u = seed.User }));
        Assert.ThrowsAny<DbException>(() => c.Execute("INSERT INTO karu_user_role(user_id, role) VALUES (@u, N'')", new { u = seed.User }));
        Assert.ThrowsAny<DbException>(() => c.Execute("INSERT INTO karu_user_role(user_id, role) VALUES (@u, N'Manager')", new { u = seed.User }));
        // An assignment's source defaults to Approver and takes only Approver or Escalation.
        var step = c.QuerySingle<long>(Step(seed.Request, "any").Replace(" VALUES", " OUTPUT INSERTED.id VALUES"));
        var assignment = c.QuerySingle<long>("INSERT INTO karu_approval_assignment(step_id, approver_id, status) OUTPUT INSERTED.id VALUES (@step, @u, 'Pending')", new { step, u = seed.User });
        Assert.Equal("Approver", c.QuerySingle<string>("SELECT source FROM karu_approval_assignment WHERE id = @assignment", new { assignment }));
        Assert.ThrowsAny<DbException>(() => c.Execute("UPDATE karu_approval_assignment SET source = 'Other' WHERE id = @assignment", new { assignment }));
    }
}
