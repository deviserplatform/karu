using Dapper;
using Karu.Data.Approvals;
using Karu.Data.Records;
using Karu.Metamodel;

namespace Karu.Data.PostgreSql.Tests;

[Collection("Approval writer gate")]
public sealed class ApprovalDecisionTests
{
    [PostgresFact]
    public void Final_decision_runs_real_System_command_and_subscribers_once_in_the_root_transaction()
    {
        using var h = new ApprovalDecisionFixture();
        var requestId = h.Start();
        var assigned = h.Assignments(requestId).Single(a => a.ApproverId == h.SignedIn[0].Id);
        const string comment = "  O'Brien\n保留  ";
        var result = h.Service.Decide(assigned.Id, "Approved", comment, h.CallerFor());
        Assert.Equal(new ApprovalDecisionResult(assigned.Id, requestId, ApprovalDecisionStatus.Approved), result);
        Assert.Equal("Approved", h.Request(requestId).Status);
        var assignments = h.Assignments(requestId);
        Assert.Equal("Approved", assignments.Single(a => a.Id == assigned.Id).Status);
        Assert.Equal("Cancelled", assignments.Single(a => a.Id != assigned.Id).Status);
        Assert.Equal(comment, assignments.Single(a => a.Id == assigned.Id).Comment);
        using var connection = h.Open();
        var product = connection.QuerySingle("SELECT status,name,owner,score FROM catalogue_product WHERE id=1");
        Assert.Equal("Active", (string)product.status);
        Assert.Equal(comment, (string)product.name);
        Assert.Equal("Manager", (string)product.owner);
        Assert.Equal(42L, Convert.ToInt64(product.score));
        Assert.Equal("Manager", connection.QuerySingle<string>("SELECT note FROM catalogue_effect"));
        Assert.Equal(1, h.StagedEffectsObserved);
        Assert.Equal(2, h.Writes.Count);
        Assert.Same(h.Writes.First().Connection, h.Writes.Last().Connection);
        Assert.Same(h.Writes.First().Transaction, h.Writes.Last().Transaction);
        var audit = h.AuditRows(requestId);
        Assert.Equal(new[] { "Requested", "StepActivated", "Decided", "CommandExecuted", "RecordCreated", "CommandExecuted", "Completed" }, audit.Select(r => r.Entry.Action));
        Assert.All(audit, r =>
        {
            Assert.Equal(requestId, r.Entry.RequestId);
            Assert.Equal(h.SignedIn[0].Id, r.Entry.ActorId);
            Assert.Equal("decision-commit", r.Entry.RequestModelCommit);
            Assert.Equal("decision-commit", r.Entry.ExecutionModelCommit);
            Assert.Equal(DateTimeKind.Utc, r.Entry.OccurredAt.Kind);
            Assert.Equal(0, r.Entry.OccurredAt.Ticks % TimeSpan.TicksPerMillisecond);
        });
        Assert.All(audit.Skip(3), r => Assert.Equal("System", r.Entry.ActorKind));
        Assert.Equal(comment, audit[2].Entry.Comment);
        Assert.Equal(comment, audit[^1].Entry.Comment);
        Assert.Equal(new[] { "Catalogue.Finish", "Catalogue.Stamp" }, audit.Where(r => r.Entry.Action == "CommandExecuted").Select(r => r.Entry.CommandName));
        Assert.All(audit.Where(r => r.Entry.Action is "CommandExecuted" or "RecordCreated"), r =>
        {
            Assert.NotNull(r.Entry.TargetEntityTypeId);
            Assert.NotNull(r.Entry.TargetRecordId);
        });
    }
    [PostgresTheory]
    [InlineData("anonymous", true)]
    [InlineData("namedUnrestricted", true)]
    [InlineData("unsigned", true)]
    [InlineData("removed", true)]
    [InlineData("System", true)]
    [InlineData("anonymous", false)]
    [InlineData("namedUnrestricted", false)]
    [InlineData("unsigned", false)]
    [InlineData("removed", false)]
    [InlineData("System", false)]
    public void Only_configured_persisted_authenticated_actors_can_decide_even_without_access_checks(string kind, bool roles)
    {
        using var h = new ApprovalDecisionFixture(roles: roles);
        var id = h.Start();
        var assignment = h.Assignments(id).Single(a => a.ApproverId == h.SignedIn[0].Id);
        var before = h.AuditRows(id);
        if (kind == "unsigned") h.Configure("dev:unsigned", "Manager", "Reader");
        if (kind == "removed") h.Configured.Remove(h.SignedIn[0].Subject);
        var caller = kind switch
        {
            "anonymous" => Caller.Unrestricted,
            "namedUnrestricted" => Caller.Unrestricted with { Name = "Manager" },
            "removed" => h.CallerFor(),
            _ => new Caller(kind, new HashSet<string> { "Manager", "Reader", "System" })
        };
        var error = Assert.Throws<ApprovalDecisionException>(() => h.Service.Decide(assignment.Id, "Approved", "", caller));
        Assert.Equal(ApprovalDecisionError.Unauthenticated, error.Error);
        Assert.Equal("Sign in to use this application.", error.Message);
        Assert.Equal("unauthenticated", error.Code);
        Assert.Equal("Pending", h.Request(id).Status);
        Assert.Equal(before, h.AuditRows(id));
        Assert.All(h.Assignments(id), a => Assert.Equal("Pending", a.Status));
        using var connection = h.Open();
        using (var tx = connection.BeginTransaction())
        {
            var actorScope = h.Runtime.Scope(connection, tx, caller, new SavePipeline(h.Provider, h.Model, h));
            Assert.Null(actorScope.InitiatingActor);
            tx.Rollback();
        }
        Assert.Equal(2, connection.ExecuteScalar<int>("SELECT COUNT(*) FROM karu_user"));
        Assert.Equal("Draft", connection.ExecuteScalar<string>("SELECT status FROM catalogue_product"));
        Assert.Equal(0, connection.ExecuteScalar<int>("SELECT COUNT(*) FROM catalogue_effect"));
    }

