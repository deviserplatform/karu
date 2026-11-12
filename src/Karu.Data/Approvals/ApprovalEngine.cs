using Dapper;
using Karu.Data.Platform;
using Karu.Data.Query;
using Karu.Data.Records;
using Karu.Extensions.Sdk;
using Karu.Metamodel;
using SdkContractKind = Karu.Extensions.Sdk.ContractKind;

namespace Karu.Data.Approvals;

/// <summary>Internal activation/progression core. All work uses the caller-owned SaveScope transaction; callbacks must
/// use that same scope. Conditions use QueryResolver.Matching (ADR-0002 null/case parity), never a second evaluator.
/// Role eligibility is current configured membership intersected with durable users, frozen at activation; resolver
/// subjects are likewise frozen and must already be configured and provisioned.</summary>
internal sealed class ApprovalEngine(ApprovalRepository repository, ApprovalAuditWriter audit)
{
    /// <summary>Create Pending request and ordered Waiting snapshots, skip false conditions, then activate at most one
    /// step. Starting requires a persisted initiating actor and the exact resolved model commit. Resolver invocation
    /// reads this target through the same transaction, fills readable calculations, and uses the existing extension channel.</summary>
    public long Activate(SaveScope scope, ApprovalDef definition, EntityDef entity, long recordId,
        Action<SaveScope, ApprovalRequest, ApprovalCompletionDef, string?> completion)
    {
        var actor = scope.InitiatingActor ?? throw new ApprovalUnavailableException(null, null, missingInitiator: true);
        var modelCommit = scope.ModelCommit ?? throw new InvalidOperationException("Approval activation requires the resolved model commit.");
        scope.ApprovalChain.Advance(definition.QualifiedName);
        var now = UtcNow();
        var entityType = repository.FindDefinition(scope.Connection, scope.Transaction, definition.QualifiedName)
            ?? throw new InvalidOperationException($"Approval definition '{definition.QualifiedName}' is not registered.");
        var steps = definition.Steps.Select((step, index) => new ApprovalStepCreate(index + 1, step.Name,
            CanonicalRule(step.Rule), step.Approver.Kind == ApprovalApproverKind.Role ? "Role" : "Resolver",
            step.Approver.Kind == ApprovalApproverKind.Role ? step.Approver.Name : null)).ToArray();
        var requestId = repository.CreateRequest(scope.Connection, scope.Transaction,
            new ApprovalRequestCreate(entityType.Id, recordId, "Pending", modelCommit, actor.Id,
                now, definition.TriggerField, definition.TriggerState), steps);
        Append(scope, requestId, null, "Requested", actor.Id, "User", null);
        var snapshots = repository.Steps(scope.Connection, scope.Transaction, requestId);
        for (var i = 0; i < definition.Steps.Count; i++)
        {
            var stepDef = definition.Steps[i];
            var step = snapshots[i];
            if (stepDef.When is not null && !Matches(scope, entity, recordId, stepDef.When))
            {
                if (!repository.TransitionStep(scope.Connection, scope.Transaction, step.Id, "Waiting", "Skipped", now))
                    throw new InvalidOperationException("Approval step transition conflicted during activation.");
                Append(scope, requestId, null, "StepSkipped", scope.InitiatingActor?.Id, "System", null);
                continue;
            }
            var users = ResolveUsers(scope, stepDef, entity, recordId);
            var threshold = Required(stepDef.Rule, users.Count);
            if (users.Count == 0 || threshold > users.Count)
                throw new ApprovalUnavailableException(definition.QualifiedName, stepDef.Name);
            if (!repository.TransitionStep(scope.Connection, scope.Transaction, step.Id, "Waiting", "Active", now))
                throw new InvalidOperationException("Approval step transition conflicted during activation.");
            foreach (var user in users) repository.AddAssignment(scope.Connection, scope.Transaction, step.Id, user.Id);
            Append(scope, requestId, null, "StepActivated", scope.InitiatingActor?.Id, "System", null);
            Notify(scope, definition, entity, recordId, ApprovalNotificationEvent.Requested, stepDef.Name, users, actor.Id);
            return requestId;
        }
        var allSkippedAt = UtcNow();
        if (!repository.TransitionRequest(scope.Connection, scope.Transaction, requestId, "Pending", "Approved", allSkippedAt))
            throw new InvalidOperationException("All-skipped approval request could not be completed.");
        Complete(scope, requestId, definition, entity, true, string.Empty, completion);
        return requestId;
    }

