using System.Data.Common;
using System.Text.Json;
using Dapper;
using Karu.Data.Approvals;
using Karu.Data.Platform;
using Karu.Data.Records;
using Karu.Extensions.Sdk;
using Karu.Metamodel;

namespace Karu.Data.PostgreSql.Tests;

public sealed class ApprovalActivationAcceptanceTests
{
    [PostgresFact]
    public void Resolver_reads_the_requested_target_and_calculated_fields_from_the_root_transaction()
    {
        var calls = new List<string>();
        var invoker = new Invoker((contract, input) =>
        {
            calls.Add(contract);
            Assert.Equal(1L, input.GetProperty("id").GetInt64());
            Assert.Equal("staged", input.GetProperty("name").GetString());
            if (contract == "Catalogue.Score")
            {
                Assert.False(input.TryGetProperty("score", out _));
                return InvocationResult.ForValue(contract, JsonSerializer.SerializeToElement(42));
            }
            Assert.Equal(42, input.GetProperty("score").GetInt32());
            return InvocationResult.ForApprovers(contract, ["dev:Manager", "dev:manager", "dev:Manager"]);
        });
        using var h = new Harness([ResolverStep()], invoker, computed: true);
        using (var tx = h.Connection.BeginTransaction())
        {
            h.Connection.Execute("UPDATE catalogue_product SET name='staged' WHERE id=1", transaction: tx);
            var scope = h.Scope(tx);
            // The core reads its requested target itself; no caller-supplied record can bypass fresh calculations.
            var id = h.Engine.Activate(scope, h.Definition, h.Entity, 1,
                UnexpectedCompletion);
            var step = Assert.Single(h.Repository.Steps(h.Connection, tx, id));
            Assert.Equal("Resolver", step.ApproverKind);
            Assert.Null(step.ApproverRole);
            Assert.Equal(h.Users.Select(u => u.Id).Order(), h.Repository.Assignments(h.Connection, tx, step.Id).Select(a => a.ApproverId).Order());
            Assert.Equal(new[] { "Catalogue.Score", "Catalogue.Pick" }, calls);
            tx.Rollback();
        }
        Assert.Equal("original", h.Connection.ExecuteScalar<string>("SELECT name FROM catalogue_product WHERE id=1"));
    }

    [PostgresFact]
    public void Missing_initiator_is_refused_before_any_request_or_audit_write()
    {
        using var h = new Harness([RoleStep()]);
        using var tx = h.Connection.BeginTransaction();
        var error = Assert.Throws<ApprovalUnavailableException>(() => h.Start(h.Scope(tx, actor: false)));
        Assert.True(error.MissingInitiator);
        Assert.Equal("Starting an approval requires a signed-in platform user.", error.Message);
        Assert.Empty(h.Repository.Requests(h.Connection, tx));
        Assert.Equal(0L, h.Connection.ExecuteScalar<long>("SELECT COUNT(*) FROM karu_approval_audit", transaction: tx));
        tx.Rollback();
    }

    [PostgresFact]
    public void Missing_model_context_fails_as_configuration_error_not_a_fabricated_commit_or_eligibility_refusal()
    {
        using var h = new Harness([RoleStep()]);
        using var tx = h.Connection.BeginTransaction();
        Assert.Throws<InvalidOperationException>(() => h.Start(h.Scope(tx, commit: null)));
        Assert.Empty(h.Repository.Requests(h.Connection, tx));
        Assert.Equal(0L, h.Connection.ExecuteScalar<long>("SELECT COUNT(*) FROM karu_approval_audit", transaction: tx));
        tx.Rollback();
    }