    [PostgresTheory]
    [InlineData("revokedRole", true)]
    [InlineData("revokedRole", false)]
    [InlineData("readDenied", true)]
    public void Current_eligibility_and_read_permission_override_stale_or_spoofed_caller_roles(string kind, bool roles)
    {
        using var h = new ApprovalDecisionFixture(roles: roles);
        var id = h.Start();
        var own = h.Assignments(id).Single(a => a.ApproverId == h.SignedIn[0].Id);
        var before = h.AuditRows(id);
        h.Configure(h.SignedIn[0].Subject, kind == "revokedRole" ? "Reader" : "Manager");
        var error = Assert.Throws<ApprovalDecisionException>(() => h.Service.Decide(own.Id, "invalid", null, h.CallerFor()));
        Assert.Equal(ApprovalDecisionError.Forbidden, error.Error);
        Assert.Equal("You may not decide this approval.", error.Message);
        Assert.Equal(before, h.AuditRows(id));
        Assert.All(h.Assignments(id), a => Assert.Equal("Pending", a.Status));
        Assert.Empty(h.Invocations);
    }

    [PostgresTheory]
    [InlineData("foreign")]
    [InlineData("missing")]
    [InlineData("zero")]
    [InlineData("negative")]
    public void Missing_invalid_and_somebody_elses_assignments_have_the_same_private_not_found_error(string kind)
    {
        using var h = new ApprovalDecisionFixture();
        var id = h.Start();
        var assignmentId = kind switch
        {
            "foreign" => h.Assignments(id).Single(a => a.ApproverId == h.SignedIn[1].Id).Id,
            "zero" => 0L, "negative" => -1L, _ => long.MaxValue
        };
        var before = h.AuditRows(id);
        var error = Assert.Throws<ApprovalDecisionException>(() => h.Service.Decide(assignmentId, "invalid", null, h.CallerFor()));
        Assert.Equal(ApprovalDecisionError.NotFound, error.Error);
        Assert.Equal("notFound", error.Code);
        Assert.Equal("Approval assignment was not found.", error.Message);
        Assert.Null(error.Field);
        Assert.Equal(before, h.AuditRows(id));
        Assert.Empty(h.Invocations);
    }

