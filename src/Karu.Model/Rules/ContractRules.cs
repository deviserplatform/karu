using Karu.Model.Diagnostics;
using Karu.Model.Yaml;

namespace Karu.Model.Rules;

/// <summary>The contract rules of add-extension-sdk (design D4, D12): contract names (KARU305, KARU505, through
/// <see cref="NameRules.CheckContract"/>), contract shape (KARU901), <c>reads</c> targets (KARU905) and feature cycles
/// (KARU906), computed entity fields (KARU902, KARU903), the items of entity and command <c>rules</c> lists (KARU904)
/// and unused contracts (KARU908, warning; add-handlers-and-events D4: a command's <c>handler</c> and a subscriber's
/// <c>handler</c> count as uses, as does an approval's resolver; their owning rules report what they name). A feature whose application file has YAML or schema errors is skipped, and
/// names into it are not reported, so one broken key does not cascade. The metamodel builder relies on these rules:
/// whatever passes here, it can build.</summary>
static class ContractRules
{
    /// <summary>The keys a computed field may declare (renamedFrom only when stored).</summary>
    static readonly string[] ComputedKeys = ["type", "computed", "stored", "precision", "scale", "renamedFrom"];

    const string ComputedTypeText = "a computed field's type is string, int, decimal, bool, date or datetime";

    /// <summary>A contract as declared in YAML.</summary>
    sealed class Contract(FeatureSymbols feature, YScalar key, YMap body)
    {
        public FeatureSymbols Feature { get; } = feature;
        public YScalar Key { get; } = key;
        public YMap Body { get; } = body;
        public string Name => Key.Value;
        public string? Kind => (Body["kind"] as YScalar)?.Value;
        public string? Output => (Body["output"] as YScalar)?.Value;
        /// <summary>The input entity; null when the input was reported (KARU901).</summary>
        public EntitySymbol? Input { get; set; }
        public bool Used { get; set; }
    }

    sealed class Run(LoadedModel model, SymbolTable table, List<Diagnostic> diags)
    {
        public LoadedModel Model { get; } = model;
        public SymbolTable Table { get; } = table;
        public List<Diagnostic> Diags { get; } = diags;
        /// <summary>The contracts of every checked feature (no YAML or schema errors); other features are absent.</summary>
        public Dictionary<FeatureSymbols, Dictionary<string, Contract>> Contracts { get; } = new();
        public void Error(YNode at, string code, string msg) => Diags.Add(Diagnostic.Error(at, code, msg));
    }

