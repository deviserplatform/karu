using Dapper;
using Karu.Data.Platform;
using Xunit;

namespace Karu.Data.PostgreSql.Tests;

public sealed class PlatformMigrationTests
{
    [PostgresFact]
    public async Task Concurrent_initializers_share_one_platform_migration()
    {
        using var schema = new PgSchema();
        var start = new ManualResetEventSlim(false);
        Task Run() => Task.Run(() =>
        {
            var provider = schema.NewProvider();
            start.Wait();
            new PlatformMigrationRunner(provider.PlatformMigrations).Initialize();
        });
        var first = Run(); var second = Run(); start.Set();
        await Task.WhenAll(first, second);
        using var db = schema.Open();
        Assert.Equal(7, db.QuerySingle<int>("SELECT count(*) FROM karu_platform_migrations"));
    }

    [PostgresFact]
    public void Callback_and_failed_script_roll_back_schema_journal_and_registry_changes()
    {
        using var schema = new PgSchema();
        var provider = schema.Provider;
        Assert.Throws<InvalidOperationException>(() => new PlatformMigrationRunner(provider.PlatformMigrations).Initialize((connection, transaction) =>
        {
            connection.Execute("INSERT INTO karu_entity_type(qualified_name) VALUES('Rolled.Back')", transaction: transaction);
            throw new InvalidOperationException("callback");
        }));
        using (var db = schema.Open())
        {
            Assert.Equal(0, db.QuerySingle<int>("SELECT count(*) FROM information_schema.tables WHERE table_schema=current_schema() AND table_name='karu_platform_migrations'"));
        }
        var failed = new ScriptOverride(provider.PlatformMigrations, "CREATE TABLE half_created (id integer); THIS IS NOT SQL;");
        Assert.ThrowsAny<System.Data.Common.DbException>(() => new PlatformMigrationRunner(failed).Initialize());
        using (var db = schema.Open())
            Assert.Equal(0, db.QuerySingle<int>("SELECT count(*) FROM information_schema.tables WHERE table_schema=current_schema() AND table_name IN ('karu_platform_migrations','half_created')"));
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

    [PostgresFact]
    public void Platform_initialization_runs_transactionally_and_repeats_on_real_postgresql()
    {
        using var schema = new PgSchema();
        var provider = schema.Provider;
        var runner = new PlatformMigrationRunner(provider.PlatformMigrations);
        runner.Initialize(); runner.Initialize();
        using var db = schema.Open();
        Assert.Equal(7, db.QuerySingle<int>("SELECT count(*) FROM karu_platform_migrations"));
        db.Execute("INSERT INTO karu_user(subject,display_name,first_seen_at,last_seen_at) VALUES('Case','Name','2026-01-01T00:00:00.123Z','2026-01-01T00:00:00.123Z')");
        db.Execute("INSERT INTO karu_entity_type(qualified_name) VALUES('Sales.Order')");
        db.Execute("INSERT INTO karu_approval_definition(qualified_name,entity_type_id) VALUES('Sales.OrderApproval',1)");
        db.Execute("INSERT INTO karu_approval_request(definition_id,record_key,status,model_commit,requested_by,requested_at,trigger_field,trigger_state) VALUES(1,'9223372036854770000','Pending','commit',1,'2026-01-01T00:00:00.123Z','status','Draft')");
        Assert.Equal("9223372036854770000", db.QuerySingle<string>("SELECT record_key FROM karu_approval_request"));
        db.Execute("INSERT INTO karu_entity_type(qualified_name) VALUES('sales.order')");
        Assert.Equal(2, db.QuerySingle<int>("SELECT count(*) FROM karu_entity_type"));
        Assert.ThrowsAny<System.Data.Common.DbException>(() => db.Execute("INSERT INTO karu_approval_definition(qualified_name,entity_type_id) VALUES('Other.Missing',999)"));
        Assert.Equal(123, db.QuerySingle<int>("SELECT mod(date_part('milliseconds', requested_at)::int, 1000) FROM karu_approval_request"));
        Assert.ThrowsAny<System.Data.Common.DbException>(() => db.Execute("INSERT INTO karu_approval_request(definition_id,record_key,status,model_commit,requested_by,requested_at,trigger_field,trigger_state) VALUES(1,'9223372036854770000','Pending','commit',1,now(),'status','Draft')"));
        Assert.ThrowsAny<System.Data.Common.DbException>(() => db.Execute("INSERT INTO karu_approval_request(definition_id,record_key,status,model_commit,requested_by,requested_at,trigger_field,trigger_state) VALUES(1,3,'Unknown','commit',1,now(),'status','Draft')"));
        Assert.ThrowsAny<System.Data.Common.DbException>(() => db.Execute("INSERT INTO karu_approval_step(request_id,step_no,step_name,rule,status,approver_kind,approver_role) VALUES(1,1,'Bad rule','none','Waiting','Role','Manager')"));
        Assert.ThrowsAny<System.Data.Common.DbException>(() => db.Execute("INSERT INTO karu_approval_step(request_id,step_no,step_name,rule,status,approver_kind,approver_role) VALUES(1,1,'Bad source','any','Waiting','Role',NULL)"));

    }
}
