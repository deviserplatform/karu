using System.Text.Json;
using Dapper;
using Karu.Data.Approvals;
using Karu.Data.Commands;
using Karu.Extensions.Sdk;
using Karu.Metamodel;
using Karu.Data.Records;
using Xunit;

namespace Karu.Data.PostgreSql.Tests;

[Collection("Approval writer gate")]
public sealed class ApprovalStateHookTests
{
    [PostgresFact]
    public void Public_create_into_default_state_starts_exactly_one_request_before_commit()
    {
        using var h = new ApprovalDecisionFixture();
        using (var sequence = h.Open()) sequence.Execute("SELECT setval(pg_get_serial_sequence('catalogue_product', 'id'), 1, true)");
        var records = new RecordService(h.Provider, h.Model, h, h.Runtime);
        var result = records.Create(h.Product, JsonSerializer.SerializeToElement(new { name = "created" }), h.CallerFor());
        Assert.Empty(result.Errors);
        var id = Assert.IsType<long>(result.Record!["id"]);
        using var c = h.Open(); using var t = c.BeginTransaction();
        var request = Assert.Single(h.Repository.Requests(c, t, recordId: id));
        Assert.Equal("Pending", request.Status);
        Assert.Equal(h.SignedIn[0].Id, request.RequestedBy);
        Assert.Equal("decision-commit", request.ModelCommit);
        Assert.Equal("Draft", request.TriggerState);
        Assert.Equal("Active", Assert.Single(h.Repository.Steps(c, t, request.Id)).Status);
    }
    [PostgresFact]
    public void Real_entry_starts_in_declaration_order_but_updates_and_handler_noop_never_backfill_or_retrigger()
    {
        using var h = new ApprovalHookFixture(multiple: true);
        Assert.Empty(h.Requests());
        Assert.Empty(h.Records().Update(h.Product, 1, JsonSerializer.SerializeToElement(new { name = "changed" }), h.Seed.CallerFor()).Errors);
        Assert.Equal(CommandStatus.Ok, h.Run("Noop").Status);
        Assert.Empty(h.Requests()); // Existing default-state records are never backfilled.
        h.Enter();
        var requests = h.Requests(); Assert.Equal(2, requests.Length);
        using (var c = h.Seed.Open()) using (var t = c.BeginTransaction())
            Assert.Equal(new[] { "Catalogue.Review", "Catalogue.Second" }, requests.Select(r => h.Seed.Repository.GetDefinition(c, t, r.DefinitionId)!.QualifiedName));
        var audit = requests.Select(r => h.Seed.AuditRows(r.Id)).ToArray();
        Assert.Empty(h.Records().Update(h.Product, 1, JsonSerializer.SerializeToElement(new { name = "again" }), h.Seed.CallerFor()).Errors);
        Assert.Equal(CommandStatus.Ok, h.Run("Touch").Status);
        Assert.Equal(requests, h.Requests());
        Assert.Equal(audit[0], h.Seed.AuditRows(requests[0].Id));
        Assert.Equal(audit[1], h.Seed.AuditRows(requests[1].Id));
    }

    [PostgresFact]
    public void Create_starts_one_request_per_matching_definition_and_never_for_an_unrelated_target()
    {
        using var h = new ApprovalHookFixture(multiple: true);
        var id = h.Create();
        Assert.Equal(2, h.Requests(id).Length);
        Assert.Empty(h.Requests());
        var result = h.Records().Create(h.Seed.Effect, JsonSerializer.SerializeToElement(new { note = "ordinary" }), h.Seed.CallerFor());
        Assert.Empty(result.Errors);
        using var c = h.Seed.Open();
        Assert.Equal(2, c.ExecuteScalar<int>("SELECT count(*) FROM karu_approval_request"));
    }