    public static void Check(LoadedModel model, List<Diagnostic> diags)
    {
        var table = CommandRules.Symbols(model);
        HandlerDataRules.Check(table, diags);
        var run = new Run(model, table, diags);
        var misnamed = new HashSet<YScalar>();   // a reported name gets no unused warning on top
        for (var i = 0; i < model.Features.Count; i++)
        {
            var f = table.Features[i];
            if (f.App?["contracts"] is not YMap declared) continue;
            foreach (var (key, _) in declared.Entries)
                if (!NameRules.CheckContract(key, f, diags)) misnamed.Add(key);
        }

        for (var i = 0; i < model.Features.Count; i++)
        {
            var f = table.Features[i];
            if (f.Incomplete || CommandRules.HasStructuralErrors(model.Features[i].App!.Path, diags)) continue;
            var map = new Dictionary<string, Contract>();
            foreach (var (key, body) in (f.App!["contracts"] as YMap)?.Entries ?? [])
                if (body is YMap b) map.TryAdd(key.Value, new Contract(f, key, b));
            run.Contracts[f] = map;
        }

        var edges = new Dictionary<FeatureSymbols, List<(FeatureSymbols To, YScalar At)>>();
        foreach (var contract in run.Contracts.Values.SelectMany(m => m.Values))
        {
            CheckShape(run, contract);
            foreach (var item in ((contract.Body["reads"] as YSeq)?.Items ?? []).OfType<YScalar>())
                if (CheckRead(run, contract, item) is { } read && read.Feature != contract.Feature)
                {
                    if (!edges.TryGetValue(contract.Feature, out var list)) edges[contract.Feature] = list = [];
                    if (list.All(e => e.To != read.Feature)) list.Add((read.Feature, item));
                }
        }

        foreach (var f in run.Contracts.Keys)
        {
            foreach (var entity in f.Entities.Values)
            {
                foreach (var (key, node) in entity.Fields?.Entries ?? [])
                    if (node is YMap field) CheckField(run, entity, key, field);
                if ((f.App!["entities"] as YMap)?[entity.Name] is YMap body && body["rules"] is YSeq rules)
                    CheckRules(run, f, entity, rules);
            }
            // An entity's rowFilter is a use; RowFilterRules reports what it names (KARU909).
            foreach (var (_, node) in (f.App!["entities"] as YMap)?.Entries ?? [])
                if (node is YMap e && e["rowFilter"] is YScalar rowFilter) Lookup(run, f, rowFilter, report: null);
            // Handlers and subscribers only count as uses here; EventRules reports what they name (KARU921, KARU925).
            foreach (var (_, node) in (f.App!["commands"] as YMap)?.Entries ?? [])
                if (node is YMap c && c["handler"] is YScalar handler) Lookup(run, f, handler, report: null);
            foreach (var node in (f.App!["subscribers"] as YSeq)?.Items ?? [])
                if (node is YMap s && s["handler"] is YScalar handler) Lookup(run, f, handler, report: null);
            // ApprovalRules checks resolver kind/input; a named resolver is a use just like a handler.
            foreach (var (_, node) in (f.App!["approvals"] as YMap)?.Entries ?? [])
                foreach (var step in ((node as YMap)?["steps"] as YSeq)?.Items ?? [])
                    if (((step as YMap)?["approvers"] as YMap)?["resolver"] is YScalar resolver)
                        Lookup(run, f, resolver, report: null);
            foreach (var (_, node) in (f.App!["commands"] as YMap)?.Entries ?? [])
            {
                if (node is not YMap c || c["rules"] is not YSeq rules) continue;
                // CommandRules reports rules on a delete command at the key; the items only count as uses here.
                if ((c["kind"] as YScalar)?.Value == "delete")
                {
                    foreach (var item in rules.Items.OfType<YScalar>()) Lookup(run, f, item, report: null);
                    continue;
                }
                var on = c["on"] is YScalar onNode ? ReferenceRules.Resolve(table, f, onNode, "", null) : null;
                CheckRules(run, f, on, rules);
            }
        }

        CheckCycles(run, edges);

        // A feature that is not checked could use any contract, so the warning would only be noise.
        if (run.Contracts.Count != table.Features.Count) return;
        foreach (var contract in run.Contracts.Values.SelectMany(m => m.Values))
            if (!contract.Used && !misnamed.Contains(contract.Key))
                diags.Add(Diagnostic.Warning(contract.Key, Codes.UnusedContract, contract.Kind == "rowFilter"
                    ? $"Row filter {contract.Name} is not named by any entity's rowFilter."
                    : $"contract '{contract.Name}' is not used by any computed field, rules list, command handler or subscriber"));
    }

    // ---- contracts ----

    /// <summary>"a calculation", "a rule", "a command handler" or "an event handler" for a YAML contract kind.</summary>
    internal static string KindText(string? kind) => kind switch
    {
        "calculation" => "a calculation",
        "rule" => "a rule",
        "commandHandler" => "a command handler",
        "eventHandler" => "an event handler",
        "approverResolver" => "an approver resolver",
        "rowFilter" => "a row filter",
        _ => $"of kind '{kind}'",   // unreachable: the schema allows only the six kinds
    };

