using Karu.Extensions.Sdk;
using System.Data.Common;
using Dapper;
using Karu.Data.Approvals;

namespace Karu.Data.PostgreSql.Tests;

public sealed class ApprovalAuditTests
{
    private static readonly DateTime Now = new(2026, 1, 2, 3, 4, 5, 678, DateTimeKind.Utc);
    private static ApprovalAuditEntry Entry(ApprovalRepositoryFixture db, long request, string action = "Requested", long? assignment = null) =>
        new(request, assignment, action, db.UserId, "User", null, null, null, action == "Decided" ? "  decision\n保留  " : null,
            "starting-commit", "running-commit", Now.AddTicks(9999));

    [PostgresFact]
    public void Append_and_read_preserve_order_actor_commits_comment_targets_and_utc_milliseconds()
    {
        using var db = new ApprovalRepositoryFixture();
        using var connection = db.Open();
        var repo = new ApprovalRepository(db.Provider);
        var writer = new ApprovalAuditWriter(db.Provider);
        using var tx = connection.BeginTransaction();
        var request = repo.CreateRequest(connection, tx, ApprovalRepositoryTests.Request(db), ApprovalRepositoryTests.Steps);
        var step = repo.Steps(connection, tx, request)[0];
        var assignment = repo.AddAssignment(connection, tx, step.Id, db.UserId);
        string[] actions = ["Requested", "StepActivated", "StepSkipped", "Decided", "Completed", "Cancelled", "CommandExecuted", "RecordCreated", "RecordUpdated", "RecordDeleted"];
        var ids = new List<long>();
        foreach (var action in actions)
        {
            var entry = Entry(db, request, action, action == "Decided" ? assignment : null);
            if (action is "CommandExecuted" or "RecordCreated" or "RecordUpdated" or "RecordDeleted")
                entry = entry with { ActorKind = "System", CommandName = "Catalogue.Complete", TargetEntityTypeId = db.EntityId, TargetRecordId = 9876543210123 };
            ids.Add(writer.Append(connection, tx, entry));
        }
        var stored = writer.ReadForRequest(connection, tx, request);
        Assert.Equal(ids, stored.Select(row => row.Id));
        Assert.Equal(actions, stored.Select(row => row.Entry.Action));
        Assert.All(stored, row =>
        {
            Assert.Equal(db.UserId, row.Entry.ActorId);
            Assert.Equal("starting-commit", row.Entry.RequestModelCommit);
            Assert.Equal("running-commit", row.Entry.ExecutionModelCommit);
            Assert.Equal(Now, row.Entry.OccurredAt);
            Assert.Equal(DateTimeKind.Utc, row.Entry.OccurredAt.Kind);
        });
        Assert.Equal("  decision\n保留  ", stored[3].Entry.Comment);
        Assert.Equal("System", stored[6].Entry.ActorKind);
        Assert.Equal("Catalogue.Complete", stored[6].Entry.CommandName);
        Assert.Equal(RecordKey.Of(9876543210123), stored[6].Entry.TargetRecordId);
        var automatic = Entry(db, request, "Completed") with { ActorId = null, ActorKind = "System" };
        writer.Append(connection, tx, automatic);
        Assert.Null(writer.ReadForRequest(connection, tx, request).Last().Entry.ActorId);
        Assert.Equal(new[] { "RequestId", "AssignmentId", "Action", "ActorId", "ActorKind", "CommandName", "TargetEntityTypeId", "TargetRecordId", "Comment", "RequestModelCommit", "ExecutionModelCommit", "OccurredAt" }, typeof(ApprovalAuditEntry).GetProperties().Select(p => p.Name));
        tx.Rollback();
        Assert.Equal(0, connection.QuerySingle<int>("SELECT count(*) FROM karu_approval_audit"));
    }