    [PostgresTheory]
    [InlineData("any", 1)]
    [InlineData("all", 4)]
    [InlineData("atLeast 3", 3)]
    public void Real_decisions_commit_below_threshold_then_complete_once_and_cancel_only_pending_siblings(string rule, int threshold)
    {
        var typedRule = rule == "any" ? ApprovalRuleDef.Any : rule == "all" ? ApprovalRuleDef.All : ApprovalRuleDef.AtLeastCount(3);
        using var h = new Harness([RoleStep(rule: typedRule)]);
        h.Provision("dev:third");
        h.Provision("dev:fourth");
        long requestId;
        ApprovalAssignment[] assignments;
        using (var tx = h.Connection.BeginTransaction())
        {
            requestId = h.Start(h.Scope(tx));
            var step = Assert.Single(h.Repository.Steps(h.Connection, tx, requestId));
            Assert.Equal(rule, step.Rule);
            Assert.Equal("Role", step.ApproverKind);
            Assert.Equal("Manager", step.ApproverRole);
            assignments = h.Repository.Assignments(h.Connection, tx, step.Id).ToArray();
            Assert.Equal(4, assignments.Length);
            tx.Commit();
        }
        var callbacks = 0;
        for (var i = 0; i < threshold; i++)
        {
            using var tx = h.Connection.BeginTransaction();
            var scope = h.Scope(tx, assignments[i].ApproverId).Nested("Catalogue.Event", "Catalogue.Subscriber");
            var comment = $" decision {i} O'Brien\n保留 ";
            h.Decide(scope, requestId, assignments[i].Id, comment: comment, complete: (trusted, request, definition, passedComment) =>
            {
                Assert.Equal(threshold - 1, i);
                AssertTrusted(scope, trusted, request);
                Assert.Equal("Approved", request.Status);
                Assert.Same(h.Definition.OnApproved, definition);
                Assert.Equal(comment, passedComment);
                h.Connection.Execute("UPDATE catalogue_product SET name='completed' WHERE id=1", transaction: trusted.Transaction);
                callbacks++;
            });
            var terminal = i + 1 == threshold;
            Assert.Equal(terminal ? "Approved" : "Pending", h.Repository.GetRequest(h.Connection, tx, requestId)!.Status);
            Assert.Equal(terminal ? "Approved" : "Active", h.Repository.GetStep(h.Connection, tx, assignments[0].StepId)!.Status);
            Assert.Equal(terminal ? 1 : 0, callbacks);
            var rows = h.Audit.ReadForRequest(h.Connection, tx, requestId);
            Assert.Equal(i + 3 + (terminal ? 1 : 0), rows.Count);
            Assert.All(rows, row =>
            {
                Assert.Equal(requestId, row.Entry.RequestId);
                Assert.Equal("unknown", row.Entry.RequestModelCommit);
                Assert.Equal("unknown", row.Entry.ExecutionModelCommit);
                Assert.Null(row.Entry.CommandName);
                Assert.Null(row.Entry.TargetEntityTypeId);
                Assert.Null(row.Entry.TargetRecordId);
                Assert.Equal(DateTimeKind.Utc, row.Entry.OccurredAt.Kind);
                Assert.Equal(0, row.Entry.OccurredAt.Ticks % TimeSpan.TicksPerMillisecond);
            });
            Assert.Equal(rows.Select(r => r.Id).Order(), rows.Select(r => r.Id));
            Assert.Equal(rows.Select(r => r.Entry.OccurredAt).Order(), rows.Select(r => r.Entry.OccurredAt));
            Assert.Equal(new[] { "Requested", "StepActivated" }, rows.Take(2).Select(r => r.Entry.Action));
            Assert.Equal("User", rows[0].Entry.ActorKind);
            Assert.Equal("System", rows[1].Entry.ActorKind);
            Assert.All(rows.Take(2), row => { Assert.Equal(h.Users[0].Id, row.Entry.ActorId); Assert.Null(row.Entry.AssignmentId); Assert.Null(row.Entry.Comment); });
            for (var n = 0; n <= i; n++)
            {
                var decided = rows[n + 2].Entry;
                Assert.Equal("Decided", decided.Action);
                Assert.Equal("User", decided.ActorKind);
                Assert.Equal(assignments[n].ApproverId, decided.ActorId);
                Assert.Equal(assignments[n].Id, decided.AssignmentId);
                Assert.Equal($" decision {n} O'Brien\n保留 ", decided.Comment);
            }
            if (terminal)
            {
                Assert.Equal("Completed", rows[^1].Entry.Action);
                Assert.Equal("System", rows[^1].Entry.ActorKind);
                Assert.Equal(assignments[i].ApproverId, rows[^1].Entry.ActorId);
                Assert.Null(rows[^1].Entry.AssignmentId);
                Assert.Equal(comment, rows[^1].Entry.Comment);
            }
            tx.Commit();
        }
        using (var tx = h.Connection.BeginTransaction())
        {
            var final = h.Repository.Assignments(h.Connection, tx, assignments[0].StepId);
            Assert.Equal(threshold, final.Count(a => a.Status == "Approved"));
            Assert.Equal(4 - threshold, final.Count(a => a.Status == "Cancelled"));
            Assert.All(final.Where(a => a.Status == "Cancelled"), a => { Assert.Null(a.DecidedAt); Assert.Null(a.Comment); });
            Assert.Throws<InvalidOperationException>(() => h.Decide(h.Scope(tx), requestId, assignments[0].Id));
            Assert.Equal(1, callbacks);
            tx.Rollback();
        }
        Assert.Equal("completed", h.Connection.ExecuteScalar<string>("SELECT name FROM catalogue_product WHERE id=1"));
    }

    [PostgresFact]
    public void Role_snapshot_excludes_unsigned_and_removed_users_and_does_not_grow_after_sign_in()
    {
        using var h = new Harness([RoleStep(rule: ApprovalRuleDef.All)]);
        var removed = h.Provision("dev:removed");
        h.Directory.People.Remove(removed.Subject);
        h.Directory.Configure("dev:third", "Manager");
        long requestId;
        ApprovalAssignment[] frozen;
        using (var tx = h.Connection.BeginTransaction())
        {
            requestId = h.Start(h.Scope(tx));
            var step = Assert.Single(h.Repository.Steps(h.Connection, tx, requestId));
            frozen = h.Repository.Assignments(h.Connection, tx, step.Id).ToArray();
            Assert.Equal(h.Users.Take(2).Select(u => u.Id).Order(), frozen.Select(a => a.ApproverId).Order());
            Assert.Null(h.UserStore.Find("dev:third", h.Connection, tx));
            tx.Commit();
        }
        var late = h.Provision("dev:third");
        var callbacks = 0;
        for (var i = 0; i < frozen.Length; i++)
        {
            using var tx = h.Connection.BeginTransaction();
            h.Decide(h.Scope(tx, frozen[i].ApproverId), requestId, frozen[i].Id, complete: (_, _, _, _) => callbacks++);
            Assert.Equal(2, h.Repository.Assignments(h.Connection, tx, frozen[0].StepId).Count);
            Assert.Equal(i == 0 ? "Pending" : "Approved", h.Repository.GetRequest(h.Connection, tx, requestId)!.Status);
            tx.Commit();
        }
        Assert.Equal(1, callbacks);
        using var fresh = h.Connection.BeginTransaction();
        var second = h.Start(h.Scope(fresh));
        var next = Assert.Single(h.Repository.Steps(h.Connection, fresh, second));
        var nextAssignments = h.Repository.Assignments(h.Connection, fresh, next.Id);
        Assert.Equal(3, nextAssignments.Count);
        Assert.Contains(nextAssignments, a => a.ApproverId == late.Id);
        Assert.DoesNotContain(nextAssignments, a => a.ApproverId == removed.Id);
        fresh.Rollback();
    }