    /// <summary>KARU901 (design D4): a calculation needs an output, no other kind has one; a calculation, rule or
    /// command handler or approver resolver needs an input and declares no event; an event handler needs an event and declares no input.
    /// The input must be an entity of the contract's own feature; the event is checked by <see cref="EventRules"/>.</summary>
    static void CheckShape(Run run, Contract c)
    {
        var outputKey = c.Body.KeyOf("output");
        var inputKey = c.Body.KeyOf("input");
        var eventKey = c.Body.KeyOf("event");
        var needsInput = false;
        switch (c.Kind)
        {
            case "calculation":
                if (outputKey == null)
                    run.Error(c.Key, Codes.ContractShape,
                        $"contract '{c.Name}' is a calculation and declares no output; add output: string, int, decimal, bool, date or datetime");
                needsInput = true;
                break;
            case "rule":
                if (outputKey != null)
                    run.Error(outputKey, Codes.ContractShape, $"contract '{c.Name}' is a rule; a rule has no output");
                needsInput = true;
                break;
            case "commandHandler":
                if (outputKey != null)
                    run.Error(outputKey, Codes.ContractShape, $"contract '{c.Name}' is a command handler; a command handler has no output");
                needsInput = true;
                break;
            case "approverResolver":
                if (outputKey != null)
                    run.Error(outputKey, Codes.ContractShape, $"contract '{c.Name}' is an approver resolver; an approver resolver has no output");
                needsInput = true;
                break;
            case "eventHandler":
                if (outputKey != null)
                    run.Error(outputKey, Codes.ContractShape, $"contract '{c.Name}' is an event handler; an event handler has no output");
                if (eventKey == null)
                    run.Error(c.Key, Codes.ContractShape, $"contract '{c.Name}' is an event handler and declares no event; add event: <Event>");
                if (inputKey != null)
                    run.Error(inputKey, Codes.ContractShape,
                        $"contract '{c.Name}' is an event handler, which receives its event, not a record; remove input");
                return;
            case "rowFilter":
                CheckRowFilterShape(run, c, outputKey, inputKey, eventKey);
                return;
            default:
                return;   // reported by the schema check
        }
        if (eventKey != null)
            run.Error(eventKey, Codes.ContractShape, $"contract '{c.Name}' is {KindText(c.Kind)}; only event handlers declare event");
        if (needsInput && inputKey == null)
        {
            run.Error(c.Key, Codes.ContractShape, $"contract '{c.Name}' is {KindText(c.Kind)} and declares no input; add input: <Entity>");
            return;
        }

        if (c.Body["input"] is not YScalar input) return;   // reported by the schema check
        var text = input.Value;
        var dot = text.IndexOf('.');
        if (dot >= 0 && text[..dot] != c.Feature.Qualifier)
        {
            run.Error(input, Codes.ContractShape,
                $"contract '{c.Name}' has input '{text}'; a contract's input is an entity of its own feature '{c.Feature.Folder}'");
            return;
        }
        var name = dot >= 0 ? text[(dot + 1)..] : text;
        if (c.Feature.Entities.TryGetValue(name, out var entity))
        {
            c.Input = entity;
            return;
        }
        string hint;
        if (c.Feature.Queries.ContainsKey(name)) hint = $"; '{name}' is a query";
        else if (ReferenceRules.Suggest(name, c.Feature.Entities.Keys) is { } s) hint = $"; did you mean '{(dot >= 0 ? c.Feature.Qualifier + "." : "")}{s}'?";
        else hint = c.Feature.Entities.Count > 0 ? $". Entities: {string.Join(", ", c.Feature.Entities.Keys)}" : "";
        run.Error(input, Codes.ContractShape,
            $"contract '{c.Name}' has input '{text}', which is not an entity of feature '{c.Feature.Folder}'{hint}");
    }

