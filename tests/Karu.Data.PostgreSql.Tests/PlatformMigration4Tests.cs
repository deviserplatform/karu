using System.Data.Common;
using Dapper;
using Karu.Data.Dialect;
using Karu.Data.Platform;
using Xunit;

namespace Karu.Data.PostgreSql.Tests;

/// <summary>Platform migration 4 (jobs and escalation): upgrade of existing history and the checks on the new columns.</summary>
public sealed class PlatformMigration4Tests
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
    const string AuditSql = "SELECT id || ':' || request_id || ':' || action || ':' || actor_kind || ':' || occurred_at FROM karu_approval_audit ORDER BY id";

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
        db.Execute($"INSERT INTO karu_approval_audit(request_id,assignment_id,action,actor_id,actor_kind,request_model_commit,execution_model_commit,occurred_at) VALUES(1,NULL,'Requested',1,'User','c1','c1',{At}),(1,NULL,'StepActivated',NULL,'System','c1','c1',{At}),(1,2,'Decided',2,'User','c1','c1',{At})");
    }

    [PostgresFact]
    public void Upgrade_with_history_keeps_rows_and_ids_defaults_sources_and_recreates_the_index()
    {
        using var fixture = new PgSchema();
        new PlatformMigrationRunner(new Partial(fixture.Provider.PlatformMigrations, 3)).Initialize();
        using var db = fixture.Open();
        SeedHistory(db);
        var before = db.Query<string>(AuditSql).ToArray();
        Assert.Equal(3, before.Length);

        new PlatformMigrationRunner(fixture.Provider.PlatformMigrations).Initialize();

        Assert.Equal([1, 2, 3, 4, 5, 6, 7], db.Query<int>("SELECT version FROM karu_platform_migrations ORDER BY version"));
        Assert.Equal(["Approver", "Approver"], db.Query<string>("SELECT source FROM karu_approval_assignment ORDER BY id"));
        Assert.Equal(1, db.QuerySingle<int>("SELECT count(*) FROM karu_approval_step WHERE escalate_after IS NULL AND escalate_role IS NULL AND escalate_at IS NULL AND escalated_at IS NULL"));
        Assert.Equal(before, db.Query<string>(AuditSql).ToArray());
        db.Execute($"INSERT INTO karu_approval_audit(request_id,action,actor_kind,request_model_commit,execution_model_commit,occurred_at) VALUES(1,'Escalated','System','c1','c1',{At})");
        Assert.Equal(4, db.QuerySingle<long>("SELECT max(id) FROM karu_approval_audit"));
        var indexes = db.Query<string>("SELECT indexname FROM pg_indexes WHERE schemaname=current_schema()").ToArray();
        Assert.Contains("ix_karu_approval_audit_request", indexes);
        Assert.Contains("ix_karu_approval_step_due", indexes);
        Assert.Contains("ix_karu_job_run_job", indexes);
        // The action CHECK keeps the name the design assumes (the unnamed column check of migration 1).
        Assert.Equal(1, db.QuerySingle<int>("SELECT count(*) FROM pg_constraint WHERE conname='karu_approval_audit_action_check' AND conrelid='karu_approval_audit'::regclass"));
    }

    [PostgresFact]
    public void Checks_on_new_columns_reject_bad_values_on_both_tables_and_accept_good_ones()
    {
        using var fixture = new PgSchema();
        new PlatformMigrationRunner(fixture.Provider.PlatformMigrations).Initialize();
        using var db = fixture.Open();
        SeedHistory(db);
        void Rejected(string sql) => Assert.ThrowsAny<DbException>(() => db.Execute(sql));
        void Accepted(string sql) => Assert.Equal(1, db.Execute(sql));
        const string Run = "INSERT INTO karu_job_run(job_name,started_at,finished_at,status,error_summary,model_commit) VALUES";

        Rejected("INSERT INTO karu_approval_assignment(step_id,approver_id,status,source) VALUES(1,3,'Pending','Delegate')");
        Accepted("INSERT INTO karu_approval_assignment(step_id,approver_id,status,source) VALUES(1,3,'Pending','Escalation')");
        Rejected($"INSERT INTO karu_approval_audit(request_id,action,actor_kind,request_model_commit,execution_model_commit,occurred_at) VALUES(1,'Reassigned','System','c1','c1',{At})");
        Accepted($"INSERT INTO karu_approval_audit(request_id,action,actor_kind,request_model_commit,execution_model_commit,occurred_at) VALUES(1,'Escalated','System','c1','c1',{At})");
        Rejected($"{Run}('j',{At},NULL,'Done',NULL,'c')");
        Rejected($"{Run}('j',{At},{At},'Running',NULL,'c')");
        Rejected($"{Run}('j',{At},NULL,'Failed','boom','c')");
        Rejected($"{Run}('j',{At},{At},'Succeeded','boom','c')");
        Rejected($"{Run}('j',{At},{At},'Failed','{new string('x', 1001)}','c')");
        Accepted($"{Run}('j',{At},{At},'Failed','{new string('x', 1000)}','c')");
        Accepted($"{Run}('j',{At},NULL,'Running',NULL,'c')");
        Accepted($"{Run}('j',{At},{At},'Succeeded',NULL,'c')");
        // Escalation snapshot: duration, role and due time travel together; escalated_at needs a due time.
        Rejected("UPDATE karu_approval_step SET escalate_after='P1D' WHERE id=1");
        Rejected($"UPDATE karu_approval_step SET escalate_after='P1D', escalate_role='Admin' WHERE id=1");
        Rejected($"UPDATE karu_approval_step SET escalate_role='Admin', escalate_at={At} WHERE id=1");
        Rejected($"UPDATE karu_approval_step SET escalated_at={At} WHERE id=1");
        Accepted($"UPDATE karu_approval_step SET escalate_after='P1D', escalate_role='Admin', escalate_at={At} WHERE id=1");
        Accepted($"UPDATE karu_approval_step SET escalated_at={At} WHERE id=1");
    }
}