    [PostgresTheory]
    [InlineData(8, false)]
    [InlineData(9, true)]
    public void Recursive_engine_callbacks_share_the_sixteen_operation_bound_not_the_event_depth_limit(int runs, bool overflow)
    {
        using var h = new Harness([RoleStep(when: new CondCompare("name", CondOp.Eq, "never"), role: "NoEligible")]);
        var calls = 0;
        using (var tx = h.Connection.BeginTransaction())
        {
            var root = h.Scope(tx).Nested("Catalogue.Event", "Catalogue.Subscriber");
            void Complete(SaveScope callback, ApprovalRequest request, ApprovalCompletionDef definition, string? comment)
            {
                AssertTrusted(root, callback, request);
                Assert.Equal("Approved", request.Status);
                Assert.Equal(1, callback.Depth);
                Assert.Same(h.Definition.OnApproved, definition);
                Assert.Equal(string.Empty, comment);
                Assert.Equal("Approved", h.Repository.GetRequest(h.Connection, tx, request.Id)!.Status);
                h.Connection.Execute("UPDATE catalogue_product SET name='callback' WHERE id=1", transaction: callback.Transaction);
                if (++calls < runs) h.Start(callback, Complete);
            }
            if (overflow)
            {
                var failure = Assert.Throws<ExtensionFailedException>(() => h.Start(root, Complete));
                Assert.Contains("16 activations/completions", failure.Failure);
                Assert.Contains(h.Definition.QualifiedName, failure.Failure);
                Assert.Equal($"{h.Definition.QualifiedName} failed.", failure.PublicMessage);
                Assert.Equal(8, calls);
                tx.Rollback();
            }
            else
            {
                h.Start(root, Complete);
                Assert.Equal(8, calls);
                var requests = h.Repository.Requests(h.Connection, tx);
                Assert.Equal(8, requests.Count);
                foreach (var request in requests)
                {
                    Assert.Equal("Approved", request.Status);
                    Assert.Equal("Skipped", Assert.Single(h.Repository.Steps(h.Connection, tx, request.Id)).Status);
                    var rows = h.Audit.ReadForRequest(h.Connection, tx, request.Id);
                    Assert.Equal(new[] { "Requested", "StepSkipped", "Completed" }, rows.Select(r => r.Entry.Action));
                    Assert.All(rows, row =>
                    {
                        Assert.Equal(h.Users[0].Id, row.Entry.ActorId);
                        Assert.Equal("unknown", row.Entry.RequestModelCommit);
                        Assert.Equal("unknown", row.Entry.ExecutionModelCommit);
                        Assert.Equal(row.Entry.Action == "Completed" ? string.Empty : null, row.Entry.Comment);
                    });
                    Assert.Equal(new[] { "User", "System", "System" }, rows.Select(r => r.Entry.ActorKind));
                }
                tx.Commit();
            }
        }
        Assert.Equal(overflow ? "original" : "callback", h.Connection.ExecuteScalar<string>("SELECT name FROM catalogue_product WHERE id=1"));
        foreach (var table in new[] { "karu_approval_request", "karu_approval_step", "karu_approval_audit", "karu_approval_assignment" })
        {
            var count = h.Connection.ExecuteScalar<long>($"SELECT COUNT(*) FROM {table}"); // Fixed fixture-only identifiers.
            Assert.Equal(overflow || table == "karu_approval_assignment" ? 0 : table == "karu_approval_audit" ? 24 : 8, count);
        }
    }

    [PostgresFact]
    public void Callback_failure_rolls_back_business_lifecycle_and_audit_then_exact_retry_preserves_prior_committed_decision()
    {
        using var h = new Harness([RoleStep(rule: ApprovalRuleDef.All)]);
        long requestId;
        ApprovalAssignment[] assignments;
        ApprovalAuditRecord[] committedAudit;
        ApprovalAssignment earlier;
        using (var tx = h.Connection.BeginTransaction())
        {
            var scope = h.Scope(tx);
            requestId = h.Start(scope);
            var step = Assert.Single(h.Repository.Steps(h.Connection, tx, requestId));
            assignments = h.Repository.Assignments(h.Connection, tx, step.Id).ToArray();
            h.Decide(scope, requestId, assignments[0].Id, comment: "earlier committed");
            earlier = h.Repository.GetAssignment(h.Connection, tx, assignments[0].Id)!;
            committedAudit = h.Audit.ReadForRequest(h.Connection, tx, requestId).ToArray();
            tx.Commit();
        }
        var calls = 0;
        const string comment = "  final O'Brien\n保留  ";
        for (var attempt = 0; attempt < 2; attempt++)
        {
            using var tx = h.Connection.BeginTransaction();
            var root = h.Scope(tx, assignments[1].ApproverId);
            void Callback(SaveScope trusted, ApprovalRequest request, ApprovalCompletionDef definition, string? text)
            {
                calls++;
                AssertTrusted(root, trusted, request);
                Assert.Same(h.Definition.OnApproved, definition);
                Assert.Equal(comment, text);
                Assert.Equal("Approved", h.Repository.GetRequest(h.Connection, tx, requestId)!.Status);
                h.Connection.Execute("UPDATE catalogue_product SET name='completed' WHERE id=1", transaction: trusted.Transaction);
                h.Audit.Append(h.Connection, tx, new(requestId, null, "CommandExecuted", root.InitiatingActor!.Id, "System",
                    definition.Command, h.EntityTypeId, 1, text, request.ModelCommit, root.ModelCommit!, DateTime.UtcNow));
                if (attempt == 0) throw new InvalidOperationException("injected callback failure");
            }
            if (attempt == 0)
            {
                var error = Assert.Throws<InvalidOperationException>(() => h.Decide(root, requestId, assignments[1].Id, comment: comment, complete: Callback));
                Assert.Equal("injected callback failure", error.Message);
                tx.Rollback();
                using var verify = h.Connection.BeginTransaction();
                Assert.Equal(earlier, h.Repository.GetAssignment(h.Connection, verify, assignments[0].Id));
                Assert.Equal("Pending", h.Repository.GetAssignment(h.Connection, verify, assignments[1].Id)!.Status);
                Assert.Null(h.Repository.GetAssignment(h.Connection, verify, assignments[1].Id)!.DecidedAt);
                Assert.Equal("Active", h.Repository.GetStep(h.Connection, verify, assignments[0].StepId)!.Status);
                Assert.Equal("Pending", h.Repository.GetRequest(h.Connection, verify, requestId)!.Status);
                Assert.Equal(committedAudit, h.Audit.ReadForRequest(h.Connection, verify, requestId));
                Assert.Equal("original", h.Connection.ExecuteScalar<string>("SELECT name FROM catalogue_product WHERE id=1", transaction: verify));
                verify.Rollback();
            }
            else
            {
                h.Decide(root, requestId, assignments[1].Id, comment: comment, complete: Callback);
                tx.Commit();
            }
        }
        Assert.Equal(2, calls);
        using var final = h.Connection.BeginTransaction();
        Assert.Equal(earlier, h.Repository.GetAssignment(h.Connection, final, assignments[0].Id));
        Assert.Equal("Approved", h.Repository.GetRequest(h.Connection, final, requestId)!.Status);
        Assert.Equal("Approved", h.Repository.GetStep(h.Connection, final, assignments[0].StepId)!.Status);
        Assert.Equal(comment, h.Repository.GetAssignment(h.Connection, final, assignments[1].Id)!.Comment);
        var audit = h.Audit.ReadForRequest(h.Connection, final, requestId);
        Assert.Equal(committedAudit, audit.Take(committedAudit.Length));
        Assert.Equal(new[] { "Decided", "CommandExecuted", "Completed" }, audit.Skip(committedAudit.Length).Select(r => r.Entry.Action));
        Assert.All(audit.Skip(committedAudit.Length), row => { Assert.Equal(assignments[1].ApproverId, row.Entry.ActorId); Assert.Equal(comment, row.Entry.Comment); });
        Assert.Equal("completed", h.Connection.ExecuteScalar<string>("SELECT name FROM catalogue_product WHERE id=1", transaction: final));
        final.Rollback();
    }

