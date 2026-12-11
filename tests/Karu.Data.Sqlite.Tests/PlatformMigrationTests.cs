using Dapper;
using Karu.Data.Platform;
using Karu.Data.Sqlite;
using Xunit;

namespace Karu.Data.Sqlite.Tests;

public sealed class PlatformMigrationTests
{
    [Fact]
    public void Initialization_is_idempotent_and_callback_shares_rollback_boundary()
    {
        var path = Path.Combine(Path.GetTempPath(), $"karu-platform-{Guid.NewGuid():N}.db");
        try
        {
            var provider = new SqliteProvider(path);
            var runner = new PlatformMigrationRunner(provider.PlatformMigrations);
            runner.Initialize(); runner.Initialize();
            using (var db = provider.Connections.Open()) Assert.Equal(7, db.QuerySingle<int>("SELECT count(*) FROM karu_platform_migrations"));
            Assert.Throws<InvalidOperationException>(() => runner.Initialize((connection, transaction) =>
            {
                Dapper.SqlMapper.Execute(connection, "INSERT INTO karu_entity_type(qualified_name) VALUES('Rolled.Back')", transaction: transaction);
                throw new InvalidOperationException("callback");
            }));
            using (var db = provider.Connections.Open())
            {
                Assert.Equal(1, db.QuerySingle<int>("SELECT count(*) FROM sqlite_master WHERE type='table' AND name='karu_platform_migrations'"));
                Assert.Equal(0, db.QuerySingle<int>("SELECT count(*) FROM karu_entity_type"));
                runner.Initialize();
                Assert.Equal(7, db.QuerySingle<int>("SELECT count(*) FROM karu_platform_migrations"));
            }
        }
        finally { if (File.Exists(path)) File.Delete(path); }
    }

    [Fact]
    public void Failed_script_rolls_back_its_schema_and_platform_journal()
    {
        var path = Path.Combine(Path.GetTempPath(), $"karu-platform-failure-{Guid.NewGuid():N}.db");
        try
        {
            var provider = new SqliteProvider(path);
            var broken = new ScriptOverride(provider.PlatformMigrations, "CREATE TABLE half_created (id INTEGER); THIS IS NOT SQL;");
            Assert.ThrowsAny<System.Data.Common.DbException>(() => new PlatformMigrationRunner(broken).Initialize());
            using var db = provider.Connections.Open();
            Assert.Equal(0, db.QuerySingle<int>("SELECT count(*) FROM sqlite_master WHERE type='table' AND name IN ('karu_platform_migrations','half_created')"));
        }
        finally { if (File.Exists(path)) File.Delete(path); }
    }

    [Fact]
    public async Task Concurrent_initializers_serialize_without_duplicate_journal_entries()
    {
        var path = Path.Combine(Path.GetTempPath(), $"karu-platform-concurrent-{Guid.NewGuid():N}.db");
        try
        {
            using var start = new ManualResetEventSlim(false);
            Task Run() => Task.Run(() =>
            {
                var provider = new SqliteProvider(path);
                start.Wait();
                new PlatformMigrationRunner(provider.PlatformMigrations).Initialize();
            });
            var first = Run(); var second = Run(); start.Set();
            await Task.WhenAll(first, second);
            using var check = new SqliteProvider(path).Connections.Open();
            Assert.Equal(7, check.QuerySingle<int>("SELECT count(*) FROM karu_platform_migrations"));
        }
        finally { if (File.Exists(path)) File.Delete(path); }
    }

