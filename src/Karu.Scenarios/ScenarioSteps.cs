using System.Data.Common;
using System.Text.Json;
using System.Text.Json.Nodes;
using Karu.Data.Approvals;
using Karu.Data.Commands;
using Karu.Data.Records;
using Karu.Extensions.Sdk;
using Karu.Metamodel;
using Karu.Model.Scenarios;

namespace Karu.Scenarios;

/// <summary>External-user authorization followed by the normal root engine transaction for every action.</summary>
public sealed class ScenarioSteps(ScenarioContext context)
{
    readonly ScenarioRecordResolver resolver = new(context.Provider, context.Model);

    public ScenarioStepResult Execute(string feature, ScenarioStep step)
    {
        var observer = context.Invoker as ScenarioRuleObserver;
        observer?.Reset();
        context.ResetPortCalls();
        try
        {
            var result = Dispatch(feature, step);
            if (context.PortCalls.Any(c => c.Outcome != Karu.Extensions.PortCallOutcome.Succeeded))
                return Failure("A connector call failed during the scenario action.");
            if (observer?.Faulted == true) return Failure("An extension invocation failed.");
            if (result.Outcome == ScenarioOutcome.Rejected)
                return result with { FailedRules = observer?.Correlate(result.Errors) ?? [] };
            return result;
        }
        catch (ScenarioFailure failure) { return new(ScenarioOutcome.UnexpectedFailure, [], [], failure.Problem); }
        catch (ApprovalCompletionException error) when (error.Status != ApprovalCompletionStatus.NotFound)
        { return Refused(error.Errors); }
        catch (ApprovalDecisionException error) when (error.Error == ApprovalDecisionError.Forbidden)
        { return ScenarioStepResult.Forbidden; }
        catch (ApprovalDecisionException error) when (error.Error is ApprovalDecisionError.InvalidComment or ApprovalDecisionError.InvalidDecision)
        { return Refused([new(error.Field, error.Code, error.Message)]); }
        catch (ApprovalDecisionException error) { return Failure(error.Message); }
        catch { return Failure("Scenario action failed; extension, connector or storage details are suppressed."); }

        ScenarioStepResult Failure(string actual) => ScenarioStepResult.Failure(ScenarioLocation.At(step.Source), actual);
        ScenarioStepResult Refused(IReadOnlyList<FieldError> errors) => observer?.Faulted == true || context.PortCalls.Any(c => c.Outcome != Karu.Extensions.PortCallOutcome.Succeeded)
            ? Failure("An extension or connector invocation failed.")
            : ScenarioStepResult.Refusal(errors) with { FailedRules = observer?.Correlate(errors) ?? [] };
    }

    ScenarioStepResult Dispatch(string feature, ScenarioStep step)
    {
        var caller = context.CallerFor(step.Identity);
        if (step.Action is ScenarioAction.Approve or ScenarioAction.Reject) return Decide(feature, step, caller);
        CommandDef? command = null;
        EntityDef entity;
        if (step.Action == ScenarioAction.Command)
        {
            var name = Qualified(feature, step.Command!.Text);
            command = context.Model.Commands.Single(c => c.QualifiedName == name);
            if (command.Kind != CommandKind.Custom) throw new InvalidOperationException("A custom step cannot run a kind command.");
            if (!Access.Allows(context.Model, command, caller)) return ScenarioStepResult.Forbidden;
            entity = context.Model.FindEntity(command.Entity)!;
        }
        else
        {
            entity = resolver.Entity(feature, step.Entity!.Text);
            var action = step.Action switch { ScenarioAction.Create => StandardAction.Create, ScenarioAction.Update => StandardAction.Update, _ => StandardAction.Delete };
            if (!Access.Allows(context.Model, entity, action, caller)) return ScenarioStepResult.Forbidden;
        }
        RecordKey? id = null;
        JsonElement body;
        using (var connection = context.Provider.Connections.Open())
        using (var transaction = context.Provider.BeginReadTransaction(connection))
        {
            if (step.Action != ScenarioAction.Create) id = resolver.Resolve(entity, step.Selector!, connection, transaction);
            body = JsonSerializer.SerializeToElement(Body(step.Values, command?.Input ?? entity.Fields, entity, connection, transaction));
        }
        if (command != null)
        {
            var result = context.Commands.Run(command, id!, body, caller);
            return result.Status == CommandStatus.NotFound ? Missing(step) : Outcome(result.IsOk, result.Errors);
        }
        switch (step.Action)
        {
            case ScenarioAction.Create:
                var created = context.Records.Create(entity, body, caller);
                return Outcome(created.IsValid, created.Errors);
            case ScenarioAction.Update:
                var updated = context.Records.Update(entity, id!, body, caller);
                return updated.NotFound ? Missing(step) : Outcome(updated.IsValid, updated.Errors);
            default:
                var deleted = context.Records.Delete(entity, id!, caller);
                return deleted.Status == DeleteStatus.Missing ? Missing(step) : Outcome(deleted.IsDeleted, deleted.Errors);
        }
    }

