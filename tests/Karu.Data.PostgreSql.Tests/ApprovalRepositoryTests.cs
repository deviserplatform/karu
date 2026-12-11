using Karu.Extensions.Sdk;
using System.Data.Common;
using Dapper;
using Karu.Data.Approvals;
using Karu.Data.Platform;

namespace Karu.Data.PostgreSql.Tests;

public sealed class ApprovalRepositoryTests
{
    private static readonly DateTime Now = new(2026, 1, 2, 3, 4, 5, 678, DateTimeKind.Utc);
    internal static ApprovalRequestCreate Request(ApprovalRepositoryFixture db, long record = 9876543210123) =>
        new(db.DefinitionId, record, "Pending", "commit-A", db.UserId, Now.AddTicks(9999), "status", "Draft");
    internal static readonly ApprovalStepCreate[] Steps = [new(2, "Finance", "atLeast 2", "Resolver", null), new(1, "Manager", "any", "Role", "Manager")];

    [PostgresFact]
    public void Caller_owned_request_snapshots_and_assignments_round_trip_then_rollback_together()
    {
        using var db = new ApprovalRepositoryFixture();
        using var connection = db.Open();
        var repo = new ApprovalRepository(db.Provider);
        using (var tx = connection.BeginTransaction())
        {
            var id = repo.CreateRequest(connection, tx, Request(db), Steps);
            var request = repo.GetRequest(connection, tx, id)!;
            Assert.Equal(RecordKey.Of(9876543210123), request.RecordId);
            Assert.Equal(Now, request.RequestedAt);
            Assert.Equal(DateTimeKind.Utc, request.RequestedAt.Kind);
            Assert.Equal("commit-A", request.ModelCommit);
            Assert.Equal("status", request.TriggerField);
            Assert.Equal("Draft", request.TriggerState);
            Assert.Null(request.CompletedAt);
            var steps = repo.Steps(connection, tx, id);
            Assert.Equal(new[] { 1, 2 }, steps.Select(s => s.StepNo));
            Assert.Equal(new[] { "Waiting", "Waiting" }, steps.Select(s => s.Status));
            Assert.Equal("Role", steps[0].ApproverKind);
            Assert.Equal("Manager", steps[0].ApproverRole);
            Assert.Equal("atLeast 2", steps[1].Rule);
            Assert.Null(steps[1].ApproverRole);
            var a = repo.AddAssignment(connection, tx, steps[0].Id, db.UserId);
            var b = repo.AddAssignment(connection, tx, steps[0].Id, db.OtherUserId);
            Assert.NotEqual(a, b);
            Assert.Equal(new[] { a, b }, repo.Assignments(connection, tx, steps[0].Id).Select(x => x.Id));
            Assert.Equal(a, Assert.Single(repo.AssignmentsForUser(connection, tx, db.UserId)).Id);
            Assert.Equal(db.OtherUserId, repo.GetAssignment(connection, tx, b)!.ApproverId);
            Assert.Equal(id, Assert.Single(repo.Requests(connection, tx, db.DefinitionId, request.RecordId, "Pending")).Id);
            tx.Rollback();
        }
        Assert.Equal(0, connection.QuerySingle<int>("SELECT count(*) FROM karu_approval_request"));
        Assert.Equal(0, connection.QuerySingle<int>("SELECT count(*) FROM karu_approval_step"));
        Assert.Equal(0, connection.QuerySingle<int>("SELECT count(*) FROM karu_approval_assignment"));
    }