    /// <summary>KARU901 for a row filter (add-conditions-audit-row-filter D4): it declares <c>entity</c> only, and the entity
    /// is one of its own feature.</summary>
    static void CheckRowFilterShape(Run run, Contract c, YScalar? outputKey, YScalar? inputKey, YScalar? eventKey)
    {
        foreach (var (key, name) in new[] { (inputKey, "input"), (outputKey, "output"), (eventKey, "event") })
            if (key != null)
                run.Error(key, Codes.ContractShape, $"A row filter declares entity only; remove '{name}'.");
        if (c.Body["entity"] is not YScalar entity)
        {
            if (c.Body.KeyOf("entity") == null) run.Error(c.Key, Codes.ContractShape, "A row filter needs entity.");
            return;   // otherwise reported by the schema check
        }
        const string own = "A row filter's entity is an entity of its own feature";
        if (LocalName(entity.Value, c.Feature.Qualifier) is not { } local)
        {
            run.Error(entity, Codes.ContractShape, $"{own}.");
            return;
        }
        if (c.Feature.Entities.TryGetValue(local, out var found)) { c.Input = found; return; }
        var hint = ReferenceRules.Suggest(local, c.Feature.Entities.Keys) is { } s ? $" (did you mean '{s}'?)" : "";
        run.Error(entity, Codes.ContractShape, $"{own}; '{entity.Value}' is not one{hint}.");
    }

    /// <summary>The entity name inside the feature <paramref name="qualifier"/>, or null for another feature's name.</summary>
    internal static string? LocalName(string text, string qualifier)
    {
        var dot = text.IndexOf('.');
        return dot < 0 ? text : text[..dot] == qualifier ? text[(dot + 1)..] : null;
    }

    /// <summary>D12: a reads item resolves like a <c>ref</c> target. Returns the entity, or null when the item is
    /// reported or names into a feature that is not checked.</summary>
    static EntitySymbol? CheckRead(Run run, Contract c, YScalar item)
    {
        var text = item.Value;
        var dot = text.IndexOf('.');
        var target = c.Feature;
        var name = text;
        if (dot >= 0)
        {
            var qualifier = text[..dot];
            name = text[(dot + 1)..];
            if (run.Table.Find(qualifier) is not { } found)
            {
                run.Error(item, Codes.ReadsTarget, $"feature '{qualifier}' is not listed in app.yaml");
                return null;
            }
            target = found;
        }
        if (target.Entities.TryGetValue(name, out var entity)) return entity;
        if (!run.Contracts.ContainsKey(target)) return null;
        if (KindOf(run, target, name) is { } kind)
        {
            run.Error(item, Codes.ReadsTarget, $"reads names entities only; '{text}' is {kind}");
            return null;
        }
        var elsewhere = dot < 0
            ? run.Table.Features.Where(x => x != target).Select(x => x.Entities.GetValueOrDefault(name)).FirstOrDefault(x => x != null)
            : null;
        string hint;
        if (elsewhere != null) hint = $"; '{name}' is an entity of feature '{elsewhere.Feature.Folder}', so write '{elsewhere.QualifiedName}'";
        else if (ReferenceRules.Suggest(name, target.Entities.Keys) is { } s) hint = $"; did you mean '{s}'?";
        else hint = target.Entities.Count > 0 ? $". Entities: {string.Join(", ", target.Entities.Keys)}" : "";
        run.Error(item, Codes.ReadsTarget, $"'{name}' is not an entity of feature '{target.Folder}'{hint}");
        return null;
    }

    /// <summary>"a query", "a command", "a contract" or "a page" when <paramref name="name"/> is such an element of the
    /// feature (declared pages and the computed &lt;Entity&gt;List, Detail and Create pages), else null.</summary>
    static string? KindOf(Run run, FeatureSymbols f, string name)
    {
        if (f.Queries.ContainsKey(name)) return "a query";
        if ((f.App?["commands"] as YMap)?.KeyOf(name) != null) return "a command";
        if ((f.App?["contracts"] as YMap)?.KeyOf(name) != null) return "a contract";
        var ui = run.Model.Features[run.Table.Features.IndexOf(f)].Ui?.Root as YMap;
        if ((ui?["pages"] as YMap)?.KeyOf(name) != null) return "a page";
        foreach (var suffix in new[] { "List", "Detail", "Create" })
            if (name.Length > suffix.Length && name.EndsWith(suffix, StringComparison.Ordinal) && f.Entities.ContainsKey(name[..^suffix.Length]))
                return "a page";
        return null;
    }

