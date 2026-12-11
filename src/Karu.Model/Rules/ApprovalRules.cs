using Karu.Model.Diagnostics;
using Karu.Model.Yaml;

namespace Karu.Model.Rules;

/// <summary>Approval semantics on positioned YAML, before the immutable graph is built. Structural errors stay
/// with schema validation; independent semantic failures are accumulated rather than throwing in the builder.</summary>
static class ApprovalRules
{
    public static void Check(LoadedModel model, List<Diagnostic> diags)
    {
        var table = CommandRules.Symbols(model);
        for (var i = 0; i < table.Features.Count; i++)
        {
            var f = table.Features[i];
            if (f.Incomplete || CommandRules.HasStructuralErrors(model.Features[i].App!.Path, diags)) continue;
            foreach (var (key, node) in (f.App!["approvals"] as YMap)?.Entries ?? [])
            {
                CheckName(f, model.Features[i].Ui?.Root as YMap, key, diags);
                if (node is not YMap approval || approval["on"] is not YScalar on) continue;
                var ctx = $"approval '{key.Value}'";
                var entity = OwnEntity(f, on, ctx, diags);
                if (entity != null && !AggregateRules.Misuse(entity, on, on.Value, diags))
                    KeyRules.Refuse(entity, on, on.Value, "and approval rules are refused on a composite-keyed entity", diags);
                if (entity != null) CheckTrigger(f, entity, on, approval, ctx, diags);
                var names = new HashSet<string>(StringComparer.Ordinal);
                foreach (var step in (approval["steps"] as YSeq)?.Items.OfType<YMap>() ?? [])
                {
                    if (step["name"] is YScalar name && !names.Add(name.Value))
                        diags.Add(Diagnostic.Error(name, Codes.DuplicateApprovalStep,
                            $"{ctx} repeats step name '{name.Value}'; step names must be unique within an approval"));
                    CheckApprover(model, f, entity, step, ctx, diags);
                    if (entity != null && step["when"] is { } when)
                        QueryRules.ReadCondition(when, p => QueryRules.ResolvePath(table, entity, p, ctx, diags), ctx, diags,
                            "approval conditions take no parameters");
                }
                foreach (var completion in new[] { "onApproved", "onRejected" })
                    CheckCompletion(model, table, f, entity, approval, completion, ctx, diags);
            }
        }
    }

    static void CheckName(FeatureSymbols f, YMap? ui, YScalar key, List<Diagnostic> diags)
    {
        var name = key.Value;
        var kind = f.Entities.ContainsKey(name) ? "an entity" : f.Queries.ContainsKey(name) ? "a query"
            : (f.App?["commands"] as YMap)?.KeyOf(name) != null ? "a command"
            : (f.App?["contracts"] as YMap)?.KeyOf(name) != null ? "a contract"
            : (f.App?["events"] as YMap)?.KeyOf(name) != null ? "an event"
            : (ui?["pages"] as YMap)?.KeyOf(name) != null || new[] { "List", "Detail", "Create" }.Any(suffix =>
                name.EndsWith(suffix, StringComparison.Ordinal) && name.Length > suffix.Length
                && f.Entities.ContainsKey(name[..^suffix.Length])) ? "a page" : null;
        if (kind != null)
            diags.Add(Diagnostic.Error(key, Codes.DuplicateElementName,
                $"'{name}' is already {kind} in this feature; approvals share the element namespace, so rename the approval"));
    }

    static EntitySymbol? OwnEntity(FeatureSymbols f, YScalar on, string ctx, List<Diagnostic> diags)
    {
        var name = LocalName(f, on.Value);
        if (name == null)
            diags.Add(Diagnostic.Error(on, Codes.ApprovalTarget, $"{ctx} must name an entity of its own feature '{f.Qualifier}'"));
        else if (f.Entities.TryGetValue(name, out var entity)) return entity;
        else
            diags.Add(Diagnostic.Error(on, Codes.ApprovalTarget,
                $"{ctx} names no entity '{on.Value}' of its own feature '{f.Qualifier}'" +
                (Kind(f, name) is { } kind ? $"; '{name}' is {kind}" : Hint(name, f.Entities.Keys))));
        return null;
    }

