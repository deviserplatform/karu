using System.Data.Common;
using Dapper;
using Karu.Data.Platform;
using Xunit;

namespace Karu.Data.PostgreSql.Tests;

public sealed class PlatformMigrationAcceptanceTests
{
    [PostgresFact]
    public void Failed_script_identifies_only_safe_script_name_and_keeps_internal_cause()
    {
        using var fixture = new Fixture();
        var replacement = new Override(fixture.Provider, [new(1, "0001_broken.sql", "CREATE TABLE partially_created (id INTEGER); INVALID_SECRET_SQL;")]);
        var error = Assert.ThrowsAny<DbException>(() => new PlatformMigrationRunner(replacement).Initialize());
        Assert.Equal("Platform migration '0001_broken.sql' failed.", error.Message);
        Assert.IsAssignableFrom<DbException>(error.InnerException);
        using var db = fixture.Provider.OpenConnection();
        Assert.Equal(0, fixture.TableCount(db));
    }

    [PostgresFact]
    public void Fresh_callback_failure_rolls_back_all_schema_and_retry_is_clean()
    {
        using var fixture = new Fixture();
        var runner = new PlatformMigrationRunner(fixture.Provider);
        Assert.Throws<InvalidOperationException>(() => runner.Initialize((db, tx) =>
        {
            db.Execute("INSERT INTO karu_entity_type(qualified_name) VALUES('Rollback.Entity')", transaction: tx);
            throw new InvalidOperationException("callback failure");
        }));
        using var check = fixture.Provider.OpenConnection();
        Assert.Equal(0, fixture.TableCount(check));
        runner.Initialize();
        Assert.Equal(7, check.QuerySingle<int>("SELECT count(*) FROM karu_platform_migrations"));
        Assert.Equal(0, check.QuerySingle<int>("SELECT count(*) FROM karu_entity_type"));
    }

    [PostgresFact]
    public void Changed_applied_script_name_and_checksum_are_refused_without_callback_or_mutation()
    {
        using var fixture = new Fixture();
        new PlatformMigrationRunner(fixture.Provider).Initialize();
        Assert.Equal([1, 2, 3, 4, 5, 6, 7], fixture.Provider.Scripts.Select(item => item.Version));
        // Every applied script (approvals 1, audit 2, notifications 3) refuses a changed name or checksum.
        foreach (var script in fixture.Provider.Scripts)
        foreach (var modified in new[] { script with { Name = "renamed.sql" }, script with { Sql = script.Sql + "\n-- modified" } })
        {
            var called = false;
            var scripts = fixture.Provider.Scripts.Select(item => item.Version == script.Version ? modified : item).ToArray();
            var error = Assert.Throws<InvalidOperationException>(() =>
                new PlatformMigrationRunner(new Override(fixture.Provider, scripts)).Initialize((_, _) => called = true));
            Assert.Contains("altered", error.Message);
            Assert.False(called);
        }
        using var db = fixture.Provider.OpenConnection();
        Assert.Equal(fixture.Provider.Scripts.Select(item => item.Name), db.Query<string>("SELECT name FROM karu_platform_migrations ORDER BY version"));
        Assert.Equal(0, db.QuerySingle<int>("SELECT count(*) FROM karu_entity_type"));
    }