    [PostgresTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void Failed_activation_rolls_back_public_create_or_transition_and_all_facts(bool create)
    {
        using var h = new ApprovalHookFixture();
        h.Seed.Configure(h.Seed.SignedIn[0].Subject, "Reader"); h.Seed.Configure(h.Seed.SignedIn[1].Subject, "Reader");
        if (!create) h.ExistingState("Active");
        Assert.Throws<ApprovalUnavailableException>(() => { if (create) h.Create(); else h.Run("Enter"); });
        Assert.Empty(h.Requests());
        Assert.Equal(create ? "Draft" : "Active", h.Seed.Business().Status);
        Assert.Equal(3, h.Seed.Business().Score);
        using var c = h.Seed.Open();
        Assert.Equal(1, c.ExecuteScalar<int>("SELECT count(*) FROM catalogue_product"));
        Assert.Equal(0, c.ExecuteScalar<int>("SELECT count(*) FROM karu_approval_audit"));
    }

    [PostgresTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void All_skipped_real_completion_refusal_rolls_back_create_or_entry(bool create)
    {
        using var h = new ApprovalHookFixture(autoSkip: true, requiredReason: true);
        if (!create) h.ExistingState("Active");
        var error = Assert.Throws<ApprovalCompletionException>(() => { if (create) h.Create(); else h.Run("Enter"); });
        Assert.Equal(ApprovalCompletionStatus.Invalid, error.Status);
        Assert.Contains(error.Errors, e => e.Field == "reason" && e.Code == "required");
        Assert.Empty(h.Requests()); Assert.Equal(create ? "Draft" : "Active", h.Seed.Business().Status);
        using var c = h.Seed.Open();
        Assert.Equal(1, c.ExecuteScalar<int>("SELECT count(*) FROM catalogue_product"));
        Assert.Equal(0, c.ExecuteScalar<int>("SELECT count(*) FROM karu_approval_audit"));
    }

    [PostgresFact]
    public void All_skipped_completion_uses_real_pipeline_and_later_definitions_use_final_state()
    {
        using var h = new ApprovalHookFixture(autoSkip: true, multiple: true);
        var id = h.Create();
        var request = Assert.Single(h.Requests(id)); Assert.Equal("Approved", request.Status);
        Assert.Equal("Skipped", Assert.Single(h.Steps(request.Id)).Status);
        Assert.Equal("Active", h.Records().Get(h.Product, id)!["status"]);
        Assert.Single(h.Seed.Invocations, i => i.Contract == "Catalogue.FinishHandler");
        Assert.Single(h.Seed.AuditRows(request.Id), a => a.Entry.Action == "Completed");
        Assert.DoesNotContain(h.Seed.AuditRows(request.Id), a => a.Entry.Action == "Cancelled");
    }

    [PostgresTheory]
    [InlineData("Enter")]
    [InlineData("Create")]
    public void Subscriber_exit_sees_and_cancels_the_request_started_before_emits(string operation)
    {
        using var h = new ApprovalHookFixture(emitsOn: operation);
        // For create the generated id is 2; for entry it is the existing 1.
        var id = operation == "Create" ? 2L : 1L;
        h.Effects.Add(new WriteRequest.Run("Catalogue.Leave", id, []));
        if (operation == "Create") Assert.Equal(id, h.Create()); else h.Enter();
        var request = Assert.Single(h.Requests(id)); Assert.Equal("Cancelled", request.Status);
        Assert.Equal("Active", h.Records().Get(h.Product, id)!["status"]);
        Assert.Equal(new[] { "Requested", "StepActivated", "Cancelled" }, h.Seed.AuditRows(request.Id).Select(a => a.Entry.Action));
        Assert.DoesNotContain(h.Seed.Invocations, i => i.Contract == "Catalogue.FinishHandler");
    }

    [PostgresTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void Subscriber_create_or_transition_starts_in_same_root_and_later_refusal_rolls_it_back(bool create)
    {
        using var h = new ApprovalHookFixture(emitsOn: "Touch"); h.ExistingState("Active");
        if (create) h.Effects.Add(new WriteRequest.Create(h.Product.QualifiedName, [new("name", JsonSerializer.SerializeToElement("nested"))]));
        else h.Effects.Add(new WriteRequest.Run("Catalogue.Enter", 1, []));
        h.RefuseAfterEffects = true;
        Assert.Equal(CommandStatus.Invalid, h.Run("Touch").Status);
        using (var c = h.Seed.Open())
        {
            Assert.Equal(0, c.ExecuteScalar<int>("SELECT count(*) FROM karu_approval_request"));
            Assert.Equal(0, c.ExecuteScalar<int>("SELECT count(*) FROM karu_approval_audit"));
            Assert.Equal(1, c.ExecuteScalar<int>("SELECT count(*) FROM catalogue_product"));
        }
        Assert.Equal(("Active", "Original", (string?)null, 3L, 0), h.Seed.Business());
        h.RefuseAfterEffects = false; Assert.Equal(CommandStatus.Ok, h.Run("Touch").Status);
        ApprovalRequest request;
        using (var c = h.Seed.Open()) using (var t = c.BeginTransaction())
            request = Assert.Single(h.Seed.Repository.Requests(c, t, status: "Pending"));
        Assert.Equal("Pending", request.Status); Assert.Equal(h.Seed.SignedIn[0].Id, request.RequestedBy);
        Assert.Equal("System", h.Seed.AuditRows(request.Id).Single(a => a.Entry.Action == "StepActivated").Entry.ActorKind);
        Assert.Equal("Draft", h.Records().Get(h.Product, request.RecordId)!["status"]);
    }

    [PostgresTheory]
    [InlineData("Create")]
    [InlineData("Enter")]
    public void Refused_emits_roll_back_the_new_request_and_original_business_write(string operation)
    {
        using var h = new ApprovalHookFixture(emitsOn: operation); h.RefuseAfterEffects = true;
        if (operation == "Create") Assert.Contains(h.Records().Create(h.Product, JsonSerializer.SerializeToElement(new { name = "new" }), h.Seed.CallerFor()).Errors, e => e.Code == "subscriber");
        else { h.ExistingState("Active"); Assert.Equal(CommandStatus.Invalid, h.Run("Enter").Status); }
        using var c = h.Seed.Open();
        Assert.Equal(0, c.ExecuteScalar<int>("SELECT count(*) FROM karu_approval_request"));
        Assert.Equal(0, c.ExecuteScalar<int>("SELECT count(*) FROM karu_approval_audit"));
        Assert.Equal(1, c.ExecuteScalar<int>("SELECT count(*) FROM catalogue_product"));
        Assert.Equal(3, h.Seed.Business().Score);
    }

    [PostgresFact]
    public void Handler_only_no_write_does_not_fabricate_default_entry()
    {
        using var h = new ApprovalHookFixture();
        var simple = new EntityDef("catalogue", "Product", h.Product.DeclaredFields.Where(f => f.Name != "score"))
            { StateMachines = h.Product.StateMachines, Permissions = h.Product.Permissions };
        var model = h.Model with { Features = [h.Model.Features.Single() with { Entities = [simple, h.Seed.Effect] }] };
        Assert.Equal(CommandStatus.Ok, h.Run("Noop", model).Status);
        Assert.Empty(h.Requests()); Assert.DoesNotContain(h.Seed.Invocations, i => i.Contract == "Catalogue.Score");
        Assert.Equal(3, h.Seed.Business().Score);
    }

    [PostgresFact]
    public void Post_commit_readback_failure_does_not_claim_the_committed_write_was_rolled_back()
    {
        using var h = new ApprovalHookFixture();
        var score = new FieldDef("score", FieldType.Int, "score", Label.ForField("catalogue", "Product", "score"),
            readOnly: true, computed: "Catalogue.Score", stored: false);
        var entity = new EntityDef("catalogue", "Product", h.Product.DeclaredFields.Select(f => f.Name == "score" ? score : f))
            { StateMachines = h.Product.StateMachines, Permissions = h.Product.Permissions };
        var model = h.Model with { Features = [h.Model.Features.Single() with { Entities = [entity, h.Seed.Effect] }] };
        h.Seed.Failure = "calculation";
        Assert.Throws<ExtensionFailedException>(() => h.Records(model).Create(entity, JsonSerializer.SerializeToElement(new { name = "committed" }), h.Seed.CallerFor()));
        using var c = h.Seed.Open();
        Assert.Equal(2, c.ExecuteScalar<int>("SELECT count(*) FROM catalogue_product"));
        Assert.Equal("Pending", c.QuerySingle<string>("SELECT status FROM karu_approval_request"));
    }

    [PostgresFact]
    public void Missing_initiator_is_not_provisioned_and_omitted_collaborators_preserve_standalone_behavior()
    {
        using var h = new ApprovalHookFixture();
        foreach (var caller in new[] { Caller.Unrestricted, Caller.Unrestricted with { Name = "Manager" }, new Caller("unknown", new HashSet<string>(["Manager"])) })
            Assert.Throws<ApprovalUnavailableException>(() => h.Records().Create(h.Product, JsonSerializer.SerializeToElement(new { name = "new" }), caller));
        Assert.Empty(h.Requests());
        var result = new RecordService(h.Seed.Provider, h.Model, h).Create(h.Product, JsonSerializer.SerializeToElement(new { name = "standalone" }));
        Assert.Empty(result.Errors); Assert.Empty(h.Requests((long)result.Record!["id"]!));
    }

    [PostgresFact]
    public void Real_mutually_triggering_completions_share_the_sixteen_operation_bound_and_rollback()
    {
        using var h = new ApprovalHookFixture(autoSkip: true);
        var feature = h.Model.Features.Single();
        var enter = new CommandDef("SystemEnter", "catalogue", h.Product.QualifiedName, CommandKind.Custom,
            new("status", ["Active"], "Draft"), null, [], [], ["System"]) { SystemOnly = true };
        var active = h.Seed.Definition with { Name = "ActiveReview", TriggerState = "Active", OnApproved = new("Catalogue.SystemEnter", []) };
        var leave = new CommandDef("SystemLeave", "catalogue", h.Product.QualifiedName, CommandKind.Custom,
            new("status", ["Draft"], "Active"), null, [], [], ["System"]) { SystemOnly = true };
        var draft = h.Seed.Definition with { OnApproved = new("Catalogue.SystemLeave", []) };
        var model = h.Model with { Features = [feature with { Commands = [.. feature.Commands, enter, leave], Approvals = [draft, active] }] };
        h.Synchronize(model);
        var failure = Assert.Throws<Karu.Data.Records.ExtensionFailedException>(() => h.Records(model).Create(h.Product, JsonSerializer.SerializeToElement(new { name = "loop" }), h.Seed.CallerFor()));
        Assert.Contains("Approval chain exceeds 16 activations/completions:", failure.Failure);
        Assert.Equal(17, failure.Failure.Split(" → ", StringSplitOptions.None).Length);
        using var c = h.Seed.Open();
        Assert.Equal(1, c.ExecuteScalar<int>("SELECT count(*) FROM catalogue_product"));
        Assert.Equal(0, c.ExecuteScalar<int>("SELECT count(*) FROM karu_approval_request"));
        Assert.Equal(0, c.ExecuteScalar<int>("SELECT count(*) FROM karu_approval_audit"));
        Assert.Equal(0, c.ExecuteScalar<int>("SELECT count(*) FROM catalogue_effect"));
    }
}