    static void CheckTrigger(FeatureSymbols f, EntitySymbol entity, YScalar on, YMap approval, string ctx, List<Diagnostic> diags)
    {
        var machines = ((f.App!["stateMachines"] as YMap)?.Entries ?? [])
            .Where(e => e.Key.Value.StartsWith(entity.Name + ".", StringComparison.Ordinal)).ToList();
        if (machines.Count != 1)
        {
            diags.Add(Diagnostic.Error(on, Codes.ApprovalTarget,
                $"{ctx} requires an entity with exactly one state machine; '{entity.Name}' has {machines.Count}"));
            return;
        }
        var fieldName = machines[0].Key.Value[(entity.Name.Length + 1)..];
        // Invalid machine targets are already reported by CommandRules (KARU801).
        if (entity.Fields?[fieldName] is not YMap field || (field["type"] as YScalar)?.Value != "enum") return;
        if ((approval["trigger"] as YMap)?["enters"] is not YScalar state) return;
        var values = ((field["values"] as YSeq)?.Items ?? []).OfType<YScalar>().Select(v => v.Value).ToList();
        if (!values.Contains(state.Value))
            diags.Add(Diagnostic.Error(state, Codes.ApprovalTarget,
                $"{ctx} trigger '{state.Value}' is not a value of '{entity.Name}.{fieldName}'" + Hint(state.Value, values)));
    }

    static void CheckApprover(LoadedModel model, FeatureSymbols f, EntitySymbol? entity, YMap step, string ctx, List<Diagnostic> diags)
    {
        if (step["approvers"] is not YMap source) return;
        if (source["role"] is YScalar role)
        {
            var roles = (((model.Manifest?.Root as YMap)?["roles"] as YSeq)?.Items ?? [])
                .OfType<YScalar>().Select(s => s.Value).Where(s => s != "System").ToList();
            if (role.Value == "System" || !roles.Contains(role.Value))
                diags.Add(Diagnostic.Error(role, Codes.ApprovalApprover,
                    $"{ctx} requires a declared ordinary role, never System; '{role.Value}' is not a declared ordinary role" + Hint(role.Value, roles)));
            return;
        }
        if (source["resolver"] is not YScalar resolver) return;
        var name = LocalName(f, resolver.Value);
        var contracts = f.App!["contracts"] as YMap;
        if (name == null)
            diags.Add(Diagnostic.Error(resolver, Codes.ApprovalApprover, $"{ctx} requires a same-feature approverResolver contract"));
        else if (contracts?[name] is not YMap contract)
            diags.Add(Diagnostic.Error(resolver, Codes.ApprovalApprover,
                $"{ctx} names no resolver contract '{resolver.Value}'" + (Kind(f, name) is { } kind ? $"; '{name}' is {kind}"
                    : Hint(name, contracts?.Entries.Select(e => e.Key.Value) ?? []))));
        else if ((contract["kind"] as YScalar)?.Value != "approverResolver")
            diags.Add(Diagnostic.Error(resolver, Codes.ApprovalApprover,
                $"{ctx} requires an approverResolver, but '{resolver.Value}' is {ContractRules.KindText((contract["kind"] as YScalar)?.Value)}"));
        else if (entity != null && contract["input"] is YScalar input && LocalName(f, input.Value) != entity.Name)
            diags.Add(Diagnostic.Error(resolver, Codes.ApprovalApprover,
                $"{ctx} resolver '{resolver.Value}' must have input '{entity.QualifiedName}', not '{input.Value}'"));
    }