    /// <summary>Apply one already-authorized pending decision. Threshold counts use the frozen assignments. First rejection
    /// is terminal. The callback executes after terminal staging and in the exact same scope; exceptions must reach root rollback.</summary>
    internal void Decide(SaveScope scope, ApprovalRequest request, ApprovalStep active, ApprovalAssignment assignment,
        ApprovalDef definition, EntityDef entity,
        string decision, string comment,
        Action<SaveScope, ApprovalRequest, ApprovalCompletionDef, string?> completion)
    {
        if (scope.ModelCommit is null) throw new InvalidOperationException("Approval progression requires the resolved model commit.");
        if (decision is not ("Approved" or "Rejected")) throw new ArgumentException("Decision must be Approved or Rejected.", nameof(decision));
        ValidateDecisionContext(scope, request, active, assignment, definition, entity);
        var at = UtcNow();
        if (!repository.DecideAssignment(scope.Connection, scope.Transaction, assignment.Id, decision, comment, at))
            throw new InvalidOperationException("Approval assignment is no longer pending.");
        Append(scope, request.Id, assignment.Id, "Decided", assignment.ApproverId, "User", comment);
        Notify(scope, definition, entity, request.RecordId, ApprovalNotificationEvent.Decided, active.StepName, null, request.RequestedBy);
        if (decision == "Rejected")
        {
            if (!repository.TransitionStep(scope.Connection, scope.Transaction, active.Id, "Active", "Cancelled", at) ||
                !repository.TransitionRequest(scope.Connection, scope.Transaction, request.Id, "Pending", "Rejected", at))
                throw new InvalidOperationException("Approval rejection conflicted with a terminal transition.");
            CancelRemaining(scope, request.Id);
            Complete(scope, request.Id, definition, entity, false, comment, completion);
            return;
        }
        var assignments = repository.Assignments(scope.Connection, scope.Transaction, active.Id);
        var approvals = assignments.Count(a => a.Status == "Approved");
        var rule = ParseRule(active.Rule);
        var required = Required(rule, assignments.Count);
        if (approvals < required) return;
        if (!repository.TransitionStep(scope.Connection, scope.Transaction, active.Id, "Active", "Approved", at))
            throw new InvalidOperationException("Approval step transition conflicted with its decision.");
        repository.CancelAssignments(scope.Connection, scope.Transaction, active.Id);
        var steps = repository.Steps(scope.Connection, scope.Transaction, request.Id);
        var passedActive = false;
        foreach (var next in steps)
        {
            if (!passedActive) { if (next.Id == active.Id) passedActive = true; continue; }
            var defStep = definition.Steps[next.StepNo - 1];
            if (defStep.When is not null && !Matches(scope, entity, request.RecordId, defStep.When))
            {
                if (!repository.TransitionStep(scope.Connection, scope.Transaction, next.Id, "Waiting", "Skipped", at))
                    throw new InvalidOperationException("Approval step transition conflicted during progression.");
                Append(scope, request.Id, null, "StepSkipped", scope.InitiatingActor?.Id, "System", null);
                continue;
            }
            var users = ResolveUsers(scope, defStep, entity, request.RecordId);
            var needed = Required(defStep.Rule, users.Count);
            if (users.Count == 0 || needed > users.Count)
                throw new ApprovalUnavailableException(definition.QualifiedName, defStep.Name);
            if (!repository.TransitionStep(scope.Connection, scope.Transaction, next.Id, "Waiting", "Active", at))
                throw new InvalidOperationException("Approval step transition conflicted during progression.");
            foreach (var user in users) repository.AddAssignment(scope.Connection, scope.Transaction, next.Id, user.Id);
            Append(scope, request.Id, null, "StepActivated", scope.InitiatingActor?.Id, "System", null);
            Notify(scope, definition, entity, request.RecordId, ApprovalNotificationEvent.Requested, defStep.Name, users, request.RequestedBy);
            return;
        }
        if (!repository.TransitionRequest(scope.Connection, scope.Transaction, request.Id, "Pending", "Approved", at))
            throw new InvalidOperationException("Approval request conflicted with its terminal transition.");
        Complete(scope, request.Id, definition, entity, true, comment, completion);
    }