    [PostgresFact]
    public void Later_activation_failure_preserves_committed_audit_and_decision_and_can_be_retried_after_eligibility_repair()
    {
        using var h = new Harness([RoleStep("First", ApprovalRuleDef.All), RoleStep("Finance", role: "Finance")]);
        long requestId;
        ApprovalAssignment[] assignments;
        ApprovalAuditRecord[] committedAudit;
        ApprovalAssignment prior;
        using (var tx = h.Connection.BeginTransaction())
        {
            var root = h.Scope(tx);
            requestId = h.Start(root);
            var step = h.Repository.Steps(h.Connection, tx, requestId)[0];
            assignments = h.Repository.Assignments(h.Connection, tx, step.Id).ToArray();
            h.Decide(root, requestId, assignments[0].Id, comment: "committed before later activation");
            prior = h.Repository.GetAssignment(h.Connection, tx, assignments[0].Id)!;
            committedAudit = h.Audit.ReadForRequest(h.Connection, tx, requestId).ToArray();
            tx.Commit();
        }
        using (var tx = h.Connection.BeginTransaction())
        {
            var failure = Assert.Throws<ApprovalUnavailableException>(() =>
                h.Decide(h.Scope(tx, assignments[1].ApproverId), requestId, assignments[1].Id, comment: "retry me"));
            Assert.Equal("Approval 'Catalogue.Review' step 'Finance' has too few eligible signed-in approvers.", failure.Message);
            tx.Rollback();
        }
        using (var verify = h.Connection.BeginTransaction())
        {
            Assert.Equal(prior, h.Repository.GetAssignment(h.Connection, verify, assignments[0].Id));
            Assert.Equal("Pending", h.Repository.GetAssignment(h.Connection, verify, assignments[1].Id)!.Status);
            Assert.Equal(new[] { "Active", "Waiting" }, h.Repository.Steps(h.Connection, verify, requestId).Select(s => s.Status));
            Assert.Equal(committedAudit, h.Audit.ReadForRequest(h.Connection, verify, requestId));
            Assert.Equal("Pending", h.Repository.GetRequest(h.Connection, verify, requestId)!.Status);
            verify.Rollback();
        }
        h.Directory.Configure(h.Users[0].Subject, "Manager", "Finance");
        long financeAssignment;
        using (var tx = h.Connection.BeginTransaction())
        {
            h.Decide(h.Scope(tx, assignments[1].ApproverId), requestId, assignments[1].Id, comment: "retry me");
            var steps = h.Repository.Steps(h.Connection, tx, requestId);
            Assert.Equal(new[] { "Approved", "Active" }, steps.Select(s => s.Status));
            var finance = Assert.Single(h.Repository.Assignments(h.Connection, tx, steps[1].Id));
            financeAssignment = finance.Id;
            Assert.Equal(h.Users[0].Id, finance.ApproverId);
            Assert.Equal(prior, h.Repository.GetAssignment(h.Connection, tx, assignments[0].Id));
            Assert.Equal(committedAudit, h.Audit.ReadForRequest(h.Connection, tx, requestId).Take(committedAudit.Length));
            tx.Commit();
        }
        var calls = 0;
        using (var tx = h.Connection.BeginTransaction())
        {
            h.Decide(h.Scope(tx), requestId, financeAssignment, complete: (_, request, definition, _) =>
            {
                Assert.Equal("Approved", request.Status);
                Assert.Same(h.Definition.OnApproved, definition);
                calls++;
            });
            Assert.Equal("Approved", h.Repository.GetRequest(h.Connection, tx, requestId)!.Status);
            tx.Commit();
        }
        Assert.Equal(1, calls);
    }

    [PostgresFact]
    public void Rejection_preserves_earlier_step_and_committed_decision_cancels_only_unsettled_history_and_passes_exact_comment()
    {
        using var h = new Harness([RoleStep("Earlier"), RoleStep("RejectHere", ApprovalRuleDef.All), RoleStep("Later")]);
        h.Provision("dev:third");
        long requestId;
        ApprovalStep earlierStep;
        ApprovalAssignment[] earlierAssignments;
        ApprovalAssignment[] activeAssignments;
        ApprovalAssignment alreadyDecided;
        ApprovalAuditRecord[] priorAudit;
        using (var tx = h.Connection.BeginTransaction())
        {
            var root = h.Scope(tx);
            requestId = h.Start(root);
            var first = h.Repository.Steps(h.Connection, tx, requestId)[0];
            var firstAssignments = h.Repository.Assignments(h.Connection, tx, first.Id);
            h.Decide(root, requestId, firstAssignments[0].Id, comment: "earlier step");
            var steps = h.Repository.Steps(h.Connection, tx, requestId);
            earlierStep = steps[0];
            earlierAssignments = h.Repository.Assignments(h.Connection, tx, steps[0].Id).ToArray();
            activeAssignments = h.Repository.Assignments(h.Connection, tx, steps[1].Id).ToArray();
            h.Decide(root, requestId, activeAssignments[0].Id, comment: "earlier approval in this step");
            alreadyDecided = h.Repository.GetAssignment(h.Connection, tx, activeAssignments[0].Id)!;
            priorAudit = h.Audit.ReadForRequest(h.Connection, tx, requestId).ToArray();
            tx.Commit();
        }
        const string comment = "  No: O'Brien\n保留  ";
        var calls = 0;
        using (var tx = h.Connection.BeginTransaction())
        {
            var root = h.Scope(tx, activeAssignments[1].ApproverId);
            h.Decide(root, requestId, activeAssignments[1].Id, "Rejected", comment, (trusted, request, definition, text) =>
            {
                AssertTrusted(root, trusted, request);
                Assert.Equal("Rejected", request.Status);
                Assert.Equal("Rejected", h.Repository.GetRequest(h.Connection, tx, requestId)!.Status);
                Assert.Same(h.Definition.OnRejected, definition);
                Assert.Equal("Catalogue.Reject", definition.Command);
                var input = Assert.Single(definition.Inputs);
                Assert.Equal("reason", input.Input);
                Assert.Equal(ApprovalInputSourceKind.Comment, input.Source.Kind);
                Assert.Equal(comment, text);
                calls++;
            });
            Assert.Equal(earlierStep, h.Repository.GetStep(h.Connection, tx, earlierStep.Id));
            Assert.Equal(earlierAssignments, h.Repository.Assignments(h.Connection, tx, earlierStep.Id));
            Assert.Equal(alreadyDecided, h.Repository.GetAssignment(h.Connection, tx, alreadyDecided.Id));
            Assert.Equal("Rejected", h.Repository.GetAssignment(h.Connection, tx, activeAssignments[1].Id)!.Status);
            Assert.Equal("Cancelled", h.Repository.GetAssignment(h.Connection, tx, activeAssignments[2].Id)!.Status);
            var steps = h.Repository.Steps(h.Connection, tx, requestId);
            Assert.Equal(new[] { "Approved", "Cancelled", "Cancelled" }, steps.Select(s => s.Status));
            Assert.All(steps, step => Assert.NotNull(step.CompletedAt));
            Assert.Null(steps[2].ActivatedAt);
            Assert.Empty(h.Repository.Assignments(h.Connection, tx, steps[2].Id));
            var rows = h.Audit.ReadForRequest(h.Connection, tx, requestId);
            Assert.Equal(priorAudit, rows.Take(priorAudit.Length));
            Assert.Equal(new[] { "Decided", "Completed" }, rows.Skip(priorAudit.Length).Select(r => r.Entry.Action));
            Assert.All(rows.Skip(priorAudit.Length), row =>
            {
                Assert.Equal(activeAssignments[1].ApproverId, row.Entry.ActorId);
                Assert.Equal(comment, row.Entry.Comment);
            });
            Assert.Equal(new[] { "User", "System" }, rows.Skip(priorAudit.Length).Select(r => r.Entry.ActorKind));
            tx.Commit();
        }
        Assert.Equal(1, calls);
    }