    static void CheckCompletion(LoadedModel model, SymbolTable table, FeatureSymbols f, EntitySymbol? entity,
        YMap approval, string completion, string ctx, List<Diagnostic> diags)
    {
        var node = approval[completion];
        var commandNode = node as YScalar ?? (node as YMap)?["command"] as YScalar;
        if (commandNode == null) return;
        var text = commandNode.Value;
        var dot = text.IndexOf('.');
        var target = dot < 0 ? f : table.Find(text[..dot]);
        if (target == null)
        {
            diags.Add(Diagnostic.Error(commandNode, Codes.ApprovalCompletion,
                $"{ctx} {completion} names unknown feature '{text[..dot]}'" + Hint(text[..dot], table.Features.Select(x => x.Qualifier))));
            return;
        }
        var index = table.Features.IndexOf(target);
        if (target.Incomplete || CommandRules.HasStructuralErrors(model.Features[index].App!.Path, diags)) return;
        var name = dot < 0 ? text : text[(dot + 1)..];
        var commands = target.App!["commands"] as YMap;
        if (commands?[name] is not YMap command)
        {
            diags.Add(Diagnostic.Error(commandNode, Codes.ApprovalCompletion,
                $"{ctx} {completion} names no command '{text}'" + (Kind(target, name) is { } kind ? $"; '{name}' is {kind}"
                    : Hint(name, commands?.Entries.Select(e => e.Key.Value) ?? []))));
            return;
        }
        if (command.KeyOf("kind") != null)
            diags.Add(Diagnostic.Error(commandNode, Codes.ApprovalCompletion, $"{ctx} {completion} requires a custom command, not a standard CRUD command"));
        else if (!AccessRules.IsSystemOnly((target.App["permissions"] as YMap)?[name]))
            diags.Add(Diagnostic.Error(commandNode, Codes.ApprovalCompletion, $"{ctx} {completion} requires exactly [System] permission on '{text}'"));
        if (entity != null && command["on"] is YScalar on
            && ReferenceRules.Resolve(table, target, on, "", null)?.QualifiedName != entity.QualifiedName)
            diags.Add(Diagnostic.Error(commandNode, Codes.ApprovalCompletion,
                $"{ctx} {completion} must target a command on the same entity '{entity.QualifiedName}'"));

        var inputs = command["input"] as YMap;
        var bindings = (node as YMap)?["input"] as YMap;
        foreach (var (key, value) in bindings?.Entries ?? [])
        {
            if (inputs?[key.Value] is not YMap input)
                diags.Add(Diagnostic.Error(key, Codes.ApprovalInput,
                    $"{ctx} {completion} binds unknown input '{key.Value}' of '{text}'" + Hint(key.Value, inputs?.Entries.Select(e => e.Key.Value) ?? [])));
            else if (input["ref"] != null || (input["type"] as YScalar)?.Value != "string")
                diags.Add(Diagnostic.Error(value, Codes.ApprovalInput,
                    $"{ctx} {completion} $comment requires a string input; '{key.Value}' is not a string input"));
        }
        foreach (var (key, input) in inputs?.Entries ?? [])
            if ((input as YMap)?["required"] is YScalar required && YamlTreeLoader.ScalarToJson(required).Value is true
                && bindings?.KeyOf(key.Value) == null)
                diags.Add(Diagnostic.Error(approval.KeyOf(completion)!, Codes.ApprovalInput,
                    $"{ctx} {completion} must bind required input '{key.Value}' of '{text}' to $comment"));
    }

    static string? LocalName(FeatureSymbols f, string text)
    {
        var dot = text.IndexOf('.');
        return dot < 0 ? text : text[..dot] == f.Qualifier ? text[(dot + 1)..] : null;
    }

    static string Hint(string text, IEnumerable<string> candidates)
    {
        var names = candidates.ToList();
        return ReferenceRules.Suggest(text, names) is { } suggestion ? $"; did you mean '{suggestion}'?"
            : names.Count > 0 ? $". Available names: {string.Join(", ", names)}" : "";
    }

    static string? Kind(FeatureSymbols f, string name) =>
        f.Entities.ContainsKey(name) ? "an entity" : f.Queries.ContainsKey(name) ? "a query"
        : (f.App?["commands"] as YMap)?.KeyOf(name) != null ? "a command"
        : (f.App?["contracts"] as YMap)?.KeyOf(name) != null ? "a contract"
        : (f.App?["events"] as YMap)?.KeyOf(name) != null ? "an event"
        : (f.App?["approvals"] as YMap)?.KeyOf(name) != null ? "an approval" : null;
}