    private void ValidateDecisionContext(SaveScope scope, ApprovalRequest suppliedRequest, ApprovalStep suppliedStep,
        ApprovalAssignment suppliedAssignment, ApprovalDef definition, EntityDef entity)
    {
        var model = scope.Pipeline.Model;
        if (!model.Approvals.Any(current => ReferenceEquals(current, definition)) ||
            !ReferenceEquals(model.FindEntity(definition.Entity), entity) ||
            !StringComparer.Ordinal.Equals(scope.ModelCommit, suppliedRequest.ModelCommit))
            throw new InvalidOperationException("Approval decision context does not match the current model.");

        var request = repository.GetRequest(scope.Connection, scope.Transaction, suppliedRequest.Id);
        var persistedDefinition = request is null ? null : repository.GetDefinition(scope.Connection, scope.Transaction, request.DefinitionId);
        var entityType = persistedDefinition is null ? null : repository.GetEntityType(scope.Connection, scope.Transaction, persistedDefinition.EntityTypeId);
        if (request is null || request != suppliedRequest || request.Status != "Pending" ||
            persistedDefinition is null || persistedDefinition.QualifiedName != definition.QualifiedName ||
            entityType is null || entityType.QualifiedName != entity.QualifiedName ||
            request.TriggerField != definition.TriggerField || request.TriggerState != definition.TriggerState)
            throw new InvalidOperationException("Approval request is stale or inconsistent with its definition.");

        var steps = repository.Steps(scope.Connection, scope.Transaction, request.Id);
        if (steps.Count != definition.Steps.Count || steps.Select((snapshot, index) =>
                snapshot.StepNo == index + 1 && snapshot.StepName == definition.Steps[index].Name &&
                snapshot.Rule == CanonicalRule(definition.Steps[index].Rule) &&
                snapshot.ApproverKind == (definition.Steps[index].Approver.Kind == ApprovalApproverKind.Role ? "Role" : "Resolver") &&
                snapshot.ApproverRole == (definition.Steps[index].Approver.Kind == ApprovalApproverKind.Role ? definition.Steps[index].Approver.Name : null))
            .Any(matches => !matches))
            throw new InvalidOperationException("Approval step snapshots do not match the current definition.");

        var step = repository.GetStep(scope.Connection, scope.Transaction, suppliedStep.Id);
        var assignment = repository.GetAssignment(scope.Connection, scope.Transaction, suppliedAssignment.Id);
        if (step is null || step != suppliedStep || step.RequestId != request.Id || step.Status != "Active" ||
            assignment is null || assignment != suppliedAssignment || assignment.StepId != step.Id || assignment.Status != "Pending")
            throw new InvalidOperationException("Approval decision lineage is stale or inconsistent.");
    }

    internal static int Required(ApprovalRuleDef rule, int frozenAssigneeCount) => rule.Kind switch
    {
        ApprovalRuleKind.Any => 1,
        ApprovalRuleKind.All => frozenAssigneeCount,
        ApprovalRuleKind.AtLeast => rule.AtLeast,
        _ => throw new ArgumentOutOfRangeException(nameof(rule))
    };

    private IReadOnlyList<PlatformUser> ResolveUsers(SaveScope scope, ApprovalStepDef step, EntityDef entity, long recordId)
    {
        if (step.Approver.Kind == ApprovalApproverKind.Role)
            return FindRoleUsers(scope, step.Approver.Name);
        var contract = step.Approver.Resolver ?? throw new InvalidOperationException("Resolver step has no contract.");
        if (scope.Pipeline.Extensions is null) throw new ExtensionFailedException(contract.QualifiedName, "Resolver invocation is unavailable.");
        var current = scope.Pipeline.Reader.Read(scope.Connection, scope.Transaction, entity, recordId)
            ?? throw new ExtensionFailedException(contract.QualifiedName, "Resolver target is no longer available.");
        scope.Pipeline.Calculations.FillNotStored(entity, current);
        var values = current.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
        var record = scope.Pipeline.Calculations.ToEntityRecord(entity, values, false).ToJson();
        var result = scope.Pipeline.Extensions.InvokeAsync(contract.QualifiedName, record).GetAwaiter().GetResult();
        if (result.Failure is { } failure) throw new ExtensionFailedException(contract.QualifiedName, failure);
        if (result.Kind != SdkContractKind.ApproverResolver || result.Approvers is null)
            throw new ExtensionFailedException(contract.QualifiedName, "Resolver returned an invalid result.");
        var subjects = result.Approvers.Distinct(StringComparer.Ordinal).ToArray();
        var users = new List<PlatformUser>();
        foreach (var subject in subjects)
        {
            var user = scope.Pipeline.ApprovalUsers?.Find(subject, scope.Connection, scope.Transaction);
            if (user is null || scope.Pipeline.ApproverDirectory?.Find(subject) is null)
                throw new ExtensionFailedException(contract.QualifiedName, "Resolver selected an unknown or unprovisioned subject.");
            users.Add(user);
        }
        return users;
    }