    [PostgresTheory]
    [InlineData("empty")]
    [InlineData("unknown")]
    [InlineData("unsigned")]
    [InlineData("removed")]
    [InlineData("duplicatesBelowThreshold")]
    [InlineData("wrongKind")]
    [InlineData("failed")]
    public void Resolver_selection_refuses_ineligible_subjects_without_provisioning_or_leaving_lifecycle_rows(string scenario)
    {
        string[] subjects = scenario switch
        {
            "empty" => [],
            "unsigned" => ["dev:unsigned"],
            "removed" => ["dev:removed"],
            "duplicatesBelowThreshold" => ["dev:Manager", "dev:Manager"],
            _ => ["dev:unknown"]
        };
        var invoker = new Invoker((contract, _) => scenario switch
        {
            "wrongKind" => InvocationResult.ForValue(contract, JsonSerializer.SerializeToElement(true)),
            "failed" => InvocationResult.ForFailure(contract, Karu.Extensions.Sdk.ContractKind.ApproverResolver, "injected resolver failure"),
            _ => InvocationResult.ForApprovers(contract, subjects)
        });
        using var h = new Harness([ResolverStep(scenario == "duplicatesBelowThreshold" ? ApprovalRuleDef.AtLeastCount(2) : null)], invoker);
        if (scenario == "unsigned") h.Directory.Configure("dev:unsigned", "Manager");
        if (scenario == "removed") { h.Provision("dev:removed"); h.Directory.People.Remove("dev:removed"); }
        using (var tx = h.Connection.BeginTransaction())
        {
            h.Connection.Execute("UPDATE catalogue_product SET name='staged' WHERE id=1", transaction: tx);
            if (scenario is "empty" or "duplicatesBelowThreshold")
            {
                var error = Assert.Throws<ApprovalUnavailableException>(() => h.Start(h.Scope(tx)));
                Assert.Equal("Approval 'Catalogue.Review' step 'Resolved' has too few eligible signed-in approvers.", error.Message);
            }
            else Assert.Throws<ExtensionFailedException>(() => h.Start(h.Scope(tx)));
            tx.Rollback();
        }
        using var verify = h.Connection.BeginTransaction();
        Assert.Empty(h.Repository.Requests(h.Connection, verify));
        foreach (var table in new[] { "karu_approval_step", "karu_approval_assignment", "karu_approval_audit" })
            Assert.Equal(0L, h.Connection.ExecuteScalar<long>($"SELECT COUNT(*) FROM {table}", transaction: verify));
        Assert.Equal("original", h.Connection.ExecuteScalar<string>("SELECT name FROM catalogue_product WHERE id=1", transaction: verify));
        Assert.Null(h.UserStore.Find("dev:unsigned", h.Connection, verify));
        Assert.Null(h.UserStore.Find("dev:unknown", h.Connection, verify));
        verify.Rollback();
    }

    [PostgresFact]
    public void Conditions_observe_in_transaction_changes_and_skips_keep_the_initiating_actor_in_audit()
    {
        using var h = new Harness([RoleStep("Conditional", when: new CondCompare("name", CondOp.Eq, "include")), RoleStep("Fallback")]);
        foreach (var changed in new[] { false, true })
        {
            using var tx = h.Connection.BeginTransaction();
            if (changed) h.Connection.Execute("UPDATE catalogue_product SET name='include' WHERE id=1", transaction: tx);
            var id = h.Start(h.Scope(tx));
            Assert.Equal(changed ? new[] { "Active", "Waiting" } : new[] { "Skipped", "Active" },
                h.Repository.Steps(h.Connection, tx, id).Select(s => s.Status));
            var rows = h.Audit.ReadForRequest(h.Connection, tx, id);
            Assert.Equal(changed ? new[] { "Requested", "StepActivated" } : new[] { "Requested", "StepSkipped", "StepActivated" },
                rows.Select(r => r.Entry.Action));
            Assert.All(rows, row => Assert.Equal(h.Users[0].Id, row.Entry.ActorId));
            Assert.All(rows.Skip(1), row => Assert.Equal("System", row.Entry.ActorKind));
            tx.Rollback();
        }
    }