    ScenarioStepResult Decide(string feature, ScenarioStep step, Caller caller)
    {
        long assignmentId;
        using (var connection = context.Provider.Connections.Open())
        using (var transaction = context.Provider.BeginReadTransaction(connection))
        {
            var targets = new List<(EntityDef Entity, RecordKey Id)>();
            var definitions = context.Model.Approvals.Where(d => d.Feature == feature && d.Steps.Any(s => s.Name == step.ApprovalStep!.Text)).ToArray();
            foreach (var entity in definitions.Select(d => context.Model.FindEntity(d.Entity)!).Distinct())
                targets.AddRange(resolver.Find(entity, step.Selector!, connection, transaction).Select(id => (entity, id)));
            if (targets.Count != 1) return ScenarioStepResult.Failure(ScenarioLocation.At(step.Selector!.Source), "Approval selector matched " + targets.Count + " distinct live targets; expected exactly one.");
            var target = targets[0];
            var repository = new ApprovalRepository(context.Provider);
            var requests = definitions.Where(d => d.Entity == target.Entity.QualifiedName)
                .Select(d => repository.FindDefinition(connection, transaction, d.QualifiedName))
                .Where(d => d != null).SelectMany(d => repository.Requests(connection, transaction, d!.Id, target.Id)).ToArray();
            if (requests.Length != 1) return ScenarioStepResult.Failure(ScenarioLocation.At(step.Selector!.Source), "Approval selector matched " + requests.Length + " requests; expected exactly one.");
            var selected = repository.Steps(connection, transaction, requests[0].Id).SingleOrDefault(s => s.StepName == step.ApprovalStep!.Text);
            if (selected == null) return ScenarioStepResult.Failure(ScenarioLocation.At(step.ApprovalStep!.Source), "The approval request has no such step.");
            var actor = context.Identities.Single(i => i.Subject == caller.Subject);
            var assignments = repository.Assignments(connection, transaction, selected.Id).Where(a => a.ApproverId == actor.UserId).ToArray();
            if (assignments.Length != 1) return ScenarioStepResult.Failure(ScenarioLocation.At(step.Identity.Source), "The actor has no unique assignment for this approval step.");
            assignmentId = assignments[0].Id;
        }
        context.Decisions.Decide(assignmentId, step.Action == ScenarioAction.Approve ? "Approved" : "Rejected", step.Comment, caller);
        return ScenarioStepResult.Success;
    }

    JsonObject Body(ScenarioMap values, IReadOnlyList<FieldDef> fields, EntityDef entity, DbConnection connection, DbTransaction transaction)
    {
        var body = new JsonObject();
        foreach (var entry in values.Entries)
        {
            var name = entry.Key.Value;
            if (fields.FirstOrDefault(f => f.Name == name) is { } field)
            {
                if (field.Type == FieldType.Ref && entry.Value is ScenarioScalar { Kind: not ScenarioScalarKind.Null } selector)
                    body[name] = KeyValues.ToJsonNode(resolver.Resolve(context.Model.FindEntity(field.Target!.QualifiedName)!, selector, connection, transaction));
                else if (field.Type == FieldType.Value && entry.Value is ScenarioMap map)
                    body[name] = Body(map, field.Parts, entity, connection, transaction);
                else body[name] = Literal(entry.Value);
            }
            else if (entity.Child(name) is { } child && entry.Value is ScenarioList list)
            {
                var childEntity = context.Model.FindEntity(child.Entity)!;
                body[name] = new JsonArray(list.Items.Select(item => (JsonNode?)Body((ScenarioMap)item, childEntity.Fields, childEntity, connection, transaction)).ToArray());
            }
            else body[name] = Literal(entry.Value);
        }
        return body;
    }

    static JsonNode? Literal(ScenarioValue value) => value switch
    {
        ScenarioScalar { Kind: ScenarioScalarKind.Null } => null,
        ScenarioScalar { Kind: ScenarioScalarKind.String } s => JsonValue.Create(s.Text),
        ScenarioScalar { Kind: ScenarioScalarKind.Boolean } s => JsonValue.Create(bool.Parse(s.Text)),
        ScenarioScalar s => Number(s.Text),
        ScenarioMap map => new JsonObject(map.Entries.Select(e => new KeyValuePair<string, JsonNode?>(e.Key.Value, Literal(e.Value)))),
        ScenarioList list => new JsonArray(list.Items.Select(Literal).ToArray()),
        _ => throw new InvalidOperationException("Unsupported scenario value.")
    };

    // YAML permits .5, 1., +02 and leading zeroes; JSON numbers do not. Normalize spelling,
    // retaining every digit and exponent so the engine still validates range and precision itself.
    static JsonNode? Number(string text)
    {
        var sign = text.StartsWith('-') ? "-" : "";
        text = text.TrimStart('+', '-');
        var exponentAt = text.IndexOfAny(['e', 'E']);
        var exponent = exponentAt < 0 ? "" : text[exponentAt..];
        var mantissa = exponentAt < 0 ? text : text[..exponentAt];
        var dot = mantissa.IndexOf('.');
        var whole = (dot < 0 ? mantissa : mantissa[..dot]).TrimStart('0');
        if (whole.Length == 0) whole = "0";
        var fraction = dot < 0 ? "" : "." + (dot == mantissa.Length - 1 ? "0" : mantissa[(dot + 1)..]);
        return JsonNode.Parse(sign + whole + fraction + exponent);
    }

    static string Qualified(string feature, string name) => name.Contains('.') ? name : Naming.PascalCase(feature) + "." + name;
    static ScenarioStepResult Missing(ScenarioStep step) => ScenarioStepResult.Failure(ScenarioLocation.At(step.Selector!.Source), "The selected record was not found or is hidden from this caller.");
    static ScenarioStepResult Outcome(bool success, IReadOnlyList<FieldError> errors) => success ? ScenarioStepResult.Success
        : errors.Count == 0 || errors.Any(e => e.Code is "notFound" or "modelChanged")
            ? new(ScenarioOutcome.UnexpectedFailure, errors, []) : ScenarioStepResult.Refusal(errors);
}