    [PostgresFact]
    public void Guarded_transitions_preserve_snapshots_decisions_history_and_exact_comment()
    {
        using var db = new ApprovalRepositoryFixture();
        using var connection = db.Open();
        var repo = new ApprovalRepository(db.Provider);
        using var tx = connection.BeginTransaction();
        var request = repo.CreateRequest(connection, tx, Request(db), Steps);
        var steps = repo.Steps(connection, tx, request);
        var step = steps[0].Id;
        Assert.True(repo.TransitionStep(connection, tx, step, "Waiting", "Active", Now));
        Assert.False(repo.TransitionStep(connection, tx, step, "Waiting", "Active", Now));
        var a = repo.AddAssignment(connection, tx, step, db.UserId);
        var b = repo.AddAssignment(connection, tx, step, db.OtherUserId);
        const string comment = "  O'Brien\n保留  ";
        Assert.True(repo.DecideAssignment(connection, tx, a, "Approved", comment, Now));
        Assert.False(repo.DecideAssignment(connection, tx, a, "Rejected", "overwrite", Now.AddDays(1)));
        Assert.Equal(1, repo.CancelAssignments(connection, tx, step));
        Assert.Equal(0, repo.CancelAssignments(connection, tx, step));
        Assert.Equal(comment, repo.GetAssignment(connection, tx, a)!.Comment);
        Assert.Equal(Now, repo.GetAssignment(connection, tx, a)!.DecidedAt);
        Assert.Equal("Cancelled", repo.GetAssignment(connection, tx, b)!.Status);
        Assert.Null(repo.GetAssignment(connection, tx, b)!.DecidedAt);
        Assert.True(repo.TransitionStep(connection, tx, step, "Active", "Approved", Now));
        Assert.False(repo.TransitionStep(connection, tx, step, "Active", "Cancelled", Now));
        Assert.True(repo.TransitionStep(connection, tx, steps[1].Id, "Waiting", "Skipped", Now));
        Assert.True(repo.TransitionRequest(connection, tx, request, "Pending", "Approved", Now));
        Assert.False(repo.TransitionRequest(connection, tx, request, "Pending", "Cancelled", Now));
        Assert.False(repo.TransitionRequest(connection, tx, request, "Approved", "Cancelled", Now));
        Assert.Equal("Approved", repo.GetRequest(connection, tx, request)!.Status);
        Assert.Equal(Now, repo.GetRequest(connection, tx, request)!.CompletedAt);
        Assert.Equal(Now, repo.GetStep(connection, tx, step)!.ActivatedAt);
        Assert.Equal("Manager", repo.GetStep(connection, tx, step)!.ApproverRole);
        var next = repo.CreateRequest(connection, tx, Request(db), Steps);
        Assert.NotEqual(request, next); // terminal history does not prevent a fresh run
        Assert.Equal(2, repo.Requests(connection, tx, db.DefinitionId, 9876543210123).Count);
        Assert.Single(repo.Requests(connection, tx, db.DefinitionId, 9876543210123, "Pending"));
        tx.Commit();
    }

    [PostgresFact]
    public void Constraints_reject_duplicate_pending_steps_assignments_invalid_snapshots_and_foreign_keys()
    {
        using var db = new ApprovalRepositoryFixture();
        var repo = new ApprovalRepository(db.Provider);
        using var connection = db.Open();
        long id;
        using (var tx = connection.BeginTransaction()) { id = repo.CreateRequest(connection, tx, Request(db), Steps); tx.Commit(); }
        void Fails(Action<DbTransaction> action)
        {
            using var tx = connection.BeginTransaction();
            Assert.ThrowsAny<DbException>(() => action(tx));
            tx.Rollback(); // do not query an aborted PostgreSQL transaction
        }
        Fails(tx => repo.CreateRequest(connection, tx, Request(db), Steps));
        Fails(tx => repo.CreateRequest(connection, tx, Request(db, 2), [new(1, "a", "any", "Role", "Manager"), new(1, "b", "all", "Role", "Manager")]));
        Fails(tx => repo.CreateRequest(connection, tx, Request(db, 3), [new(1, "bad", "atLeast 0", "Role", "Manager")]));
        Fails(tx => repo.CreateRequest(connection, tx, Request(db, 4), [new(1, "bad", "any", "Resolver", "Manager")]));
        Fails(tx => repo.CreateRequest(connection, tx, Request(db, 5) with { DefinitionId = long.MaxValue }, Steps));
        long step;
        using (var tx = connection.BeginTransaction())
        {
            step = repo.Steps(connection, tx, id)[0].Id;
            repo.AddAssignment(connection, tx, step, db.UserId);
            tx.Commit();
        }
        Fails(tx => repo.AddAssignment(connection, tx, step, db.UserId));
        Fails(tx => repo.AddAssignment(connection, tx, step, long.MaxValue));
        Assert.Equal(1, connection.QuerySingle<int>("SELECT count(*) FROM karu_approval_request"));
        Assert.Equal(2, connection.QuerySingle<int>("SELECT count(*) FROM karu_approval_step"));
        Assert.Equal(1, connection.QuerySingle<int>("SELECT count(*) FROM karu_approval_assignment"));
    }

    [PostgresFact]
    public void Cancellation_preserves_settled_history_and_operates_only_on_waiting_active_pending_rows()
    {
        using var db = new ApprovalRepositoryFixture();
        using var connection = db.Open();
        var repo = new ApprovalRepository(db.Provider);
        using var tx = connection.BeginTransaction();
        var request = repo.CreateRequest(connection, tx, Request(db), Steps);
        var steps = repo.Steps(connection, tx, request);
        repo.TransitionStep(connection, tx, steps[0].Id, "Waiting", "Active", Now);
        repo.TransitionStep(connection, tx, steps[0].Id, "Active", "Approved", Now);
        repo.TransitionStep(connection, tx, steps[1].Id, "Waiting", "Active", Now);
        var decided = repo.AddAssignment(connection, tx, steps[1].Id, db.UserId);
        var pending = repo.AddAssignment(connection, tx, steps[1].Id, db.OtherUserId);
        repo.DecideAssignment(connection, tx, decided, "Approved", "Earlier", Now);
        Assert.Equal(1, repo.CancelSteps(connection, tx, request, Now.AddSeconds(1)));
        Assert.Equal(0, repo.CancelSteps(connection, tx, request, Now.AddSeconds(1)));
        Assert.Equal(1, repo.CancelAssignments(connection, tx, steps[1].Id));
        Assert.True(repo.TransitionRequest(connection, tx, request, "Pending", "Cancelled", Now.AddSeconds(1)));
        Assert.Equal("Approved", repo.GetStep(connection, tx, steps[0].Id)!.Status);
        Assert.Equal(Now, repo.GetStep(connection, tx, steps[0].Id)!.CompletedAt);
        Assert.Equal("Cancelled", repo.GetStep(connection, tx, steps[1].Id)!.Status);
        Assert.Equal("Earlier", repo.GetAssignment(connection, tx, decided)!.Comment);
        Assert.Equal("Approved", repo.GetAssignment(connection, tx, decided)!.Status);
        Assert.Equal("Cancelled", repo.GetAssignment(connection, tx, pending)!.Status);
        Assert.Empty(repo.Requests(connection, tx, status: "Pending"));
        tx.Commit();
    }