    [PostgresFact]
    public void Missing_model_context_on_progression_fails_before_decision_or_audit_mutation()
    {
        using var h = new Harness([RoleStep(rule: ApprovalRuleDef.All)]);
        long requestId;
        long assignmentId;
        using (var tx = h.Connection.BeginTransaction())
        {
            requestId = h.Start(h.Scope(tx));
            var step = Assert.Single(h.Repository.Steps(h.Connection, tx, requestId));
            assignmentId = h.Repository.Assignments(h.Connection, tx, step.Id)[0].Id;
            tx.Commit();
        }
        using var attempt = h.Connection.BeginTransaction();
        Assert.Throws<InvalidOperationException>(() => h.Decide(h.Scope(attempt, commit: null), requestId, assignmentId));
        Assert.Equal("Pending", h.Repository.GetAssignment(h.Connection, attempt, assignmentId)!.Status);
        Assert.Equal(new[] { "Requested", "StepActivated" }, h.Audit.ReadForRequest(h.Connection, attempt, requestId).Select(r => r.Entry.Action));
        attempt.Rollback();
    }

    [PostgresFact]
    public void Automatic_all_skipped_completion_passes_an_empty_comment_not_null_to_the_completion_adapter()
    {
        using var h = new Harness([RoleStep("First", when: new CondCompare("name", CondOp.Eq, "never")),
            RoleStep("Second", when: new CondCompare("name", CondOp.Eq, "never"), role: "NoEligible")]);
        using var tx = h.Connection.BeginTransaction();
        var calls = 0;
        var id = h.Start(h.Scope(tx), (_, request, definition, comment) =>
        {
            Assert.Equal("Approved", request.Status);
            Assert.Same(h.Definition.OnApproved, definition);
            Assert.Equal(string.Empty, comment);
            calls++;
        });
        Assert.Equal(1, calls);
        var steps = h.Repository.Steps(h.Connection, tx, id);
        Assert.Equal(new[] { "Skipped", "Skipped" }, steps.Select(s => s.Status));
        Assert.All(steps, s => Assert.Empty(h.Repository.Assignments(h.Connection, tx, s.Id)));
        Assert.Equal(new[] { "Requested", "StepSkipped", "StepSkipped", "Completed" }, h.Audit.ReadForRequest(h.Connection, tx, id).Select(r => r.Entry.Action));
        var completed = Assert.Single(h.Audit.ReadForRequest(h.Connection, tx, id), r => r.Entry.Action == "Completed");
        Assert.Equal(string.Empty, completed.Entry.Comment);
        Assert.Equal(h.Users[0].Id, completed.Entry.ActorId);
        tx.Rollback();
    }