    private static IReadOnlyList<PlatformUser> FindRoleUsers(SaveScope scope, string role) =>
        scope.Pipeline.ApprovalUsers?.ForRole(role, scope.Pipeline.ApproverDirectory!, scope.Connection, scope.Transaction) ?? [];

    private bool Matches(SaveScope scope, EntityDef entity, long id, ConditionDef condition)
    {
        var q = scope.Pipeline.Dialect.QueryCompiler.Compile(QueryResolver.Matching(scope.Pipeline.Model, entity, [id], condition, scope.Pipeline.Dialect.Values));
        return scope.Connection.ExecuteScalar<long>(q.Count.Sql, q.Count.Parameters, scope.Transaction) != 0;
    }

    private void Complete(SaveScope scope, long requestId, ApprovalDef definition, EntityDef entity, bool approved, string? comment,
        Action<SaveScope, ApprovalRequest, ApprovalCompletionDef, string?> callback)
    {
        scope.ApprovalChain.Advance(definition.QualifiedName);
        var request = repository.GetRequest(scope.Connection, scope.Transaction, requestId)!;
        callback(scope.AsTrustedPlatform(requestId), request, approved ? definition.OnApproved : definition.OnRejected, comment);
        Append(scope, requestId, null, "Completed", scope.InitiatingActor?.Id, "System", comment);
        Notify(scope, definition, entity, request.RecordId, ApprovalNotificationEvent.Completed, null, null, request.RequestedBy);
    }

    /// <summary>add-notifications D7: fires the rules of <paramref name="definition"/> for <paramref name="notificationEvent"/>
    /// whose step filter is empty or equals <paramref name="step"/> (null for <c>completed</c>, which takes none). The record
    /// is read in this transaction now (stored values only); a standalone service (no notification service) fires nothing.</summary>
    private static void Notify(SaveScope scope, ApprovalDef definition, EntityDef entity, long recordId,
        ApprovalNotificationEvent notificationEvent, string? step, IReadOnlyList<PlatformUser>? approvers, long requesterId)
    {
        if (scope.Pipeline.Notifications is not { } notifications) return;
        var rules = scope.Pipeline.Model.NotificationsOnApproval(definition.QualifiedName, notificationEvent)
            .Where(rule => rule.Trigger.Step is null || StringComparer.Ordinal.Equals(rule.Trigger.Step, step)).ToList();
        if (rules.Count == 0) return;
        var record = scope.Pipeline.Reader.Read(scope.Connection, scope.Transaction, entity, recordId);
        if (record is null) return;
        foreach (var rule in rules) notifications.Fire(scope, rule, entity, recordId, record, approvers, requesterId);
    }

    private void CancelRemaining(SaveScope scope, long requestId)
    {
        var at = UtcNow();
        foreach (var step in repository.Steps(scope.Connection, scope.Transaction, requestId))
        {
            repository.CancelAssignments(scope.Connection, scope.Transaction, step.Id);
            if (step.Status is "Waiting" or "Active") repository.TransitionStep(scope.Connection, scope.Transaction, step.Id, step.Status, "Cancelled", at);
        }
    }

    private void Append(SaveScope scope, long requestId, long? assignmentId, string action, long? actor, string actorKind, string? comment) =>
        audit.Append(scope.Connection, scope.Transaction, new ApprovalAuditEntry(requestId, assignmentId, action, actor, actorKind,
            null, null, null, comment, scope.ModelCommit!, scope.ModelCommit!, UtcNow()));

    private static string CanonicalRule(ApprovalRuleDef rule) => rule.Kind switch
    { ApprovalRuleKind.Any => "any", ApprovalRuleKind.All => "all", ApprovalRuleKind.AtLeast => $"atLeast {rule.AtLeast}", _ => throw new ArgumentOutOfRangeException(nameof(rule)) };
    private static ApprovalRuleDef ParseRule(string rule) => rule switch
    { "any" => ApprovalRuleDef.Any, "all" => ApprovalRuleDef.All, _ when rule.StartsWith("atLeast ", StringComparison.Ordinal) => ApprovalRuleDef.AtLeastCount(int.Parse(rule.AsSpan(8), System.Globalization.CultureInfo.InvariantCulture)), _ => throw new InvalidOperationException("Stored approval rule is invalid.") };
    private static DateTime UtcNow() { var now = DateTime.UtcNow; return new DateTime(now.Ticks - now.Ticks % TimeSpan.TicksPerMillisecond, DateTimeKind.Utc); }
}