    [PostgresFact]
    public void Generated_64_bit_request_ids_and_case_distinct_subjects_round_trip()
    {
        using var db = new ApprovalRepositoryFixture();
        using var connection = db.Open();
        var repo = new ApprovalRepository(db.Provider);
        using var tx = connection.BeginTransaction();
        var first = repo.CreateRequest(connection, tx, Request(db), Steps);
        repo.TransitionRequest(connection, tx, first, "Pending", "Approved", Now);
        connection.Execute("SELECT setval(pg_get_serial_sequence('karu_approval_request','id'),3000000000)", transaction: tx);
        var large = repo.CreateRequest(connection, tx, Request(db), Steps);
        Assert.True(large > int.MaxValue);
        Assert.Equal(large, repo.GetRequest(connection, tx, large)!.Id);
        Assert.Equal(2, repo.Steps(connection, tx, large).Count);
        var users = new PlatformUserStore(db.Provider);
        Assert.Equal(db.UserId, users.Find("dev:Manager", connection, tx)!.Id);
        Assert.Equal(db.OtherUserId, users.Find("dev:manager", connection, tx)!.Id);
        Assert.Null(users.Find("DEV:Manager", connection, tx));
        tx.Rollback();
    }

    [PostgresFact]
    public void Scope_pairing_is_checked_and_platform_storage_never_creates_business_entity_rows()
    {
        using var db = new ApprovalRepositoryFixture();
        var repo = new ApprovalRepository(db.Provider);
        using var connection = db.Open();
        using var another = db.Open();
        using var tx = connection.BeginTransaction();
        Assert.Throws<ArgumentException>(() => repo.GetRequest(another, tx, 1));
        Assert.Throws<ArgumentException>(() => repo.CreateRequest(connection, tx, Request(db) with { RequestedAt = DateTime.SpecifyKind(Now, DateTimeKind.Unspecified) }, Steps));
        var id = repo.CreateRequest(connection, tx, Request(db), Steps);
        Assert.Null(repo.GetRequest(connection, tx, long.MaxValue));
        Assert.Equal("Catalogue.Review", repo.GetDefinition(connection, tx, db.DefinitionId)!.QualifiedName);
        Assert.Equal(db.EntityId, repo.FindDefinition(connection, tx, "Catalogue.Review")!.EntityTypeId);
        Assert.Null(repo.FindDefinition(connection, tx, "catalogue.Review"));
        Assert.Equal("Catalogue.Product", repo.GetEntityType(connection, tx, db.EntityId)!.QualifiedName);
        Assert.Equal(id, Assert.Single(repo.Requests(connection, tx)).Id);
        tx.Rollback();
    }

    [PostgresFact]
    public void String_and_uuid_record_keys_round_trip_through_a_request_and_its_audit_entry()
    {
        using var db = new ApprovalRepositoryFixture();
        using var connection = db.Open();
        var repo = new ApprovalRepository(db.Provider);
        var writer = new ApprovalAuditWriter(db.Provider);
        using var tx = connection.BeginTransaction();
        var uuid = Guid.NewGuid();
        foreach (var key in new[] { RecordKey.Of("EU/WEST"), RecordKey.Of("Zürich 50%"), RecordKey.Of(uuid), RecordKey.Of(7L) })
        {
            var id = repo.CreateRequest(connection, tx, Request(db) with { RecordId = key }, Steps);
            Assert.Equal(key, repo.GetRequest(connection, tx, id)!.RecordId);
            writer.Append(connection, tx, new ApprovalAuditEntry(id, null, "RecordUpdated", db.UserId, "System", "Catalogue.Complete", db.EntityId, key, null,
                "starting-commit", "running-commit", new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc)));
            Assert.Equal(key, Assert.Single(writer.ReadForRequest(connection, tx, id)).Entry.TargetRecordId);
        }
        tx.Rollback();
    }
}