    [PostgresFact]
    public void Injected_audit_failure_rolls_back_lifecycle_command_and_business_work_preserving_prior_decision_then_retry_commits()
    {
        using var db = new ApprovalRepositoryFixture();
        using var connection = db.Open();
        var repo = new ApprovalRepository(db.Provider);
        var writer = new ApprovalAuditWriter(db.Provider);
        connection.Execute("CREATE TABLE business_marker (id BIGINT PRIMARY KEY, value TEXT); INSERT INTO business_marker(id,value) VALUES (1,'Before')");
        long request, step, pending, earlier;
        using (var tx = connection.BeginTransaction())
        {
            request = repo.CreateRequest(connection, tx, ApprovalRepositoryTests.Request(db), ApprovalRepositoryTests.Steps);
            step = repo.Steps(connection, tx, request)[0].Id;
            repo.TransitionStep(connection, tx, step, "Waiting", "Active", Now);
            earlier = repo.AddAssignment(connection, tx, step, db.OtherUserId);
            pending = repo.AddAssignment(connection, tx, step, db.UserId);
            repo.DecideAssignment(connection, tx, earlier, "Approved", "Earlier preserved", Now);
            writer.Append(connection, tx, Entry(db, request));
            writer.Append(connection, tx, Entry(db, request, "Decided", earlier) with { ActorId = db.OtherUserId });
            tx.Commit();
        }
        connection.Execute("CREATE FUNCTION fail_audit() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN IF NEW.action='CommandExecuted' THEN RAISE EXCEPTION 'injected audit failure'; END IF; RETURN NEW; END $$; CREATE TRIGGER fail_audit BEFORE INSERT ON karu_approval_audit FOR EACH ROW EXECUTE FUNCTION fail_audit()");
        void Complete(DbTransaction tx)
        {
            Assert.True(repo.DecideAssignment(connection, tx, pending, "Approved", "Current", Now));
            Assert.True(repo.TransitionStep(connection, tx, step, "Active", "Approved", Now));
            Assert.True(repo.TransitionRequest(connection, tx, request, "Pending", "Approved", Now));
            connection.Execute("UPDATE business_marker SET value='After' WHERE id=1", transaction: tx);
            writer.Append(connection, tx, Entry(db, request, "Decided", pending));
            writer.Append(connection, tx, Entry(db, request, "CommandExecuted") with { ActorKind = "System", CommandName = "Catalogue.Complete", TargetEntityTypeId = db.EntityId, TargetRecordId = 9876543210123 });
        }
        using (var tx = connection.BeginTransaction())
        {
            Assert.ThrowsAny<DbException>(() => Complete(tx));
            tx.Rollback(); // PostgreSQL is aborted: no read occurs before rollback.
        }
        using (var tx = connection.BeginTransaction())
        {
            Assert.Equal("Pending", repo.GetAssignment(connection, tx, pending)!.Status);
            Assert.Null(repo.GetAssignment(connection, tx, pending)!.Comment);
            Assert.Equal("Approved", repo.GetAssignment(connection, tx, earlier)!.Status);
            Assert.Equal("Earlier preserved", repo.GetAssignment(connection, tx, earlier)!.Comment);
            Assert.Equal("Active", repo.GetStep(connection, tx, step)!.Status);
            Assert.Equal("Pending", repo.GetRequest(connection, tx, request)!.Status);
            Assert.Equal(2, writer.ReadForRequest(connection, tx, request).Count);
            Assert.Equal("Before", connection.QuerySingle<string>("SELECT value FROM business_marker", transaction: tx));
            tx.Commit();
        }
        connection.Execute("DROP TRIGGER fail_audit ON karu_approval_audit; DROP FUNCTION fail_audit()");
        using (var tx = connection.BeginTransaction()) { Complete(tx); tx.Commit(); }
        using (var tx = connection.BeginTransaction())
        {
            Assert.Equal("Approved", repo.GetRequest(connection, tx, request)!.Status);
            Assert.Equal("Approved", repo.GetAssignment(connection, tx, pending)!.Status);
            Assert.Equal("After", connection.QuerySingle<string>("SELECT value FROM business_marker", transaction: tx));
            Assert.Equal(4, writer.ReadForRequest(connection, tx, request).Count);
            tx.Commit();
        }
    }

    [PostgresFact]
    public void Audit_rejects_mismatched_scope_targets_cross_request_assignment_and_unattributed_user()
    {
        using var db = new ApprovalRepositoryFixture();
        using var connection = db.Open();
        using var other = db.Open();
        var repo = new ApprovalRepository(db.Provider);
        var writer = new ApprovalAuditWriter(db.Provider);
        using var tx = connection.BeginTransaction();
        var request = repo.CreateRequest(connection, tx, ApprovalRepositoryTests.Request(db), ApprovalRepositoryTests.Steps);
        var second = repo.CreateRequest(connection, tx, ApprovalRepositoryTests.Request(db, 2), ApprovalRepositoryTests.Steps);
        var assignment = repo.AddAssignment(connection, tx, repo.Steps(connection, tx, request)[0].Id, db.UserId);
        Assert.Throws<ArgumentException>(() => writer.Append(other, tx, Entry(db, request)));
        Assert.Throws<ArgumentException>(() => writer.Append(connection, tx, Entry(db, request) with { TargetEntityTypeId = db.EntityId }));
        Assert.Throws<ArgumentException>(() => writer.Append(connection, tx, Entry(db, request) with { ActorId = null }));
        Assert.Throws<ArgumentException>(() => writer.Append(connection, tx, Entry(db, second, "Decided", assignment)));
        Assert.Empty(writer.ReadForRequest(connection, tx, request));
        Assert.Empty(writer.ReadForRequest(connection, tx, second));
        tx.Rollback();
    }
}
