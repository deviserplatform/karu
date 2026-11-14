using Karu.Data.Approvals;
using Karu.Data.Audit;
using Karu.Data.Jobs;
using Karu.Data.Records;
using Karu.Extensions.Sdk;
using Xunit;

namespace Karu.Data.PostgreSql.Tests;

/// <summary>Scheduled jobs "Jobs run as System through the normal engines" (group 8, tasks 8.2 and 8.3) and audit trail "Job
/// command". The PostgreSQL project holds a copy of these tests; keep the two in step.</summary>
public sealed class JobCommandAuditTests
{
    [PostgresFact]
    public void Each_command_runs_in_its_own_transaction_so_a_refused_product_does_not_undo_the_others()
    {
        using var f = new JobFixture();
        var first = f.Seed("A-1", "Lamp");
        var blocked = f.Seed("A-2", "Blocked");
        var third = f.Seed("A-3", "Desk");
        var context = f.Context();

        var results = new[] { first, blocked, third }.Select(id => context.Run("Catalogue.Refresh", id)).ToArray();

        Assert.Equal(["ok", "invalid", "ok"], results.Select(r => r.Status));
        var error = Assert.Single(results[1].Errors);
        Assert.Equal(("name", "rule refused"), (error.Field, error.Message));
        Assert.Equal(f.Clock.UtcNow, f.Business(first).RefreshedAt);
        Assert.Equal(f.Clock.UtcNow, f.Business(third).RefreshedAt);
        Assert.Null(f.Business(blocked).RefreshedAt);
        var entries = f.AuditEntries();
        Assert.Equal(2, entries.Count(e => e is { Action: "Command", Entity: "Catalogue.Product" }));
        Assert.Equal(2, f.Count("catalogue_stock_note")); // the refused product's subscriber write was rolled back with it
    }

    [PostgresFact]
    public void A_command_that_would_start_an_approval_answers_approvalUnavailable_and_writes_nothing()
    {
        using var f = new JobFixture();
        var id = f.Seed("A-1", "Lamp");
        var audit = f.Count("karu_audit_entry");

        var result = f.Context(JobFixture.EnterContract).Run("Catalogue.Enter", id);

        Assert.Equal(JobCommandStatus.ApprovalUnavailable, result.Status);
        Assert.Equal("approvalUnavailable", result.Errors.Single().Code);
        Assert.Equal("Starting an approval requires a signed-in platform user.", result.Errors.Single().Message);
        Assert.Equal("Active", f.Business(id).Status); // the state change was rolled back
        Assert.Equal(0, f.Count("karu_approval_request"));
        Assert.Equal(audit, f.Count("karu_audit_entry"));
        Assert.Equal(0, f.Count("karu_notification"));
    }

    [PostgresFact]
    public void A_job_command_is_audited_as_System_without_a_user_and_its_subscriber_write_too()
    {
        using var f = new JobFixture();
        var id = f.Seed("A-1", "Lamp");
        var before = f.AuditEntries().Length;

        Assert.True(f.Context().Run("Catalogue.Refresh", id).Ok);

        var entries = f.AuditEntries().Skip(before).ToArray();
        var command = Assert.Single(entries, e => e.Entity == "Catalogue.Product");
        Assert.Equal(("Command", "Catalogue.Refresh", AuditActorKinds.System, (long?)null, (long?)null), (command.Action, command.Command, command.ActorKind, command.ActorId, command.Cause));
        var note = Assert.Single(entries, e => e.Entity == "Catalogue.StockNote");
        Assert.Equal(("Created", AuditActorKinds.System, (long?)null), (note.Action, note.ActorKind, note.ActorId));
        Assert.Equal(command.Id, note.Cause);
        Assert.Equal(2, entries.Length);
    }

    [PostgresFact]
    public void A_notification_fired_by_the_command_event_is_stored_in_the_commands_transaction()
    {
        using var f = new JobFixture();
        var id = f.Seed("A-1", "Lamp");
        Assert.Empty(f.NotificationTexts());
        Assert.True(f.Context().Run("Catalogue.Refresh", id).Ok);
        Assert.Equal(["Product A-1 refreshed"], f.NotificationTexts());

        var blocked = f.Seed("A-2", "Blocked");
        Assert.False(f.Context().Run("Catalogue.Refresh", blocked).Ok);
        Assert.Single(f.NotificationTexts()); // the refused command left no notification
    }

    [PostgresFact]
    public void A_job_scope_has_no_approval_correlation_and_cannot_complete_an_approval()
    {
        using var f = new JobFixture();
        var id = f.Seed("A-1", "Lamp", status: "Draft");
        using var connection = f.Open();
        using var transaction = connection.BeginTransaction();
        var pipeline = new SavePipeline(f.Provider, f.Model, f);
        var root = f.Runtime.Scope(connection, transaction, PlatformJobContext.JobCaller, pipeline);
        var scope = root.AsJob("NightlyRefresh");

        Assert.Equal("NightlyRefresh", scope.PlatformOrigin!.Job);
        Assert.Null(scope.PlatformOrigin.AuditCorrelation);
        Assert.Null(scope.InitiatingActor);
        Assert.Equal("NightlyRefresh", scope.Nested("Catalogue.Refreshed", "Catalogue.NoteRefresh").AsTrustedPlatform().PlatformOrigin!.Job);
        Assert.Null(root.PlatformOrigin);

        var request = new ApprovalRequest(1, 1, id, "Pending", JobFixture.Commit, 1, f.Clock.UtcNow, null, "status", "Draft");
        var error = Assert.Throws<InvalidOperationException>(() => ApprovalDecisionService.Complete(scope, request, f.Review.OnApproved, "go"));
        Assert.Equal("Approval completion requires a correlated platform-only command on its target entity.", error.Message);
        transaction.Rollback();
        Assert.Equal("Draft", f.Business(id).Status);
    }
}