    [PostgresFact]
    public void Future_journal_version_is_refused_and_existing_history_is_unchanged()
    {
        using var fixture = new Fixture();
        new PlatformMigrationRunner(fixture.Provider).Initialize();
        using var db = fixture.Provider.OpenConnection();
        db.Execute("INSERT INTO karu_platform_migrations(version,name,checksum) VALUES(99,'future.sql','future-checksum')");
        var called = false;
        var error = Assert.Throws<InvalidOperationException>(() =>
            new PlatformMigrationRunner(fixture.Provider).Initialize((_, _) => called = true));
        Assert.Contains("future", error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.False(called);
        Assert.Equal(8, db.QuerySingle<int>("SELECT count(*) FROM karu_platform_migrations"));
        Assert.Equal("future-checksum", db.QuerySingle<string>("SELECT checksum FROM karu_platform_migrations WHERE version=99"));
    }

    [PostgresFact]
    public void Later_script_failure_rolls_back_every_new_version_and_journal_row()
    {
        using var fixture = new Fixture();
        var scripts = fixture.Provider.Scripts.Concat([new PlatformScript(8, "0008_broken.sql", "INVALID_SECOND_SCRIPT;")]).ToArray();
        Assert.ThrowsAny<DbException>(() => new PlatformMigrationRunner(new Override(fixture.Provider, scripts)).Initialize());
        using var db = fixture.Provider.OpenConnection();
        Assert.Equal(0, fixture.TableCount(db));
    }

    [PostgresFact]
    public void Step_assignment_uniqueness_and_each_status_and_foreign_key_are_enforced()
    {
        using var fixture = Initialized();
        using var db = fixture.Provider.OpenConnection();
        Seed(db);
        var step = "INSERT INTO karu_approval_step(request_id,step_no,step_name,rule,status,approver_kind,approver_role) VALUES(1,1,'Review','any','Active','Role','Manager')";
        db.Execute(step);
        Assert.ThrowsAny<DbException>(() => db.Execute(step));
        db.Execute("INSERT INTO karu_approval_assignment(step_id,approver_id,status) VALUES(1,1,'Pending')");
        Assert.ThrowsAny<DbException>(() => db.Execute("INSERT INTO karu_approval_assignment(step_id,approver_id,status) VALUES(1,1,'Pending')"));
        foreach (var table in new[] { "karu_approval_request", "karu_approval_step", "karu_approval_assignment" })
            Assert.ThrowsAny<DbException>(() => db.Execute($"UPDATE {table} SET status='Invalid' WHERE id=1"));
        foreach (var statement in new[] {
            "UPDATE karu_approval_definition SET entity_type_id=999 WHERE id=1",
            "UPDATE karu_approval_request SET definition_id=999 WHERE id=1",
            "UPDATE karu_approval_request SET requested_by=999 WHERE id=1",
            "UPDATE karu_approval_step SET request_id=999 WHERE id=1",
            "UPDATE karu_approval_assignment SET step_id=999 WHERE id=1",
            "UPDATE karu_approval_assignment SET approver_id=999 WHERE id=1" })
            Assert.ThrowsAny<DbException>(() => db.Execute(statement));
        Assert.Equal("Pending", db.QuerySingle<string>("SELECT status FROM karu_approval_assignment"));
        // Terminal history does not prevent a later run for the same definition and polymorphic record.
        db.Execute("UPDATE karu_approval_request SET status='Approved' WHERE id=1");
        InsertRequest(db);
        Assert.Equal(2, db.QuerySingle<int>("SELECT count(*) FROM karu_approval_request"));
    }

    [PostgresFact]
    public void Canonical_rules_and_role_resolver_snapshots_are_enforced_by_ddl()
    {
        using var fixture = Initialized();
        using var db = fixture.Provider.OpenConnection();
        Seed(db);
        var number = 1;
        foreach (var rule in new[] { "any", "all", "atLeast 1", "atLeast 12" })
            db.Execute("INSERT INTO karu_approval_step(request_id,step_no,step_name,rule,status,approver_kind,approver_role) VALUES(1,@n,'Review',@rule,'Waiting','Role','Manager')", new { n = number++, rule });
        foreach (var rule in new[] { "none", "atLeast 0", "atLeast -1", "atLeast 01", "atLeast 1.5", "atLeast 1x", "atLeast 1 ", "atLeast 1\n", "atLeast " })
            Assert.ThrowsAny<DbException>(() => db.Execute("INSERT INTO karu_approval_step(request_id,step_no,step_name,rule,status,approver_kind,approver_role) VALUES(1,99,'Bad',@rule,'Waiting','Role','Manager')", new { rule }));
        db.Execute("INSERT INTO karu_approval_step(request_id,step_no,step_name,rule,status,approver_kind,approver_role) VALUES(1,5,'Resolver','any','Waiting','Resolver',NULL)");
        foreach (var source in new[] { new { kind = "Role", role = (string?)null }, new { kind = "Role", role = (string?)"" }, new { kind = "Resolver", role = (string?)"Manager" }, new { kind = "Other", role = (string?)null } })
            Assert.ThrowsAny<DbException>(() => db.Execute("INSERT INTO karu_approval_step(request_id,step_no,step_name,rule,status,approver_kind,approver_role) VALUES(1,99,'Bad','any','Waiting',@kind,@role)", source));
    }

    [PostgresFact]
    public void Every_platform_table_has_no_soft_delete_and_names_are_case_sensitive()
    {
        using var fixture = Initialized();
        using var db = fixture.Provider.OpenConnection();
        Seed(db);
        db.Execute("INSERT INTO karu_user(subject,display_name,first_seen_at,last_seen_at) VALUES('DEV:MANAGER','Other','2026-01-01 00:00:00.123','2026-01-01 00:00:00.123')");
        db.Execute("INSERT INTO karu_entity_type(qualified_name) VALUES('catalogue.product')");
        db.Execute("INSERT INTO karu_approval_definition(qualified_name,entity_type_id) VALUES('catalogue.review',1)");
        Assert.Equal(2, db.QuerySingle<int>("SELECT count(*) FROM karu_user"));
        Assert.Equal(2, db.QuerySingle<int>("SELECT count(*) FROM karu_entity_type"));
        Assert.Equal(2, db.QuerySingle<int>("SELECT count(*) FROM karu_approval_definition"));
        foreach (var table in new[] { "karu_user", "karu_entity_type", "karu_approval_definition", "karu_approval_request", "karu_approval_step", "karu_approval_assignment", "karu_approval_audit" })
            Assert.DoesNotContain("deleted_at", fixture.Columns(db, table));
    }

    [PostgresFact]
    public void Generated_platform_ids_exceed_32_bits_and_bound_timestamps_keep_precision()
    {
        using var fixture = Initialized();
        using var db = fixture.Provider.OpenConnection();
        db.Execute("SELECT setval(pg_get_serial_sequence('karu_user','id'),4294967296)");
        var insert = PlatformSqlBuilder.Insert(new(PlatformTable.User, new Dictionary<string, object?>
        {
            ["subject"] = "dev:large", ["display_name"] = "Large", ["first_seen_at"] = new DateTime(2026, 1, 1, 0, 0, 0, 123, DateTimeKind.Utc), ["last_seen_at"] = new DateTime(2026, 1, 1, 0, 0, 0, 123, DateTimeKind.Utc),
        }));
        var id = db.QuerySingle<long>(insert.Sql, insert.Parameters);
        Assert.Equal(4294967297L, id);
        // Read the driver's native value: the solution also exercises SQLite's process-wide
        // Dapper DateTime handler, which is not a PostgreSQL platform storage converter.
        var timestamp = (DateTime)db.QuerySingle("SELECT first_seen_at FROM karu_user").first_seen_at;
        Assert.Equal(new DateTime(2026, 1, 1, 0, 0, 0, 123, DateTimeKind.Utc), timestamp);
        Assert.Equal(DateTimeKind.Utc, timestamp.Kind);
    }

    [PostgresFact]
    public void Fresh_database_lists_versions_1_to_4_with_audit_and_notification_tables_and_indexes()
    {
        using var fixture = Initialized();
        using var db = fixture.Provider.OpenConnection();
        Assert.Equal([1, 2, 3, 4, 5, 6, 7], db.Query<int>("SELECT version FROM karu_platform_migrations ORDER BY version"));
        Assert.Equal(["0001_approvals.sql", "0002_audit.sql", "0003_notifications.sql", "0004_jobs_and_escalation.sql", "0005_user_roles.sql", "0006_command_requests.sql", "0007_record_keys.sql"], db.Query<string>("SELECT name FROM karu_platform_migrations ORDER BY version"));
        Assert.Equal(["karu_audit_change", "karu_audit_entry"], db.Query<string>("SELECT table_name FROM information_schema.tables WHERE table_schema=current_schema() AND table_name LIKE 'karu_audit_%' ORDER BY table_name"));
        Assert.Equal(["ix_karu_audit_entry_actor", "ix_karu_audit_entry_cause", "ix_karu_audit_entry_record"], db.Query<string>("SELECT indexname FROM pg_indexes WHERE schemaname=current_schema() AND indexname LIKE 'ix_karu_audit_%' ORDER BY indexname"));
        Assert.Equal(["karu_notification", "karu_notification_channel", "karu_notification_definition", "karu_notification_delivery"], db.Query<string>("SELECT table_name FROM information_schema.tables WHERE table_schema=current_schema() AND table_name LIKE 'karu_notification%' ORDER BY table_name"));
        Assert.Equal(["ix_karu_notification_delivery_due", "ix_karu_notification_recipient", "ix_karu_notification_unread"], db.Query<string>("SELECT indexname FROM pg_indexes WHERE schemaname=current_schema() AND indexname LIKE 'ix_karu_notification%' ORDER BY indexname"));
    }

    [PostgresFact]
    public void Existing_approval_tables_run_migrations_2_and_3_and_keep_their_rows()
    {
        using var fixture = new Fixture();
        var first = fixture.Provider.Scripts.Where(script => script.Version == 1).ToArray();
        new PlatformMigrationRunner(new Override(fixture.Provider, first)).Initialize();
        using var db = fixture.Provider.OpenConnection();
        Seed(db);
        Assert.Empty(db.Query<string>("SELECT table_name FROM information_schema.tables WHERE table_schema=current_schema() AND table_name LIKE 'karu_audit_%' ORDER BY table_name"));
        var before = db.Query<string>("SELECT version || ':' || checksum FROM karu_platform_migrations").Single();
        var counts = new[] { "karu_user", "karu_entity_type", "karu_approval_definition", "karu_approval_request" }.Select(table => db.QuerySingle<int>($"SELECT count(*) FROM {table}")).ToArray();
        var requested = db.QuerySingle<string>($"SELECT status || {RecordColumn(db)} FROM karu_approval_request");
        new PlatformMigrationRunner(fixture.Provider).Initialize();
        Assert.Equal([1, 2, 3, 4, 5, 6, 7], db.Query<int>("SELECT version FROM karu_platform_migrations ORDER BY version"));
        Assert.Equal(before, db.Query<string>("SELECT version || ':' || checksum FROM karu_platform_migrations WHERE version=1").Single());
        Assert.Equal(["karu_audit_change", "karu_audit_entry"], db.Query<string>("SELECT table_name FROM information_schema.tables WHERE table_schema=current_schema() AND table_name LIKE 'karu_audit_%' ORDER BY table_name"));
        Assert.Equal(counts, new[] { "karu_user", "karu_entity_type", "karu_approval_definition", "karu_approval_request" }.Select(table => db.QuerySingle<int>($"SELECT count(*) FROM {table}")).ToArray());
        Assert.Equal(requested, db.QuerySingle<string>($"SELECT status || {RecordColumn(db)} FROM karu_approval_request"));
    }

    [PostgresFact]
    public void Existing_audit_tables_only_run_migration_3_and_keep_earlier_rows()
    {
        using var fixture = new Fixture();
        var earlier = fixture.Provider.Scripts.Where(script => script.Version <= 2).ToArray();
        new PlatformMigrationRunner(new Override(fixture.Provider, earlier)).Initialize();
        using var db = fixture.Provider.OpenConnection();
        Seed(db);
        Assert.Empty(db.Query<string>("SELECT table_name FROM information_schema.tables WHERE table_schema=current_schema() AND table_name LIKE 'karu_notification%' ORDER BY table_name"));
        var journal = db.Query<string>("SELECT version || ':' || name || ':' || checksum FROM karu_platform_migrations ORDER BY version").ToArray();
        Assert.Equal(2, journal.Length);
        var requested = db.QuerySingle<string>($"SELECT status || {RecordColumn(db)} FROM karu_approval_request");
        new PlatformMigrationRunner(fixture.Provider).Initialize();
        var after = db.Query<string>("SELECT version || ':' || name || ':' || checksum FROM karu_platform_migrations ORDER BY version").ToArray();
        Assert.Equal(7, after.Length);
        Assert.Equal(journal, after.Take(2));
        Assert.StartsWith("4:0004_jobs_and_escalation.sql:", after[3]);
        Assert.StartsWith("5:0005_user_roles.sql:", after[4]);
        Assert.StartsWith("6:0006_command_requests.sql:", after[5]);
        Assert.StartsWith("7:0007_record_keys.sql:", after[6]);
        Assert.StartsWith("3:0003_notifications.sql:", after[2]);
        Assert.Equal(4, db.Query<string>("SELECT table_name FROM information_schema.tables WHERE table_schema=current_schema() AND table_name LIKE 'karu_notification%' ORDER BY table_name").Count());
        Assert.Equal(requested, db.QuerySingle<string>($"SELECT status || {RecordColumn(db)} FROM karu_approval_request"));
        Assert.Equal(1, db.QuerySingle<int>("SELECT count(*) FROM karu_user"));
    }

    [PostgresFact]
    public void Command_request_keys_are_unique_per_record_and_command()
    {
        using var fixture = Initialized();
        using var db = fixture.Provider.OpenConnection();
        Seed(db);
        const string insert = "INSERT INTO karu_command_request(entity_type_id,record_key,command_name,request_key,actor_id,input_hash,created_at) VALUES(1,@record,@command,@key,1,@hash,'2026-01-01 00:00:00.123')";
        var hash = new string('a', 64);
        db.Execute(insert, new { record = "7", command = "Sales.Checkout", key = "k1", hash });
        db.Execute(insert, new { record = "8", command = "Sales.Checkout", key = "k1", hash });
        db.Execute(insert, new { record = "7", command = "Sales.PayOrder", key = "k1", hash });
        Assert.ThrowsAny<DbException>(() => db.Execute(insert, new { record = "7", command = "Sales.Checkout", key = "k1", hash }));
        Assert.ThrowsAny<DbException>(() => db.Execute(insert, new { record = "9", command = "Sales.Checkout", key = "", hash }));
        Assert.ThrowsAny<DbException>(() => db.Execute(insert, new { record = "9", command = "Sales.Checkout", key = "k1", hash = "short" }));
        Assert.Equal(3, db.QuerySingle<int>("SELECT count(*) FROM karu_command_request"));
    }

    [PostgresFact]
    public void Notification_checks_and_uniqueness_are_enforced_by_ddl()
    {
        using var fixture = Initialized();
        using var db = fixture.Provider.OpenConnection();
        Seed(db);
        db.Execute("INSERT INTO karu_notification_definition(qualified_name) VALUES('Catalogue.ProductAwaitsApproval')");
        db.Execute("INSERT INTO karu_notification_channel(name) VALUES('inApp')");
        db.Execute("INSERT INTO karu_notification_channel(name) VALUES('log')");
        Assert.ThrowsAny<DbException>(() => db.Execute("INSERT INTO karu_notification_channel(name) VALUES('inApp')"));
        Assert.ThrowsAny<DbException>(() => db.Execute("INSERT INTO karu_notification_definition(qualified_name) VALUES('Catalogue.ProductAwaitsApproval')"));
        const string notification = "INSERT INTO karu_notification(definition_id,recipient_id,entity_type_id,record_key,message_key,message_text,created_at) VALUES(1,1,@type,@record,'k','t','2026-01-01 00:00:00.123')";
        db.Execute(notification, new { type = (long?)null, record = (string?)null });
        db.Execute(notification, new { type = (long?)1, record = (string?)"9223372036854770000" });
        // The record link is both set or both empty.
        Assert.ThrowsAny<DbException>(() => db.Execute(notification, new { type = (long?)1, record = (string?)null }));
        Assert.ThrowsAny<DbException>(() => db.Execute(notification, new { type = (long?)null, record = (string?)"5" }));
        // Foreign keys: definition, recipient, entity type.
        Assert.ThrowsAny<DbException>(() => db.Execute("INSERT INTO karu_notification(definition_id,recipient_id,message_key,message_text,created_at) VALUES(99,1,'k','t','2026-01-01 00:00:00.123')"));
        Assert.ThrowsAny<DbException>(() => db.Execute("INSERT INTO karu_notification(definition_id,recipient_id,message_key,message_text,created_at) VALUES(1,99,'k','t','2026-01-01 00:00:00.123')"));
        Assert.Equal(2, db.QuerySingle<int>("SELECT count(*) FROM karu_notification"));

        const string delivery = "INSERT INTO karu_notification_delivery(notification_id,channel_id,status,attempts,next_attempt_at,sent_at) VALUES(@n,@c,@status,@attempts,@next,@sent)";
        var stamp = new DateTime(2026, 1, 1, 0, 0, 0, 123, DateTimeKind.Utc);
        db.Execute(delivery, new { n = 1, c = 1, status = "Sent", attempts = 1, next = (DateTime?)null, sent = (DateTime?)stamp });
        db.Execute(delivery, new { n = 1, c = 2, status = "Pending", attempts = 0, next = (DateTime?)stamp, sent = (DateTime?)null });
        db.Execute(delivery, new { n = 2, c = 1, status = "Failed", attempts = 5, next = (DateTime?)null, sent = (DateTime?)null });
        // One delivery per notification and channel.
        Assert.ThrowsAny<DbException>(() => db.Execute(delivery, new { n = 1, c = 2, status = "Pending", attempts = 0, next = (DateTime?)stamp, sent = (DateTime?)null }));
        // Unknown status.
        Assert.ThrowsAny<DbException>(() => db.Execute(delivery, new { n = 2, c = 2, status = "Queued", attempts = 0, next = (DateTime?)stamp, sent = (DateTime?)null }));
        // Sent needs sent_at, and only Sent has it.
        Assert.ThrowsAny<DbException>(() => db.Execute(delivery, new { n = 2, c = 2, status = "Sent", attempts = 1, next = (DateTime?)null, sent = (DateTime?)null }));
        Assert.ThrowsAny<DbException>(() => db.Execute(delivery, new { n = 2, c = 2, status = "Failed", attempts = 1, next = (DateTime?)null, sent = (DateTime?)stamp }));
        // Pending needs next_attempt_at.
        Assert.ThrowsAny<DbException>(() => db.Execute(delivery, new { n = 2, c = 2, status = "Pending", attempts = 0, next = (DateTime?)null, sent = (DateTime?)null }));
        // Attempts are never negative.
        Assert.ThrowsAny<DbException>(() => db.Execute(delivery, new { n = 2, c = 2, status = "Pending", attempts = -1, next = (DateTime?)stamp, sent = (DateTime?)null }));
        // Foreign keys: notification and channel.
        Assert.ThrowsAny<DbException>(() => db.Execute(delivery, new { n = 99, c = 2, status = "Pending", attempts = 0, next = (DateTime?)stamp, sent = (DateTime?)null }));
        Assert.ThrowsAny<DbException>(() => db.Execute(delivery, new { n = 2, c = 99, status = "Pending", attempts = 0, next = (DateTime?)stamp, sent = (DateTime?)null }));
        Assert.Equal(3, db.QuerySingle<int>("SELECT count(*) FROM karu_notification_delivery"));
        Assert.Equal(1, db.QuerySingle<int>("SELECT attempts FROM karu_notification_delivery WHERE status='Sent'"));
        Assert.Equal(0, db.QuerySingle<int>("SELECT attempts FROM karu_notification_delivery WHERE status='Pending'"));
        // Platform tables have no soft delete.
        foreach (var table in new[] { "karu_notification_channel", "karu_notification_definition", "karu_notification", "karu_notification_delivery" })
            Assert.DoesNotContain("deleted_at", fixture.Columns(db, table));
    }

    static Fixture Initialized()
    {
        var fixture = new Fixture();
        try { new PlatformMigrationRunner(fixture.Provider).Initialize(); return fixture; }
        catch { fixture.Dispose(); throw; }
    }

    static void Seed(DbConnection db)
    {
        db.Execute("INSERT INTO karu_user(subject,display_name,first_seen_at,last_seen_at) VALUES('dev:manager','Manager','2026-01-01 00:00:00.123','2026-01-01 00:00:00.123')");
        db.Execute("INSERT INTO karu_entity_type(qualified_name) VALUES('Catalogue.Product')");
        db.Execute("INSERT INTO karu_approval_definition(qualified_name,entity_type_id) VALUES('Catalogue.Review',1)");
        InsertRequest(db);
    }
    /// <summary>The record column of the approval request: <c>record_id</c> below platform migration 7, <c>record_key</c> from it on.</summary>
    static string RecordColumn(DbConnection db) => db.QuerySingle<int>("SELECT count(*) FROM information_schema.columns WHERE table_schema=current_schema() AND table_name='karu_approval_request' AND column_name='record_key'") > 0 ? "record_key" : "record_id";
    static void InsertRequest(DbConnection db) => db.Execute($"INSERT INTO karu_approval_request(definition_id,{RecordColumn(db)},status,model_commit,requested_by,requested_at,trigger_field,trigger_state) VALUES(1,'9223372036854770000','Pending','commit',1,'2026-01-01 00:00:00.123','status','Draft')");

    sealed class Override(IPlatformMigrationProvider inner, IReadOnlyList<PlatformScript> scripts) : IPlatformMigrationProvider
    {
        public IReadOnlyList<PlatformScript> Scripts => scripts;
        public string CreateJournal => inner.CreateJournal;
        public string ReadJournal => inner.ReadJournal;
        public string InsertJournal => inner.InsertJournal;
        public DbConnection OpenConnection() => inner.OpenConnection();
        public DbTransaction BeginInitialization(DbConnection connection) => inner.BeginInitialization(connection);
    }
    sealed class Fixture : IDisposable
    {
        readonly PgSchema schema = new();
        public IPlatformMigrationProvider Provider => schema.Provider.PlatformMigrations;
        public int TableCount(DbConnection db) => db.QuerySingle<int>("SELECT count(*) FROM information_schema.tables WHERE table_schema=current_schema()");
        public IEnumerable<string> Columns(DbConnection db, string table) => db.Query<string>("SELECT column_name FROM information_schema.columns WHERE table_schema=current_schema() AND table_name=@table", new { table });
        public void Dispose() => schema.Dispose();
    }
}