    [PostgresTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void Following_step_conditions_are_evaluated_only_when_reached_against_current_transaction_data(bool matches)
    {
        using var h = new Harness([RoleStep("First"), RoleStep("Conditional", when: new CondCompare("name", CondOp.Eq, "include"))]);
        long requestId;
        long decidingAssignment;
        using (var tx = h.Connection.BeginTransaction())
        {
            requestId = h.Start(h.Scope(tx));
            var steps = h.Repository.Steps(h.Connection, tx, requestId);
            Assert.Equal(new[] { "Active", "Waiting" }, steps.Select(s => s.Status));
            decidingAssignment = h.Repository.Assignments(h.Connection, tx, steps[0].Id)[1].Id;
            tx.Commit();
        }
        using var attempt = h.Connection.BeginTransaction();
        if (matches) h.Connection.Execute("UPDATE catalogue_product SET name='include' WHERE id=1", transaction: attempt);
        var calls = 0;
        h.Decide(h.Scope(attempt, h.Users[1].Id), requestId, decidingAssignment, complete: (_, request, _, _) =>
        {
            Assert.False(matches);
            Assert.Equal("Approved", request.Status);
            calls++;
        });
        var progressed = h.Repository.Steps(h.Connection, attempt, requestId);
        Assert.Equal(new[] { "Approved", matches ? "Active" : "Skipped" }, progressed.Select(s => s.Status));
        Assert.Equal(matches ? "Pending" : "Approved", h.Repository.GetRequest(h.Connection, attempt, requestId)!.Status);
        Assert.Equal(matches ? 2 : 0, h.Repository.Assignments(h.Connection, attempt, progressed[1].Id).Count);
        Assert.Equal(matches ? 0 : 1, calls);
        var action = matches ? "StepActivated" : "StepSkipped";
        var lifecycle = h.Audit.ReadForRequest(h.Connection, attempt, requestId).Last(r => r.Entry.Action == action);
        Assert.Equal(h.Users[1].Id, lifecycle.Entry.ActorId);
        Assert.Equal("System", lifecycle.Entry.ActorKind);
        attempt.Rollback();
    }

    [PostgresFact]
    public void Decide_rejects_cross_request_step_and_forged_definition_before_any_mutation()
    {
        using var h = new Harness([RoleStep("First"), RoleStep("Second")]);
        long first, second;
        using (var tx = h.Connection.BeginTransaction())
        {
            first = h.Start(h.Scope(tx));
            second = h.Engine.Activate(h.Scope(tx), h.Definition, h.Entity, 2, UnexpectedCompletion);
            tx.Commit();
        }
        using var attempt = h.Connection.BeginTransaction();
        var req = h.Repository.GetRequest(h.Connection, attempt, first)!;
        var steps = h.Repository.Steps(h.Connection, attempt, first);
        var active = h.Repository.GetStep(h.Connection, attempt, steps[0].Id)!;
        var assignment = h.Repository.Assignments(h.Connection, attempt, active.Id)[0];
        var otherStep = h.Repository.Steps(h.Connection, attempt, second)[0];
        var foreignAssignment = h.Repository.Assignments(h.Connection, attempt, otherStep.Id)[0];
        var beforeAudit = h.Audit.ReadForRequest(h.Connection, attempt, first).ToArray();
        var beforeAssignment = h.Repository.GetAssignment(h.Connection, attempt, assignment.Id);
        Assert.Throws<InvalidOperationException>(() => h.Engine.Decide(h.Scope(attempt), req, active, foreignAssignment,
            h.Definition, h.Entity, "Approved", "", UnexpectedCompletion));
        Assert.Equal("Pending", h.Repository.GetAssignment(h.Connection, attempt, foreignAssignment.Id)!.Status);
        Assert.Equal(beforeAudit, h.Audit.ReadForRequest(h.Connection, attempt, first));
        Assert.Throws<InvalidOperationException>(() => h.Engine.Decide(h.Scope(attempt), req, otherStep, assignment,
            h.Definition, h.Entity, "Approved", "", UnexpectedCompletion));
        Assert.Equal(beforeAssignment, h.Repository.GetAssignment(h.Connection, attempt, assignment.Id));
        Assert.Equal("Pending", h.Repository.GetRequest(h.Connection, attempt, first)!.Status);
        Assert.Equal("Active", h.Repository.GetStep(h.Connection, attempt, active.Id)!.Status);
        Assert.Equal(beforeAudit, h.Audit.ReadForRequest(h.Connection, attempt, first));
        var forged = h.Definition with { Steps = [RoleStep("Second"), RoleStep("First")] };
        Assert.Throws<InvalidOperationException>(() => h.Engine.Decide(h.Scope(attempt), req, active, assignment,
            forged, h.Entity, "Approved", "", UnexpectedCompletion));
        var changedCompletion = h.Definition with { OnApproved = new("Catalogue.Other", []) };
        Assert.Throws<InvalidOperationException>(() => h.Engine.Decide(h.Scope(attempt), req, active, assignment,
            changedCompletion, h.Entity, "Approved", "", UnexpectedCompletion));
        Assert.Equal(beforeAssignment, h.Repository.GetAssignment(h.Connection, attempt, assignment.Id));
        Assert.Equal(beforeAudit, h.Audit.ReadForRequest(h.Connection, attempt, first));
        attempt.Rollback();
    }

    [PostgresFact]
    public void Decide_rejects_stale_request_snapshot_before_any_mutation()
    {
        using var h = new Harness([RoleStep()]);
        long requestId, assignmentId;
        using (var tx = h.Connection.BeginTransaction())
        {
            requestId = h.Start(h.Scope(tx));
            assignmentId = h.Repository.Assignments(h.Connection, tx, h.Repository.Steps(h.Connection, tx, requestId)[0].Id)[0].Id;
            tx.Commit();
        }
        using var attempt = h.Connection.BeginTransaction();
        var request = h.Repository.GetRequest(h.Connection, attempt, requestId)!;
        var step = h.Repository.Steps(h.Connection, attempt, requestId)[0];
        var assignment = h.Repository.GetAssignment(h.Connection, attempt, assignmentId)!;
        var before = h.Audit.ReadForRequest(h.Connection, attempt, requestId).ToArray();
        Assert.Throws<InvalidOperationException>(() => h.Engine.Decide(h.Scope(attempt), request with { Status = "Approved" },
            step, assignment, h.Definition, h.Entity, "Approved", "", UnexpectedCompletion));
        Assert.Equal("Pending", h.Repository.GetAssignment(h.Connection, attempt, assignmentId)!.Status);
        Assert.Equal("Pending", h.Repository.GetRequest(h.Connection, attempt, requestId)!.Status);
        Assert.Equal("Active", h.Repository.GetStep(h.Connection, attempt, step.Id)!.Status);
        Assert.Equal(before, h.Audit.ReadForRequest(h.Connection, attempt, requestId));
        attempt.Rollback();
    }

    [PostgresTheory]
    [InlineData("count")]
    [InlineData("order")]
    [InlineData("rule")]
    [InlineData("source")]
    [InlineData("trigger")]
    [InlineData("commit")]
    public void Current_declaration_cannot_progress_different_persisted_snapshot_metadata(string mismatch)
    {
        using var h = new Harness([RoleStep("First"), RoleStep("Second")]);
        using var tx = h.Connection.BeginTransaction();
        var identity = h.Repository.FindDefinition(h.Connection, tx, h.Definition.QualifiedName)!;
        var snapshots = new List<ApprovalStepCreate>
        {
            new(1, "First", "any", "Role", "Manager"),
            new(2, "Second", "any", "Role", "Manager")
        };
        switch (mismatch)
        {
            case "count": snapshots.RemoveAt(1); break;
            case "order": snapshots[0] = snapshots[0] with { StepName = "Second" }; snapshots[1] = snapshots[1] with { StepName = "First" }; break;
            case "rule": snapshots[0] = snapshots[0] with { Rule = "all" }; break;
            case "source": snapshots[0] = snapshots[0] with { ApproverKind = "Resolver", ApproverRole = null }; break;
        }
        var requestId = h.Repository.CreateRequest(h.Connection, tx,
            new(identity.Id, 1, "Pending", "unknown", h.Users[0].Id, DateTime.UtcNow, "status", mismatch == "trigger" ? "Active" : "Draft"), snapshots);
        var step = h.Repository.Steps(h.Connection, tx, requestId)[0];
        h.Repository.TransitionStep(h.Connection, tx, step.Id, "Waiting", "Active", DateTime.UtcNow);
        var assignmentId = h.Repository.AddAssignment(h.Connection, tx, step.Id, h.Users[0].Id);
        var request = h.Repository.GetRequest(h.Connection, tx, requestId)!;
        step = h.Repository.GetStep(h.Connection, tx, step.Id)!;
        var assignment = h.Repository.GetAssignment(h.Connection, tx, assignmentId)!;
        var scope = h.Scope(tx, commit: mismatch == "commit" ? "different-deployment" : "unknown");
        Assert.Throws<InvalidOperationException>(() => h.Engine.Decide(scope, request, step, assignment, h.Definition, h.Entity,
            "Approved", "must not be saved", UnexpectedCompletion));
        Assert.Equal(request, h.Repository.GetRequest(h.Connection, tx, requestId));
        Assert.Equal(step, h.Repository.GetStep(h.Connection, tx, step.Id));
        Assert.Equal(assignment, h.Repository.GetAssignment(h.Connection, tx, assignmentId));
        Assert.Empty(h.Audit.ReadForRequest(h.Connection, tx, requestId));
        tx.Rollback();
    }

    private static void AssertTrusted(SaveScope root, SaveScope callback, ApprovalRequest request)
    {
        Assert.NotSame(root, callback);
        Assert.Same(root.Connection, callback.Connection);
        Assert.Same(root.Transaction, callback.Transaction);
        Assert.Same(root.InitiatingActor, callback.InitiatingActor);
        Assert.Same(root.Caller, callback.Caller);
        Assert.Same(root.ApprovalChain, callback.ApprovalChain);
        Assert.Equal(root.Depth, callback.Depth);
        Assert.Equal(root.Events, callback.Events);
        Assert.Equal(root.ModelCommit, callback.ModelCommit);
        Assert.NotNull(callback.PlatformOrigin);
        Assert.Equal(request.Id, callback.PlatformOrigin.AuditCorrelation);
        Assert.Equal(root.ModelCommit, callback.PlatformOrigin.ModelCommit);
        Assert.Equal(root.InitiatingActor!.Subject, callback.PlatformOrigin.InitiatingSubject);
    }

    private static ApprovalStepDef RoleStep(string name = "Review", ApprovalRuleDef? rule = null, ConditionDef? when = null,
        string role = "Manager") => new(name, rule ?? ApprovalRuleDef.Any, new(ApprovalApproverKind.Role, role), when);

    private static ApprovalStepDef ResolverStep(ApprovalRuleDef? rule = null)
    {
        var contract = new ContractDef("Pick", "catalogue", Karu.Metamodel.ContractKind.ApproverResolver, "Catalogue.Product", null, []);
        return new("Resolved", rule ?? ApprovalRuleDef.Any, new(ApprovalApproverKind.Resolver, contract.QualifiedName, contract));
    }

    private static void UnexpectedCompletion(SaveScope _, ApprovalRequest __, ApprovalCompletionDef ___, string? ____) =>
        throw new InvalidOperationException("Completion was not expected before the threshold.");

    private sealed class Invoker(Func<string, JsonElement, InvocationResult> invoke) : IExtensionInvoker
    {
        public Task<InvocationResult> InvokeAsync(string contract, JsonElement input, CancellationToken ct = default) =>
            Task.FromResult(invoke(contract, input));
    }

    private sealed class Directory : IApproverDirectory
    {
        public Dictionary<string, ApproverIdentity> People { get; } = new(StringComparer.Ordinal);
        public void Configure(string subject, params string[] roles) => People[subject] = new(subject, subject, roles);
        public ApproverIdentity? Find(string subject) => People.GetValueOrDefault(subject);
        public IReadOnlyList<ApproverIdentity> ForRole(string role) => People.Values.Where(p => p.Roles.Contains(role, StringComparer.Ordinal)).ToArray();
        public bool HasRole(string subject, string role) => Find(subject)?.Roles.Contains(role, StringComparer.Ordinal) == true;
    }

    private sealed class Harness : IDisposable
    {
        private readonly ApprovalRepositoryFixture _db = new();
        public DbConnection Connection { get; }
        public long EntityTypeId => _db.EntityId;
        public PlatformUserStore UserStore { get; }
        public List<PlatformUser> Users { get; } = [];
        public Directory Directory { get; } = new();
        public EntityDef Entity { get; }
        public ApprovalDef Definition { get; }
        public SavePipeline Pipeline { get; }
        public ApprovalRepository Repository { get; }
        public ApprovalAuditWriter Audit { get; }
        public ApprovalEngine Engine { get; }

        public Harness(IReadOnlyList<ApprovalStepDef> steps, IExtensionInvoker? invoker = null, bool computed = false)
        {
            Connection = _db.Open();
            Connection.Execute("CREATE TABLE catalogue_product (id BIGINT PRIMARY KEY, status TEXT, name TEXT, deleted_at TEXT NULL)");
            Connection.Execute("INSERT INTO catalogue_product(id,status,name) VALUES (1,'Draft','original'),(2,'Draft','wrong target')");
            var fields = new List<FieldDef>
            {
                new("status", FieldType.Enum, "status", Label.ForField("catalogue", "Product", "status"),
                    enumValues: ["Draft", "Active"], readOnly: true, defaultValue: "Draft"),
                new("name", FieldType.String, "name", Label.ForField("catalogue", "Product", "name"))
            };
            if (computed) fields.Add(new("score", FieldType.Int, "score", Label.ForField("catalogue", "Product", "score"), computed: "Catalogue.Score"));
            Entity = new("catalogue", "Product", fields);
            Definition = new("Review", "catalogue", "Catalogue.Product", "status", "Draft", steps,
                new("Catalogue.Finish", []), new("Catalogue.Reject", [new("reason", new(ApprovalInputSourceKind.Comment))]));
            var model = new AppModel("approval-tests", "Approval tests",
                [new FeatureDef("catalogue", "Catalogue", [Entity]) { Approvals = [Definition] }], new DataSourceDef("default", "postgresql", null));
            UserStore = new(_db.Provider);
            foreach (var subject in new[] { "dev:Manager", "dev:manager" })
            {
                Users.Add(UserStore.Find(subject)!);
                Directory.Configure(subject, "Manager");
            }
            Pipeline = new(_db.Provider, model, invoker) { ApprovalUsers = UserStore, ApproverDirectory = Directory };
            Repository = new(_db.Provider);
            Audit = new(_db.Provider);
            Engine = new(Repository, Audit);
        }

        public PlatformUser Provision(string subject, string role = "Manager")
        {
            Directory.Configure(subject, role);
            var user = UserStore.Upsert(subject, subject, null);
            Users.Add(user);
            return user;
        }

        public SaveScope Scope(DbTransaction tx, long? actorId = null, string? commit = "unknown", bool actor = true)
        {
            var initiating = Users.Single(u => u.Id == (actorId ?? Users[0].Id));
            return new(Connection, tx, new Caller(initiating.DisplayName, new HashSet<string>(["Manager"], StringComparer.Ordinal)),
                Pipeline, commit, actor ? initiating : null);
        }

        public long Start(SaveScope scope, Action<SaveScope, ApprovalRequest, ApprovalCompletionDef, string?>? complete = null) =>
            Engine.Activate(scope, Definition, Entity, 1, complete ?? UnexpectedCompletion);

        public void Decide(SaveScope scope, long requestId, long assignmentId, string decision = "Approved", string comment = "",
            Action<SaveScope, ApprovalRequest, ApprovalCompletionDef, string?>? complete = null)
        {
            var assignment = Repository.GetAssignment(Connection, scope.Transaction, assignmentId)!;
            Engine.Decide(scope, Repository.GetRequest(Connection, scope.Transaction, requestId)!,
                Repository.GetStep(Connection, scope.Transaction, assignment.StepId)!, assignment, Definition, Entity,
                decision, comment, complete ?? UnexpectedCompletion);
        }

        public void Dispose() { Connection.Dispose(); _db.Dispose(); }
    }
}
