using System.Text.Json;
using Dapper;
using Karu.Data.Approvals;
using Karu.Data.Commands;
using Karu.Data.Records;
using Karu.Metamodel;

namespace Karu.Data.PostgreSql.Tests;

[Collection("Approval writer gate")]
public sealed class ApprovalCancellationTests
{
    [PostgresTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void Exit_or_soft_delete_cancels_pending_work_without_running_a_completion(bool delete)
    {
        using var h = new ApprovalHookFixture(); var request = h.Enter();
        if (delete) Assert.Equal(DeleteStatus.Deleted, h.Records().Delete(h.Product, 1, h.Seed.CallerFor()).Status);
        else Assert.Equal(CommandStatus.Ok, h.Run("Leave").Status);
        Assert.Equal("Cancelled", h.Seed.Request(request).Status);
        Assert.All(h.Seed.Assignments(request), a => { Assert.Equal("Cancelled", a.Status); Assert.Null(a.Comment); Assert.Null(a.DecidedAt); });
        Assert.Equal("Cancelled", Assert.Single(h.Steps(request)).Status);
        Assert.DoesNotContain(h.Seed.Invocations, i => i.Contract.EndsWith("Handler", StringComparison.Ordinal));
        var fact = Assert.Single(h.Seed.AuditRows(request), a => a.Entry.Action == "Cancelled").Entry;
        Assert.Equal(h.Seed.SignedIn[0].Id, fact.ActorId); Assert.Equal("System", fact.ActorKind);
        Assert.Equal("decision-commit", fact.ExecutionModelCommit); Assert.NotNull(fact.TargetEntityTypeId); Assert.Equal(1, fact.TargetRecordId);
        if (delete) Assert.Null(h.Records().Get(h.Product, 1));
        else Assert.Equal("Active", h.Records().Get(h.Product, 1)!["status"]);
    }

    [PostgresTheory]
    [InlineData("removed")]
    [InlineData("changed")]
    [InlineData("renamed")]
    public void New_commit_cancels_using_stored_trigger_and_registry_identity_without_old_code(string change)
    {
        using var h = new ApprovalHookFixture(); var request = h.Enter(); var original = h.Seed.Request(request);
        var feature = h.Model.Features.Single();
        var next = change switch
        {
            "removed" => h.WithoutDefinitions(),
            "changed" => h.Model with { Features = [feature with { Approvals = [h.Seed.Definition with { TriggerState = "Active" }] }] },
            _ => h.Model with { Features = [feature with { Approvals = [h.Seed.Definition with { Name = "RenamedReview", RenamedFrom = "Catalogue.Review" }] }] }
        };
        h.Synchronize(next);
        var runtime = new ApprovalRuntimeContext(h.Seed.Users, h.Seed, "new-commit", n => "dev:" + n);
        Assert.Equal(CommandStatus.Ok, h.Run("Leave", next, runtime).Status);
        Assert.Equal("Cancelled", h.Seed.Request(request).Status);
        Assert.Equal(original.TriggerState, h.Seed.Request(request).TriggerState);
        var audit = Assert.Single(h.Seed.AuditRows(request), a => a.Entry.Action == "Cancelled").Entry;
        Assert.Equal("decision-commit", audit.RequestModelCommit); Assert.Equal("new-commit", audit.ExecutionModelCommit);
        Assert.DoesNotContain(h.Seed.Invocations, i => i.Contract.EndsWith("Handler", StringComparison.Ordinal));
        if (change == "changed")
        {
            var fresh = Assert.Single(h.Requests(), r => r.Status == "Pending");
            Assert.Equal("Active", fresh.TriggerState); Assert.Equal("new-commit", fresh.ModelCommit);
        }
        else Assert.Single(h.Requests());
    }

    [PostgresFact]
    public void Settled_decisions_approved_and_skipped_steps_survive_cancellation_and_reentry_is_fresh()
    {
        var source = new ApprovalApproverDef(ApprovalApproverKind.Role, "Manager");
        ApprovalStepDef Step(string name, ConditionDef? when = null) => new(name, ApprovalRuleDef.Any, source, when);
        using var h = new ApprovalHookFixture(steps: [Step("First"), Step("Skipped", new CondCompare("name", CondOp.Eq, "never")), Step("Third"), Step("Waiting")]);
        var request = h.Enter(); long assignment;
        var firstStep = h.Steps(request)[0];
        using (var c = h.Seed.Open()) using (var t = c.BeginTransaction())
            assignment = h.Seed.Repository.Assignments(c, t, firstStep.Id).Single(a => a.ApproverId == h.Seed.SignedIn[0].Id).Id;
        var service = h.Seed.CreateService(model: h.Model);
        Assert.Equal(ApprovalDecisionStatus.Pending, service.Decide(assignment, "Approved", "preserve exact comment", h.Seed.CallerFor()).Status);
        ApprovalAssignment decided;
        using (var c = h.Seed.Open()) using (var t = c.BeginTransaction()) decided = h.Seed.Repository.GetAssignment(c, t, assignment)!;
        var earlierAudit = h.Seed.AuditRows(request);
        Assert.Equal(new[] { "Approved", "Skipped", "Active", "Waiting" }, h.Steps(request).Select(s => s.Status));
        Assert.Equal(CommandStatus.Ok, h.Run("Leave").Status);
        Assert.Equal(new[] { "Approved", "Skipped", "Cancelled", "Cancelled" }, h.Steps(request).Select(s => s.Status));
        using (var c = h.Seed.Open()) using (var t = c.BeginTransaction()) Assert.Equal(decided, h.Seed.Repository.GetAssignment(c, t, assignment));
        Assert.Equal(earlierAudit, h.Seed.AuditRows(request).Take(earlierAudit.Length));
        Assert.Equal(CommandStatus.Ok, h.Run("Enter").Status);
        var fresh = Assert.Single(h.Requests(), r => r.Status == "Pending"); Assert.NotEqual(request, fresh.Id);
        Assert.Equal("Cancelled", h.Seed.Request(request).Status);
        Assert.Equal(new[] { "Active", "Waiting", "Waiting", "Waiting" }, h.Steps(fresh.Id).Select(s => s.Status));
    }

    [PostgresFact]
    public void Entity_registry_rename_retains_cancellation_identity_with_an_explicit_compatible_business_schema()
    {
        using var h = new ApprovalHookFixture(); var request = h.Enter(); long entityId;
        using (var c = h.Seed.Open()) using (var t = c.BeginTransaction())
            entityId = h.Seed.Repository.FindEntityType(c, t, h.Product.QualifiedName)!.Id;
        var item = new EntityDef("catalogue", "Item", h.Product.DeclaredFields)
            { RenamedFrom = "Catalogue.Product", StateMachines = h.Product.StateMachines, Permissions = h.Product.Permissions };
        var leave = new CommandDef("Leave", "catalogue", item.QualifiedName, CommandKind.Custom,
            new("status", ["Draft"], "Active"), null, [], [], ["Manager"]);
        var feature = new FeatureDef("catalogue", "Catalogue", [item, h.Seed.Effect]) { Commands = [leave] };
        var model = h.Model with { Features = [feature] };
        // Registry hints never perform DDL. The fixture explicitly supplies the compatible business schema.
        using (var c = h.Seed.Open()) c.Execute("ALTER TABLE catalogue_product RENAME TO catalogue_item");
        h.Synchronize(model);
        var runtime = new ApprovalRuntimeContext(h.Seed.Users, h.Seed, "renamed-commit", n => "dev:" + n);
        Assert.Equal(CommandStatus.Ok, h.Run("Leave", model, runtime).Status);
        Assert.Equal("Cancelled", h.Seed.Request(request).Status);
        Assert.Equal("Active", h.Records(model, runtime).Get(item, 1)!["status"]);
        var cancelled = Assert.Single(h.Seed.AuditRows(request), a => a.Entry.Action == "Cancelled").Entry;
        Assert.Equal(entityId, cancelled.TargetEntityTypeId); Assert.Equal("renamed-commit", cancelled.ExecutionModelCommit);
        using (var c = h.Seed.Open()) using (var t = c.BeginTransaction())
            Assert.Equal(entityId, h.Seed.Repository.FindEntityType(c, t, item.QualifiedName)!.Id);
    }

    [PostgresFact]
    public void Unchanged_state_is_not_a_synthetic_exit_or_upgrade_backfill()
    {
        using var h = new ApprovalHookFixture(); var request = h.Enter();
        // A legacy/out-of-band write is not a new transition performed by this save path.
        h.ExistingState("Active"); var before = h.Seed.AuditRows(request);
        Assert.Equal(CommandStatus.Ok, h.Run("Touch").Status);
        Assert.Equal("Pending", h.Seed.Request(request).Status);
        Assert.Equal(before, h.Seed.AuditRows(request));
        Assert.Equal(DeleteStatus.Deleted, h.Records().Delete(h.Product, 1, h.Seed.CallerFor()).Status);
        Assert.Equal("Cancelled", h.Seed.Request(request).Status);
    }

    // Review finding 1: a run left Pending by an out-of-band state change (the case pinned above) must not block a
    // later genuine re-entry. Today activation hits ux_karu_approval_request_pending and every re-entry fails with
    // approvalFailed. Expected outcome is one proposal (stale run cancelled, fresh run started); D9 decision is open.
    [PostgresFact(Skip = "pending D9 decision, review finding 1")]
    public void Reentry_after_out_of_band_exit_replaces_the_stale_pending_run_instead_of_failing()
    {
        using var h = new ApprovalHookFixture(); var stale = h.Enter();
        h.ExistingState("Active");
        Assert.Equal(CommandStatus.Ok, h.Run("Enter").Status);
        Assert.Equal("Draft", h.Records().Get(h.Product, 1)!["status"]);
        Assert.Equal("Cancelled", h.Seed.Request(stale).Status);
        Assert.Single(h.Seed.AuditRows(stale), a => a.Entry.Action == "Cancelled");
        var fresh = Assert.Single(h.Requests(), r => r.Status == "Pending");
        Assert.NotEqual(stale, fresh.Id);
    }

    [PostgresFact]
    public void Completion_keeps_its_terminal_status_but_cancels_other_definitions_and_entity_ids_isolate_equal_record_ids()
    {
        using var h = new ApprovalHookFixture(multiple: true); h.Enter();
        var requests = h.Requests(); var own = requests[0]; var other = requests[1];
        var effect = h.Records().Create(h.Seed.Effect, JsonSerializer.SerializeToElement(new { note = "unrelated id=1" }), h.Seed.CallerFor());
        Assert.Empty(effect.Errors); Assert.Equal(1L, effect.Record!["id"]);
        Assert.Equal(DeleteStatus.Deleted, h.Records().Delete(h.Seed.Effect, 1, h.Seed.CallerFor()).Status);
        Assert.All(h.Requests(), r => Assert.Equal("Pending", r.Status));
        var assignment = h.Seed.Assignments(own.Id).Single(a => a.ApproverId == h.Seed.SignedIn[0].Id);
        var service = h.Seed.CreateService(model: h.Model);
        Assert.Equal(ApprovalDecisionStatus.Approved, service.Decide(assignment.Id, "Approved", "done", h.Seed.CallerFor()).Status);
        Assert.Equal("Approved", h.Seed.Request(own.Id).Status); Assert.Equal("Cancelled", h.Seed.Request(other.Id).Status);
        Assert.DoesNotContain(h.Seed.AuditRows(own.Id), a => a.Entry.Action == "Cancelled");
        Assert.Single(h.Seed.AuditRows(other.Id), a => a.Entry.Action == "Cancelled");
        Assert.Single(h.Seed.Invocations, i => i.Contract == "Catalogue.FinishHandler");
    }

    [PostgresTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void Failed_exit_or_delete_emits_roll_back_business_cancellation_and_audit_before_exact_retry(bool delete)
    {
        using var h = new ApprovalHookFixture(emitsOn: delete ? "Delete" : "Leave"); var request = h.Enter();
        var before = h.Seed.AuditRows(request); var assignments = h.Seed.Assignments(request);
        h.RefuseAfterEffects = true;
        if (delete) Assert.Equal(DeleteStatus.Invalid, h.Records().Delete(h.Product, 1, h.Seed.CallerFor()).Status);
        else Assert.Equal(CommandStatus.Invalid, h.Run("Leave").Status);
        Assert.Equal("Draft", h.Records().Get(h.Product, 1)!["status"]);
        Assert.Equal("Pending", h.Seed.Request(request).Status); Assert.Equal(before, h.Seed.AuditRows(request));
        Assert.Equal(assignments, h.Seed.Assignments(request));
        h.RefuseAfterEffects = false;
        if (delete) Assert.Equal(DeleteStatus.Deleted, h.Records().Delete(h.Product, 1, h.Seed.CallerFor()).Status);
        else Assert.Equal(CommandStatus.Ok, h.Run("Leave").Status);
        Assert.Equal("Cancelled", h.Seed.Request(request).Status);
        Assert.Single(h.Seed.AuditRows(request), a => a.Entry.Action == "Cancelled");
    }

    [PostgresTheory]
    [InlineData("create")]
    [InlineData("update")]
    [InlineData("command")]
    [InlineData("delete")]
    public void Root_storage_failure_is_safe_and_rolls_back_before_reading_again(string operation)
    {
        using var h = new ApprovalHookFixture(); var request = h.Enter(); var before = h.Seed.AuditRows(request);
        using (var c = h.Seed.Open()) c.Execute("CREATE FUNCTION fail_root_fn() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN RAISE EXCEPTION 'private root storage detail'; END $$; CREATE TRIGGER fail_root BEFORE " + (operation == "create" ? "INSERT" : "UPDATE") + " ON catalogue_product FOR EACH ROW EXECUTE FUNCTION fail_root_fn()");
        var failure = Assert.Throws<ApprovalFailedException>(() =>
        {
            switch (operation)
            {
                case "create": h.Create(); break;
                case "update": h.Records().Update(h.Product, 1, JsonSerializer.SerializeToElement(new { name = "changed" }), h.Seed.CallerFor()); break;
                case "command": h.Run("Leave"); break;
                default: h.Records().Delete(h.Product, 1, h.Seed.CallerFor()); break;
            }
        });
        Assert.Equal("Approval work failed; nothing was committed.", failure.Message);
        Assert.NotNull(failure.InnerException);
        Assert.Equal("Pending", h.Seed.Request(request).Status); Assert.Equal(before, h.Seed.AuditRows(request));
        Assert.Equal("Draft", h.Records().Get(h.Product, 1)!["status"]);
    }
}