    /// <summary>D12: a DFS over the features in manifest order; each back edge closes one cycle and is reported once,
    /// at the reads item that made the edge.</summary>
    static void CheckCycles(Run run, Dictionary<FeatureSymbols, List<(FeatureSymbols To, YScalar At)>> edges)
    {
        var state = new Dictionary<FeatureSymbols, int>();   // absent: unvisited, 1: on the stack, 2: done
        var stack = new List<FeatureSymbols>();
        void Visit(FeatureSymbols u)
        {
            state[u] = 1;
            stack.Add(u);
            foreach (var (v, at) in edges.GetValueOrDefault(u) ?? [])
            {
                var s = state.GetValueOrDefault(v);
                if (s == 1)
                {
                    var path = stack.Skip(stack.IndexOf(v)).Append(v).Select(f => f.Folder);
                    run.Error(at, Codes.ReadsCycle, $"reads makes features depend on each other in a cycle: {string.Join(" → ", path)}");
                }
                else if (s == 0) Visit(v);
            }
            stack.RemoveAt(stack.Count - 1);
            state[u] = 2;
        }
        foreach (var f in run.Table.Features)
            if (!state.ContainsKey(f)) Visit(f);
    }

    // ---- computed fields ----

    static void CheckField(Run run, EntitySymbol entity, YScalar key, YMap field)
    {
        var name = key.Value;
        if (field.KeyOf("computed") == null)
        {
            if (field.KeyOf("stored") is { } storedKey)
                run.Error(storedKey, Codes.ComputedShape, "'stored' needs 'computed': only computed fields are stored");
            return;
        }
        if (field["computed"] is not YScalar computed) return;   // reported by the schema check
        var stored = field["stored"] is YScalar s && YamlTreeLoader.ScalarToJson(s).Type == Newtonsoft.Json.Linq.JTokenType.Boolean
            && (bool)YamlTreeLoader.ScalarToJson(s);

        var typeOk = true;
        if (field.KeyOf("ref") is { } refKey)
        {
            run.Error(refKey, Codes.ComputedShape, ComputedTypeText);
            typeOk = false;
        }
        else if (field["type"] is YScalar { Value: "enum" } enumType)
        {
            run.Error(enumType, Codes.ComputedShape, ComputedTypeText);
            typeOk = false;
        }
        else
            // 'default' is reported by FieldRules for every type but enum.
            foreach (var (k, _) in field.Entries)
                if (!ComputedKeys.Contains(k.Value) && k.Value is not ("default" or "requiredWhen" or "readonlyWhen"))   // field conditions: KARU319 (FieldConditionRules)
                    run.Error(k, Codes.ComputedShape,
                        $"a computed field declares only type, computed, stored, precision, scale and renamedFrom (stored fields only); remove '{k.Value}'");
        if (!stored && field.KeyOf("renamedFrom") is { } renamed)
            run.Error(renamed, Codes.ComputedShape, $"renamedFrom applies to stored fields; '{name}' is calculated on read and has no column");

        var text = computed.Value;
        var contract = Lookup(run, entity.Feature, computed, (target, s) =>
            $"field '{name}' is computed by '{text}', which feature '{target.Folder}' does not declare" + (s != null ? $"; did you mean '{s}'?" : ""),
            Codes.ComputedTarget, q => $"field '{name}' is computed by '{text}', but there is no feature '{q}'");
        if (contract == null) return;
        if (contract.Kind != "calculation")
        {
            run.Error(computed, Codes.ComputedTarget,
                $"field '{name}' is computed by '{text}', which is {KindText(contract.Kind)}; computed names a calculation");
            return;
        }
        if (contract.Input == null) return;   // reported at the contract
        if (contract.Input != entity)
        {
            run.Error(computed, Codes.ComputedTarget,
                $"field '{name}' of '{entity.Name}' is computed by '{text}', whose input is '{contract.Input.QualifiedName}'");
            return;
        }
        if (!typeOk || contract.Output is not { } output || field["type"] is not YScalar type || FieldRules.TypeOf(type.Value) == null) return;
        if (output != type.Value)
            run.Error(computed, Codes.ComputedTarget, $"calculation '{contract.Name}' returns {output}, but field '{name}' is {type.Value}");
    }