    [Fact]
    public void Platform_schema_enforces_pending_uniqueness_and_preserves_bigint_and_trigger_snapshot()
    {
        var path = Path.Combine(Path.GetTempPath(), $"karu-platform-{Guid.NewGuid():N}.db");
        try
        {
            var provider = new SqliteProvider(path);
            new PlatformMigrationRunner(provider.PlatformMigrations).Initialize();
            using var db = provider.Connections.Open();
            db.Execute("INSERT INTO karu_user(subject,display_name,first_seen_at,last_seen_at) VALUES('u','U','2026-01-01 00:00:00.123','2026-01-01 00:00:00.123')");
            db.Execute("INSERT INTO karu_entity_type(qualified_name) VALUES('Sales.Order')");
            db.Execute("INSERT INTO karu_approval_definition(qualified_name,entity_type_id) VALUES('Sales.OrderApproval',1)");
            const string recordId = "9223372036854770000";
            db.Execute("INSERT INTO karu_approval_request(definition_id,record_key,status,model_commit,requested_by,requested_at,trigger_field,trigger_state) VALUES(1,@record,'Pending','commit',1,'2026-01-01 00:00:00.123','status','Draft')", new { record = recordId });
            Assert.ThrowsAny<System.Data.Common.DbException>(() => db.Execute("INSERT INTO karu_approval_request(definition_id,record_key,status,model_commit,requested_by,requested_at,trigger_field,trigger_state) VALUES(1,@record,'Pending','commit',1,'2026-01-01 00:00:00.123','status','Draft')", new { record = recordId }));
            Assert.Equal(recordId, db.QuerySingle<string>("SELECT record_key FROM karu_approval_request"));
            Assert.Equal("status", db.QuerySingle<string>("SELECT trigger_field FROM karu_approval_request"));
            db.Execute("INSERT INTO karu_entity_type(qualified_name) VALUES('sales.order')");
            Assert.Equal(2, db.QuerySingle<int>("SELECT count(*) FROM karu_entity_type"));
            Assert.ThrowsAny<System.Data.Common.DbException>(() => db.Execute("INSERT INTO karu_approval_definition(qualified_name,entity_type_id) VALUES('Other.Missing',999)"));
            Assert.Equal("2026-01-01 00:00:00.123", db.QuerySingle<string>("SELECT requested_at FROM karu_approval_request"));
            Assert.ThrowsAny<System.Data.Common.DbException>(() => db.Execute("INSERT INTO karu_approval_request(definition_id,record_key,status,model_commit,requested_by,requested_at,trigger_field,trigger_state) VALUES(1,3,'Unknown','commit',1,'2026-01-01','status','Draft')"));
            Assert.ThrowsAny<System.Data.Common.DbException>(() => db.Execute("INSERT INTO karu_approval_step(request_id,step_no,step_name,rule,status,approver_kind,approver_role) VALUES(1,1,'Review','nonsense','Waiting','Role','Manager')"));
            Assert.ThrowsAny<System.Data.Common.DbException>(() => db.Execute("INSERT INTO karu_approval_step(request_id,step_no,step_name,rule,status,approver_kind,approver_role) VALUES(1,1,'Review','any','Waiting','Role',NULL)"));
            db.Execute("INSERT INTO karu_approval_step(request_id,step_no,step_name,rule,status,approver_kind,approver_role) VALUES(1,1,'Review','any','Active','Role','Manager')");
            db.Execute("INSERT INTO karu_approval_assignment(step_id,approver_id,status) VALUES(1,1,'Pending')");
            Assert.ThrowsAny<System.Data.Common.DbException>(() => db.Execute("INSERT INTO karu_approval_assignment(step_id,approver_id,status) VALUES(1,1,'Pending')"));
            Assert.ThrowsAny<System.Data.Common.DbException>(() => db.Execute("INSERT INTO karu_approval_step(request_id,step_no,step_name,rule,status,approver_kind,approver_role) VALUES(1,2,'Bad source','any','Waiting','Resolver','Manager')"));
            Assert.DoesNotContain(db.Query("PRAGMA table_info('karu_user')"), row => (string)row.name == "deleted_at");
        }
        finally { if (File.Exists(path)) File.Delete(path); }
    }

    private sealed class ScriptOverride(IPlatformMigrationProvider inner, string sql) : IPlatformMigrationProvider
    {
        public IReadOnlyList<PlatformScript> Scripts { get; } = [new(1, "test.sql", sql)];
        public string CreateJournal => inner.CreateJournal;
        public string ReadJournal => inner.ReadJournal;
        public string InsertJournal => inner.InsertJournal;
        public System.Data.Common.DbConnection OpenConnection() => inner.OpenConnection();
        public System.Data.Common.DbTransaction BeginInitialization(System.Data.Common.DbConnection connection) => inner.BeginInitialization(connection);
    }
}