    [PostgresTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void Changed_commit_or_removed_declaration_never_executes_old_completion_and_leaves_the_run_pending(bool removed)
    {
        using var h = new ApprovalDecisionFixture();
        var id = h.Start();
        var own = h.Assignments(id).Single(a => a.ApproverId == h.SignedIn[0].Id);
        var before = h.AuditRows(id);
        var model = removed ? h.Model with { Features = [h.Model.Features[0] with { Approvals = [] }] } : h.Model;
        var changed = h.CreateService("new-commit", model);
        var error = Assert.Throws<ApprovalDecisionException>(() => changed.Decide(own.Id, "Approved", "unchanged", h.CallerFor()));
        Assert.Equal(ApprovalDecisionError.ModelChanged, error.Error);
        Assert.Equal("modelChanged", error.Code);
        Assert.Equal("The model has changed since this approval was requested; cancel this run before starting another.", error.Message);
        Assert.Equal(before, h.AuditRows(id));
        Assert.Equal("decision-commit", h.Request(id).ModelCommit);
        Assert.Equal("Pending", h.Request(id).Status);
        Assert.All(h.Assignments(id), a => Assert.Equal("Pending", a.Status));
        Assert.Empty(h.Invocations);
    }

    [PostgresTheory]
    [InlineData("exit")]
    [InlineData("deleted")]
    [InlineData("missing")]
    public void A_non_live_or_exited_target_cannot_complete_the_old_request(string kind)
    {
        using var h = new ApprovalDecisionFixture();
        var id = h.Start();
        var own = h.Assignments(id).Single(a => a.ApproverId == h.SignedIn[0].Id);
        var before = h.AuditRows(id);
        using (var connection = h.Open())
        {
            if (kind == "exit") connection.Execute("UPDATE catalogue_product SET status='Active'");
            else if (kind == "missing") connection.Execute("DELETE FROM catalogue_product");
            else connection.Execute("UPDATE catalogue_product SET deleted_at=@deleted", new { deleted = h.Provider.Values.ToDb(h.Product.DeletedAt, DateTime.UtcNow) });
        }
        var error = Assert.Throws<ApprovalDecisionException>(() => h.Service.Decide(own.Id, "Approved", "", h.CallerFor()));
        Assert.Equal(ApprovalDecisionError.Conflict, error.Error);
        Assert.Equal("approvalNotPending", error.Code);
        Assert.Equal("This approval is no longer pending.", error.Message);
        Assert.Equal(before, h.AuditRows(id));
        Assert.Empty(h.Invocations);
    }

    [PostgresTheory]
    [InlineData("approved", "ok", ApprovalDecisionError.InvalidDecision)]
    [InlineData("Approved", null, ApprovalDecisionError.InvalidComment)]
    [InlineData("Rejected", "LONG", ApprovalDecisionError.InvalidComment)]
    public void Typed_service_rejects_invalid_decisions_and_comments_before_mutation(string decision, string? comment, ApprovalDecisionError expected)
    {
        using var h = new ApprovalDecisionFixture();
        var id = h.Start();
        var before = h.AuditRows(id);
        var own = h.Assignments(id).Single(a => a.ApproverId == h.SignedIn[0].Id);
        var error = Assert.Throws<ApprovalDecisionException>(() => h.Service.Decide(own.Id, decision, comment == "LONG" ? new string('x', 2001) : comment, h.CallerFor()));
        Assert.Equal(expected, error.Error);
        Assert.Equal(expected == ApprovalDecisionError.InvalidDecision ? "decision" : "comment", error.Field);
        Assert.Equal(before, h.AuditRows(id));
        Assert.All(h.Assignments(id), a => Assert.Equal("Pending", a.Status));
    }

    [PostgresTheory]
    [InlineData("any", 1)]
    [InlineData("all", 2)]
    [InlineData("atLeast", 2)]
    public void Actual_decision_service_uses_frozen_thresholds_and_executes_completion_only_at_the_threshold(string rule, int threshold)
    {
        using var h = new ApprovalDecisionFixture(rule == "any" ? ApprovalRuleDef.Any : rule == "all" ? ApprovalRuleDef.All : ApprovalRuleDef.AtLeastCount(2));
        if (rule == "atLeast")
        {
            h.SignedIn.Add(h.Users.Upsert("dev:third", "third", null));
            h.Configure("dev:third", "Manager", "Reader");
        }
        var id = h.Start();
        for (var index = 0; index < threshold; index++)
        {
            var own = h.Assignments(id).Single(a => a.ApproverId == h.SignedIn[index].Id);
            var result = h.Service.Decide(own.Id, "Approved", "approval " + index, h.CallerFor(index));
            Assert.Equal(index + 1 == threshold ? ApprovalDecisionStatus.Approved : ApprovalDecisionStatus.Pending, result.Status);
            Assert.Equal(index + 1, h.Assignments(id).Count(a => a.Status == "Approved"));
            if (index + 1 < threshold)
            {
                Assert.Empty(h.Writes);
                Assert.Empty(h.Invocations);
                Assert.DoesNotContain(h.AuditRows(id), r => r.Entry.Action == "Completed");
            }
        }
        using var connection = h.Open();
        Assert.Equal(1, connection.ExecuteScalar<int>("SELECT count(*) FROM catalogue_effect"));
        var rows = h.AuditRows(id);
        Assert.Single(rows, r => r.Entry.Action == "CommandExecuted" && r.Entry.CommandName == "Catalogue.Finish");
        Assert.Single(rows, r => r.Entry.Action == "CommandExecuted" && r.Entry.CommandName == "Catalogue.Stamp");
        Assert.Single(rows, r => r.Entry.Action == "Completed");
        Assert.Equal(h.SignedIn.Count - threshold, h.Assignments(id).Count(a => a.Status == "Cancelled"));
    }

    [PostgresFact]
    public void Rejection_preserves_exact_comment_and_prior_decision_but_does_not_publish_or_emit_approval_events()
    {
        using var h = new ApprovalDecisionFixture(ApprovalRuleDef.All);
        h.SignedIn.Add(h.Users.Upsert("dev:third", "third", null)); h.Configure("dev:third", "Manager", "Reader");
        var id = h.Start();
        var first = h.Assignments(id).Single(a => a.ApproverId == h.SignedIn[0].Id);
        h.Service.Decide(first.Id, "Approved", "earlier", h.CallerFor());
        var earlier = h.Assignments(id).Single(a => a.Id == first.Id);
        var beforeAudit = h.AuditRows(id);
        const string comment = "  Reject: O'Brien\n保留  ";
        var second = h.Assignments(id).Single(a => a.ApproverId == h.SignedIn[1].Id);
        Assert.Equal(ApprovalDecisionStatus.Rejected, h.Service.Decide(second.Id, "Rejected", comment, h.CallerFor(1)).Status);
        Assert.Equal(earlier, h.Assignments(id).Single(a => a.Id == first.Id));
        Assert.Equal("Cancelled", h.Assignments(id).Single(a => a.ApproverId == h.SignedIn[2].Id).Status);
        var handler = Assert.Single(h.Invocations, c => c.Contract == "Catalogue.RejectHandler");
        Assert.Equal(comment, handler.Input.GetProperty("input").GetProperty("reason").GetString());
        Assert.DoesNotContain(h.Invocations, c => c.Contract == "Catalogue.FinishHandler" || c.Contract == "Catalogue.Subscriber");
        using var connection = h.Open();
        Assert.Equal("Draft", connection.ExecuteScalar<string>("SELECT status FROM catalogue_product"));
        Assert.Equal(comment, connection.ExecuteScalar<string>("SELECT name FROM catalogue_product"));
        Assert.Equal("manager", connection.ExecuteScalar<string>("SELECT owner FROM catalogue_product"));
        Assert.Equal(0, connection.ExecuteScalar<int>("SELECT count(*) FROM catalogue_effect"));
        var audit = h.AuditRows(id);
        Assert.Equal(beforeAudit, audit.Take(beforeAudit.Length));
        Assert.Equal(comment, audit[^1].Entry.Comment);
        Assert.Equal(h.SignedIn[1].Id, audit[^1].Entry.ActorId);
        Assert.Equal("System", audit[^1].Entry.ActorKind);
    }

    [PostgresFact]
    public void Resolver_assignment_rechecks_current_identity_but_not_former_role_and_does_not_rerun_selection()
    {
        using var h = new ApprovalDecisionFixture(resolver: true);
        var id = h.Start();
        Assert.Single(h.Invocations, c => c.Contract == "Catalogue.Pick");
        h.Configure(h.SignedIn[0].Subject, "Reader");
        var own = h.Assignments(id).Single(a => a.ApproverId == h.SignedIn[0].Id);
        Assert.Equal(ApprovalDecisionStatus.Approved, h.Service.Decide(own.Id, "Approved", "ok", h.CallerFor()).Status);
        Assert.Single(h.Invocations, c => c.Contract == "Catalogue.Pick");
    }

    [PostgresFact]
    public void Settled_decision_and_cancelled_sibling_are_conflicts_not_additional_completion()
    {
        using var h = new ApprovalDecisionFixture();
        var id = h.Start();
        var initial = h.Assignments(id);
        var own = initial.Single(a => a.ApproverId == h.SignedIn[0].Id);
        h.Service.Decide(own.Id, "Approved", "once", h.CallerFor());
        var before = h.AuditRows(id);
        foreach (var index in new[] { 0, 1 })
        {
            var assignment = initial.Single(a => a.ApproverId == h.SignedIn[index].Id);
            var error = Assert.Throws<ApprovalDecisionException>(() => h.Service.Decide(assignment.Id, "Approved", "twice", h.CallerFor(index)));
            Assert.Equal(ApprovalDecisionError.Conflict, error.Error);
            Assert.Equal(before, h.AuditRows(id));
        }
        Assert.Single(h.Invocations, c => c.Contract == "Catalogue.FinishHandler");
    }

    [PostgresFact]
    public void Automatic_completion_binds_empty_comment_then_retains_normal_input_normalization()
    {
        using var h = new ApprovalDecisionFixture(autoSkip: true);
        var id = h.Start();
        Assert.Equal("Approved", h.Request(id).Status);
        Assert.Empty(h.Assignments(id));
        var call = Assert.Single(h.Invocations, c => c.Contract == "Catalogue.FinishHandler");
        // Ordinary optional string inputs normalize blank strings to null; binding must not bypass FieldRules.
        Assert.Equal(System.Text.Json.JsonValueKind.Null, call.Input.GetProperty("input").GetProperty("reason").ValueKind);
        var completed = Assert.Single(h.AuditRows(id), r => r.Entry.Action == "Completed");
        Assert.Equal(string.Empty, completed.Entry.Comment);
        Assert.Equal(h.SignedIn[0].Id, completed.Entry.ActorId);
        using var connection = h.Open();
        Assert.Equal("Active", connection.ExecuteScalar<string>("SELECT status FROM catalogue_product"));
        Assert.Equal(1, connection.ExecuteScalar<int>("SELECT count(*) FROM catalogue_effect"));
    }

    [PostgresFact]
    public void Ordinary_root_writes_and_trusted_subscribers_without_approval_correlation_are_not_general_CRUD_audit()
    {
        using var h = new ApprovalDecisionFixture();
        var change = new CommandDef("OrdinaryChange", "catalogue", h.Product.QualifiedName, CommandKind.Custom,
            new("status", ["Draft"], "Active"), null, [], [new("owner", SetToken.User)], ["Manager"], emits: ["Catalogue.Finished"]);
        var model = h.Model with { Features = [h.Model.Features[0] with { Approvals = [], Commands = [.. h.Model.Commands, change] }] };
        var commands = new Karu.Data.Commands.CommandService(h.Provider, model, extensions: h, approvals: h.Runtime);
        var result = commands.Run(change, 1, default, h.CallerFor());
        Assert.Equal(Karu.Data.Commands.CommandStatus.Ok, result.Status);
        var records = new RecordService(h.Provider, model, h, h.Runtime);
        var created = records.Create(h.Product, System.Text.Json.JsonSerializer.SerializeToElement(new { name = "ordinary" }), h.CallerFor());
        Assert.Empty(created.Errors);
        Assert.NotNull(created.Record);
        Assert.Equal("Draft", created.Record["status"]);
        using var c = h.Open();
        Assert.Equal(1, c.ExecuteScalar<int>("SELECT COUNT(*) FROM catalogue_effect"));
        Assert.Equal(0, c.ExecuteScalar<int>("SELECT COUNT(*) FROM karu_approval_request"));
        Assert.Equal(0, c.ExecuteScalar<int>("SELECT COUNT(*) FROM karu_approval_audit"));
    }

}
