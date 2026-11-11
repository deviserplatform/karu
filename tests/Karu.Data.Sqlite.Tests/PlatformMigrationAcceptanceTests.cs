using System.Data.Common;
using Dapper;
using Karu.Data.Platform;
using Xunit;

namespace Karu.Data.Sqlite.Tests;

public sealed class PlatformMigrationAcceptanceTests
{
    [Fact]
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

    [Fact]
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
        Assert.Equal(2, check.QuerySingle<int>("SELECT count(*) FROM karu_platform_migrations"));
        Assert.Equal(0, check.QuerySingle<int>("SELECT count(*) FROM karu_entity_type"));
    }

    [Fact]
    public void Changed_applied_script_name_and_checksum_are_refused_without_callback_or_mutation()
    {
        using var fixture = new Fixture();
        new PlatformMigrationRunner(fixture.Provider).Initialize();
        Assert.Equal([1, 2], fixture.Provider.Scripts.Select(item => item.Version));
        // Either applied script (the audit migration is version 2) refuses a changed name or checksum.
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

    [Fact]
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
        Assert.Equal(3, db.QuerySingle<int>("SELECT count(*) FROM karu_platform_migrations"));
        Assert.Equal("future-checksum", db.QuerySingle<string>("SELECT checksum FROM karu_platform_migrations WHERE version=99"));
    }

    [Fact]
    public void Later_script_failure_rolls_back_every_new_version_and_journal_row()
    {
        using var fixture = new Fixture();
        var scripts = fixture.Provider.Scripts.Concat([new PlatformScript(3, "0003_broken.sql", "INVALID_SECOND_SCRIPT;")]).ToArray();
        Assert.ThrowsAny<DbException>(() => new PlatformMigrationRunner(new Override(fixture.Provider, scripts)).Initialize());
        using var db = fixture.Provider.OpenConnection();
        Assert.Equal(0, fixture.TableCount(db));
    }

    [Fact]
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

    [Fact]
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

    [Fact]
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

    [Fact]
    public void Generated_platform_ids_exceed_32_bits_and_bound_timestamps_keep_precision()
    {
        using var fixture = Initialized();
        using var db = fixture.Provider.OpenConnection();
        db.Execute("INSERT INTO sqlite_sequence(name,seq) VALUES('karu_user',4294967296)");
        var insert = PlatformSqlBuilder.Insert(new("karu_user", new Dictionary<string, object?>
        {
            ["subject"] = "dev:large", ["display_name"] = "Large", ["first_seen_at"] = "2026-01-01 00:00:00.123", ["last_seen_at"] = "2026-01-01 00:00:00.123",
        }));
        var id = db.QuerySingle<long>(insert.Sql, insert.Parameters);
        Assert.Equal(4294967297L, id);
        Assert.Equal("2026-01-01 00:00:00.123", db.QuerySingle<string>("SELECT first_seen_at FROM karu_user"));
    }

    [Fact]
    public void Fresh_database_lists_versions_1_and_2_with_both_audit_tables_and_indexes()
    {
        using var fixture = Initialized();
        using var db = fixture.Provider.OpenConnection();
        Assert.Equal([1, 2], db.Query<int>("SELECT version FROM karu_platform_migrations ORDER BY version"));
        Assert.Equal(["0001_approvals.sql", "0002_audit.sql"], db.Query<string>("SELECT name FROM karu_platform_migrations ORDER BY version"));
        Assert.Equal(["karu_audit_change", "karu_audit_entry"], db.Query<string>("SELECT name FROM sqlite_master WHERE type='table' AND name LIKE 'karu_audit_%' ORDER BY name"));
        Assert.Equal(["ix_karu_audit_entry_actor", "ix_karu_audit_entry_cause", "ix_karu_audit_entry_record"], db.Query<string>("SELECT name FROM sqlite_master WHERE type='index' AND name LIKE 'ix_karu_audit_%' ORDER BY name"));
    }

    [Fact]
    public void Existing_approval_tables_only_run_migration_2_and_keep_their_rows()
    {
        using var fixture = new Fixture();
        var first = fixture.Provider.Scripts.Where(script => script.Version == 1).ToArray();
        new PlatformMigrationRunner(new Override(fixture.Provider, first)).Initialize();
        using var db = fixture.Provider.OpenConnection();
        Seed(db);
        Assert.Empty(db.Query<string>("SELECT name FROM sqlite_master WHERE type='table' AND name LIKE 'karu_audit_%' ORDER BY name"));
        var before = db.Query<string>("SELECT version || ':' || checksum FROM karu_platform_migrations").Single();
        var counts = new[] { "karu_user", "karu_entity_type", "karu_approval_definition", "karu_approval_request" }.Select(table => db.QuerySingle<int>($"SELECT count(*) FROM {table}")).ToArray();
        var requested = db.QuerySingle<string>("SELECT status || record_id FROM karu_approval_request");
        new PlatformMigrationRunner(fixture.Provider).Initialize();
        Assert.Equal([1, 2], db.Query<int>("SELECT version FROM karu_platform_migrations ORDER BY version"));
        Assert.Equal(before, db.Query<string>("SELECT version || ':' || checksum FROM karu_platform_migrations WHERE version=1").Single());
        Assert.Equal(["karu_audit_change", "karu_audit_entry"], db.Query<string>("SELECT name FROM sqlite_master WHERE type='table' AND name LIKE 'karu_audit_%' ORDER BY name"));
        Assert.Equal(counts, new[] { "karu_user", "karu_entity_type", "karu_approval_definition", "karu_approval_request" }.Select(table => db.QuerySingle<int>($"SELECT count(*) FROM {table}")).ToArray());
        Assert.Equal(requested, db.QuerySingle<string>("SELECT status || record_id FROM karu_approval_request"));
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
    static void InsertRequest(DbConnection db) => db.Execute("INSERT INTO karu_approval_request(definition_id,record_id,status,model_commit,requested_by,requested_at,trigger_field,trigger_state) VALUES(1,9223372036854770000,'Pending','commit',1,'2026-01-01 00:00:00.123','status','Draft')");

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
        readonly string path = Path.Combine(Path.GetTempPath(), "karu-platform-acceptance-" + Guid.NewGuid().ToString("N") + ".db");
        public IPlatformMigrationProvider Provider { get; }
        public Fixture() => Provider = new Karu.Data.Sqlite.SqliteProvider(path).PlatformMigrations;
        public int TableCount(DbConnection db) => db.QuerySingle<int>("SELECT count(*) FROM sqlite_master WHERE type='table' AND name NOT LIKE 'sqlite_%'");
        public IEnumerable<string> Columns(DbConnection db, string table) => db.Query($"PRAGMA table_info('{table}')").Select(row => (string)row.name);
        public void Dispose() { if (File.Exists(path)) File.Delete(path); }
    }
}
