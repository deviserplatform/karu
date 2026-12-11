using System.Data.Common;
using Dapper;
using Karu.Data.Dialect;
using Karu.Data.Platform;
using Xunit;

namespace Karu.Data.PostgreSql.Tests;

/// <summary>Platform migration 5 (stored user roles): upgrade of existing history and the checks on karu_user_role.</summary>
public sealed class PlatformMigration5Tests
{
    sealed class Partial(IPlatformMigrationProvider inner, int upTo) : IPlatformMigrationProvider
    {
        public IReadOnlyList<PlatformScript> Scripts => inner.Scripts.Where(script => script.Version <= upTo).ToArray();
        public string CreateJournal => inner.CreateJournal;
        public string ReadJournal => inner.ReadJournal;
        public string InsertJournal => inner.InsertJournal;
        public DbConnection OpenConnection() => inner.OpenConnection();
        public DbTransaction BeginInitialization(DbConnection connection) => inner.BeginInitialization(connection);
    }

    const string At = "'2026-01-01 00:00:00.123'";
    static readonly string[] Tables =
    [
        "karu_user", "karu_entity_type", "karu_approval_definition", "karu_approval_request", "karu_approval_step",
        "karu_approval_assignment", "karu_approval_audit", "karu_notification_definition", "karu_notification", "karu_platform_migrations"
    ];

    /// <summary>The record column of the approval request: <c>record_id</c> below platform migration 7, <c>record_key</c> from it on.</summary>
    static string RecordColumn(DbConnection db) => db.QuerySingle<int>("SELECT count(*) FROM information_schema.columns WHERE table_schema=current_schema() AND table_name='karu_approval_request' AND column_name='record_key'") > 0 ? "record_key" : "record_id";

    static void SeedHistory(DbConnection db)
    {
        db.Execute($"INSERT INTO karu_user(subject,display_name,first_seen_at,last_seen_at) VALUES('dev:a','A',{At},{At}),('dev:b','B',{At},{At}),('dev:c','C',{At},{At})");
        db.Execute("INSERT INTO karu_entity_type(qualified_name) VALUES('Catalogue.Product')");
        db.Execute("INSERT INTO karu_approval_definition(qualified_name,entity_type_id) VALUES('Catalogue.Review',1)");
        db.Execute($"INSERT INTO karu_approval_request(definition_id,{RecordColumn(db)},status,model_commit,requested_by,requested_at,trigger_field,trigger_state) VALUES(1,'7','Pending','c1',1,{At},'status','Draft')");
        db.Execute("INSERT INTO karu_approval_step(request_id,step_no,step_name,rule,status,approver_kind,approver_role) VALUES(1,1,'Manager','any','Active','Role','Manager')");
        db.Execute("INSERT INTO karu_approval_assignment(step_id,approver_id,status) VALUES(1,1,'Pending'),(1,2,'Approved')");
        db.Execute($"INSERT INTO karu_approval_audit(request_id,assignment_id,action,actor_id,actor_kind,request_model_commit,execution_model_commit,occurred_at) VALUES(1,NULL,'Requested',1,'User','c1','c1',{At}),(1,2,'Decided',2,'User','c1','c1',{At})");
        db.Execute("INSERT INTO karu_notification_definition(qualified_name) VALUES('Catalogue.Assigned')");
        db.Execute($"INSERT INTO karu_notification(definition_id,recipient_id,message_key,message_text,created_at) VALUES(1,1,'k','text',{At})");
    }

    static string[] Snapshot(DbConnection db, string table) =>
        db.Query($"SELECT * FROM {table} ORDER BY 1, 2").Cast<IDictionary<string, object?>>()
            .Select(row => string.Join("|", row.Select(pair => pair.Key + "=" + pair.Value))).ToArray();

    [PostgresFact]
    public void Upgrade_with_history_adds_an_empty_role_table_and_changes_no_row()
    {
        using var fixture = new PgSchema();
        new PlatformMigrationRunner(new Partial(fixture.Provider.PlatformMigrations, 4)).Initialize();
        using var db = fixture.Open();
        SeedHistory(db);
        Assert.Equal(0, db.QuerySingle<int>("SELECT count(*) FROM information_schema.tables WHERE table_schema=current_schema() AND table_name='karu_user_role'"));
        var before = Tables.ToDictionary(table => table, table => Snapshot(db, table));
        Assert.Equal(4, before["karu_platform_migrations"].Length);

        new PlatformMigrationRunner(fixture.Provider.PlatformMigrations).Initialize();

        Assert.Equal([1, 2, 3, 4, 5, 6, 7], db.Query<int>("SELECT version FROM karu_platform_migrations ORDER BY version"));
        Assert.Equal(0, db.QuerySingle<int>("SELECT count(*) FROM karu_user_role"));
        foreach (var table in Tables.Where(table => table != "karu_platform_migrations"))
            Assert.Equal(before[table].Select(row => row.Replace("record_id=", "record_key=")), Snapshot(db, table));
        Assert.Equal(before["karu_platform_migrations"], Snapshot(db, "karu_platform_migrations").Take(4));
        Assert.Contains("ix_karu_user_role_role", db.Query<string>("SELECT indexname FROM pg_indexes WHERE schemaname=current_schema()").ToArray());
    }
    static void Rejected(DbConnection db, string sql) => Assert.ThrowsAny<DbException>(() => db.Execute(sql));

    [PostgresFact]
    public void System_and_empty_roles_are_refused_by_the_table_and_case_is_kept()
    {
        using var fixture = new PgSchema();
        new PlatformMigrationRunner(fixture.Provider.PlatformMigrations).Initialize();
        using var db = fixture.Open();
        SeedHistory(db);
        Rejected(db, "INSERT INTO karu_user_role(user_id,role) VALUES(1,'System')");
        Rejected(db, "INSERT INTO karu_user_role(user_id,role) VALUES(1,'')");
        Rejected(db, "INSERT INTO karu_user_role(user_id,role) VALUES(1,NULL)");
        Rejected(db, "INSERT INTO karu_user_role(user_id,role) VALUES(999,'Manager')");
        Assert.Equal(0, db.QuerySingle<int>("SELECT count(*) FROM karu_user_role"));
        Assert.Equal(1, db.Execute("INSERT INTO karu_user_role(user_id,role) VALUES(1,'Manager')"));
        Rejected(db, "INSERT INTO karu_user_role(user_id,role) VALUES(1,'Manager')");
        Assert.Equal(1, db.Execute("INSERT INTO karu_user_role(user_id,role) VALUES(1,'manager')"));
        Assert.Equal(1, db.Execute("INSERT INTO karu_user_role(user_id,role) VALUES(1,'system')"));
        Assert.Equal(1, db.QuerySingle<int>("SELECT count(*) FROM karu_user_role WHERE role='Manager'"));
        Rejected(db, "DELETE FROM karu_user WHERE id=1");
    }
}