    // ---- rules lists ----

    /// <param name="on">The entity the rules check (the entity, or the command's <c>on</c>); null when <c>on</c> did
    /// not resolve (reported by the command rules), so only the names are checked.</param>
    static void CheckRules(Run run, FeatureSymbols f, EntitySymbol? on, YSeq rules)
    {
        var seen = new HashSet<string>();
        foreach (var item in rules.Items.OfType<YScalar>())
        {
            var text = item.Value;
            if (!seen.Add(text.Contains('.') ? text : $"{f.Qualifier}.{text}"))
            {
                run.Error(item, Codes.RuleTarget, $"rule '{text}' is listed twice");
                continue;
            }
            var contract = Lookup(run, f, item, (target, s) =>
            {
                var hint = s != null ? $"; did you mean '{s}'?" : "";
                if (hint == "" && run.Contracts[target].Values.Where(c => c.Kind == "rule").Select(c => c.Name).ToList() is { Count: > 0 } names)
                    hint = $". Rules: {string.Join(", ", names)}";
                return $"'{text}' is not a contract of feature '{target.Folder}'{hint}";
            }, Codes.RuleTarget, q => $"'{text}' is not a contract: there is no feature '{q}'");
            if (contract == null) continue;
            if (contract.Kind != "rule")
            {
                run.Error(item, Codes.RuleTarget, $"'{text}' is {KindText(contract.Kind)}; rules names rules only");
                continue;
            }
            if (on != null && contract.Kind == "rule" && contract.Input != null && contract.Input != on)
                run.Error(item, Codes.RuleTarget, $"rule '{text}' has input '{contract.Input.QualifiedName}', not '{on.QualifiedName}'");
        }
    }

    // ---- helpers ----

    /// <summary>Resolves a contract name (<c>Name</c> in <paramref name="from"/>, or <c>Feature.Name</c>) and marks it
    /// used. An unknown name is reported with <paramref name="report"/> (given the target feature and a did-you-mean,
    /// already qualified when the name is), an unknown feature with <paramref name="noFeature"/>; a name into a feature
    /// that is not checked returns null silently. With a null <paramref name="report"/> nothing is reported.</summary>
    static Contract? Lookup(Run run, FeatureSymbols from, YScalar node, Func<FeatureSymbols, string?, string>? report,
        string code = "", Func<string, string>? noFeature = null)
    {
        var text = node.Value;
        var dot = text.IndexOf('.');
        var target = from;
        var name = text;
        if (dot >= 0)
        {
            var qualifier = text[..dot];
            name = text[(dot + 1)..];
            if (run.Table.Find(qualifier) is not { } found)
            {
                if (report != null && noFeature != null) run.Error(node, code, noFeature(qualifier));
                return null;
            }
            target = found;
        }
        if (!run.Contracts.TryGetValue(target, out var map)) return null;
        if (map.TryGetValue(name, out var contract))
        {
            contract.Used = true;
            return contract;
        }
        if (report == null) return null;
        var s = ReferenceRules.Suggest(name, map.Keys);
        run.Error(node, code, report(target, s == null ? null : dot >= 0 ? $"{target.Qualifier}.{s}" : s));
        return null;
    }
}
