using System.Globalization;
using Karu.Metamodel;
using Karu.Model.Diagnostics;
using Karu.Model.Yaml;

namespace Karu.Model.Rules;

/// <summary>State machine and command rules (design D3): state machine targets, states and defaults (KARU801–803),
/// command <c>on</c> (KARU310/311), names (KARU305/505), shape (KARU807, counting <c>handler</c> and <c>collection</c>), transitions (KARU804–806), <c>sets</c>
/// (KARU808/809, a computed target included), <c>rules</c> on a delete command (KARU904), input fields (KARU301–311,
/// and KARU903 for <c>computed</c>/<c>stored</c>), and the conditions <c>availableWhen</c> and <c>readonlyWhen</c>
/// (KARU320–323). A feature whose application file has YAML or schema errors is skipped, so one broken key does not
/// cascade into rule errors. The metamodel builder relies on these rules: whatever passes here, it can build.</summary>
static class CommandRules
{
    /// <summary>A state machine whose key resolved to an enum field: its values and its moves as declared.</summary>
    sealed class Machine(EntitySymbol entity, string field, IReadOnlyList<string> values)
    {
        public EntitySymbol Entity { get; } = entity;
        public string Field { get; } = field;
        public IReadOnlyList<string> Values { get; } = values;
        /// <summary>Valid moves (both states are values), with the next-state node for KARU806.</summary>
        public List<(string From, string To, YScalar At)> Moves { get; } = new();
        public HashSet<(string From, string To)> Covered { get; } = new();
        /// <summary>A command's transition on this machine was reported, so missing moves would only be noise.</summary>
        public bool Tainted { get; set; }
        public string Name => $"{Entity.Name}.{Field}";
        public bool Allows(string from, string to) => Moves.Any(m => m.From == from && m.To == to);
    }

    /// <summary>The parts of a field declaration that the type compatibility of <c>$input.x</c> needs.</summary>
    sealed record FieldShape(FieldType Type, IReadOnlyList<string> Values, YScalar? Ref, decimal? Max, int Precision, int Scale);

    /// <param name="limits">The limits of every declared dialect, strictest first, for the input fields.</param>
    public static void Check(LoadedModel model, IReadOnlyList<DialectLimits> limits, List<Diagnostic> diags)
    {
        var table = Symbols(model);
        var roles = (model.Manifest?.Root as YMap)?["roles"] is YSeq { Items.Count: > 0 };
        var skipped = new HashSet<FeatureSymbols>();
        for (var i = 0; i < model.Features.Count; i++)
            if (model.Features[i].App is { } app && HasStructuralErrors(app.Path, diags)) skipped.Add(table.Features[i]);
        var features = table.Features.Where(f => !f.Incomplete && !skipped.Contains(f)).ToList();

        var machines = new Dictionary<EntitySymbol, List<Machine>>();
        foreach (var f in features)
            CheckStateMachines(f, machines, diags);
        var complete = true;
        foreach (var f in features)
        {
            foreach (var entity in f.Entities.Values)
                if ((f.App!["entities"] as YMap)?[entity.Name] is YMap body && body["readonlyWhen"] is { } w)
                    CheckCondition(table, entity, w, $"entity '{entity.Name}' readonlyWhen", diags);
            complete &= CheckCommands(table, f, machines, roles, limits, diags);
        }

        // A command may run on an entity of another feature, so a skipped feature, or a command whose name or 'on'
        // was reported, could hold the missing move: reporting it too would only be noise.
        if (!complete || skipped.Any(f => f.App?["commands"] != null)) return;
        foreach (var machine in machines.Values.SelectMany(m => m))
        {
            if (machine.Tainted) continue;
            foreach (var (from, to, at) in machine.Moves)
                if (!machine.Covered.Contains((from, to)))
                    diags.Add(Diagnostic.Error(at, Codes.MoveWithoutCommand,
                        $"no command makes the move {from} → {to} of '{machine.Name}'; add a command with " +
                        $"on: {machine.Entity.Name} and transition: {{ from: {from}, to: {to} }}, or remove the move"));
        }
    }

    /// <summary>KARU336 (add-idempotent-commands D1): <c>idempotent</c> names a declared, required string input of a custom
    /// command.</summary>
    static void CheckIdempotent(string ctx, string? kind, YScalar idempotent, YMap? inputs, List<Diagnostic> diags)
    {
        var prefix = $"{ctx} is idempotent: '{idempotent.Value}' must name a required string input that carries the request key";
        if (kind != null)
        {
            diags.Add(Diagnostic.Error(idempotent, Codes.IdempotentKey,
                $"{ctx} has kind: {kind}, and a standard command takes no input, so it cannot be idempotent; remove 'idempotent', or make it a custom command"));
            return;
        }
        if (inputs?[idempotent.Value] is not { } node)
        {
            var strings = (inputs?.Entries ?? []).Where(e => e.Value is YMap m && m["type"] is YScalar { Value: "string" }).Select(e => e.Key.Value);
            var s = ReferenceRules.Suggest(idempotent.Value, strings);
            diags.Add(Diagnostic.Error(idempotent, Codes.IdempotentKey,
                $"{prefix}, but the command has no input '{idempotent.Value}'" + (s != null ? $"; did you mean '{s}'?" : $"; add e.g. input: {{ {idempotent.Value}: {{ type: string, max: 128, required: true }} }}")));
            return;
        }
        if (node is not YMap input) return;   // reported by the schema check
        if (input["type"] is not YScalar { Value: "string" } || input["ref"] != null)
            diags.Add(Diagnostic.Error(idempotent, Codes.IdempotentKey, $"{prefix}, but '{idempotent.Value}' is not a string input"));
        else if (input["required"] is not YScalar { Value: "true" })
            diags.Add(Diagnostic.Error(idempotent, Codes.IdempotentKey,
                $"{prefix}, but '{idempotent.Value}' is optional; make it required (drop the '?' or add required: true)"));
    }

    /// <summary>The file has YAML (1xx) or schema (2xx) errors.</summary>
    internal static bool HasStructuralErrors(string file, List<Diagnostic> diags) =>
        diags.Any(d => d.Severity == Severity.Error && d.File == file
            && (d.Code.StartsWith("KARU1", StringComparison.Ordinal) || d.Code.StartsWith("KARU2", StringComparison.Ordinal)));

    /// <summary>The per-feature symbols, as <see cref="ReferenceRules"/> collects them, without diagnostics (duplicates
    /// are reported there). Index i belongs to <c>model.Features[i]</c>.</summary>
    internal static SymbolTable Symbols(LoadedModel model)
    {
        var table = new SymbolTable();
        foreach (var lf in model.Features)
        {
            var app = lf.App?.Root as YMap;
            var f = new FeatureSymbols(lf.Folder, app);
            table.Features.Add(f);
            if (app == null) continue;
            foreach (var (key, body) in (app["entities"] as YMap)?.Entries ?? [])
                f.Entities.TryAdd(key.Value, new EntitySymbol(f, key, body as YMap));
            foreach (var (key, _) in (app["queries"] as YMap)?.Entries ?? [])
                if (!f.Entities.ContainsKey(key.Value)) f.Queries.TryAdd(key.Value, key);
        }
        return table;
    }

    // ---- state machines ----

    static void CheckStateMachines(FeatureSymbols f, Dictionary<EntitySymbol, List<Machine>> machines, List<Diagnostic> diags)
    {
        foreach (var (key, node) in (f.App!["stateMachines"] as YMap)?.Entries ?? [])
        {
            var dot = key.Value.IndexOf('.');
            if (dot < 0) continue;   // reported by the schema check
            var entityName = key.Value[..dot];
            var fieldName = key.Value[(dot + 1)..];
            if (!f.Entities.TryGetValue(entityName, out var entity))
            {
                var s = ReferenceRules.Suggest(entityName, f.Entities.Keys);
                diags.Add(Diagnostic.Error(key, Codes.StateMachineTarget,
                    $"state machine '{key.Value}' names no entity '{entityName}' of feature '{f.Qualifier}'" +
                    (s != null ? $"; did you mean '{s}.{fieldName}'?" : f.Entities.Count > 0 ? $". Entities: {string.Join(", ", f.Entities.Keys)}" : "")));
                continue;
            }
            AggregateRules.Misuse(entity, key, entity.Name, diags);
            if (entity.Fields?.KeyOf(fieldName) == null)
            {
                var names = entity.Fields?.Entries.Select(e => e.Key.Value).ToList() ?? [];
                var s = ReferenceRules.Suggest(fieldName, names);
                diags.Add(Diagnostic.Error(key, Codes.StateMachineTarget,
                    $"state machine '{key.Value}' names no field '{fieldName}' of entity '{entityName}'" +
                    (s != null ? $"; did you mean '{entityName}.{s}'?" : names.Count > 0 ? $". Fields: {string.Join(", ", names)}" : "")));
                continue;
            }
            if (entity.Fields[fieldName] is not YMap field) continue;
            var type = field["ref"] != null ? "a reference" : field.KeyOf("value") != null ? "a value field"
                : field["type"] is YScalar t ? $"of type {t.Value}" : null;
            if (type == null) continue;   // KARU308 already
            if (type != "of type enum")
            {
                diags.Add(Diagnostic.Error(key, Codes.StateMachineTarget,
                    $"a state machine needs an enum field, but '{key.Value}' is {type}; use an enum field with values and a default"));
                continue;
            }
            var values = (field["values"] as YSeq)?.Items.OfType<YScalar>().Select(v => v.Value).ToList() ?? [];
            if (field.KeyOf("default") == null)
                diags.Add(Diagnostic.Error(key, Codes.StateDefault,
                    $"a state field needs a 'default', the state of a new record; add e.g. default: {(values.Count > 0 ? values[0] : "Draft")} to '{key.Value}'"));
            var machine = new Machine(entity, fieldName, values);
            if (!machines.TryGetValue(entity, out var list)) machines[entity] = list = [];
            list.Add(machine);
            if (values.Count == 0) continue;   // KARU302 already
            foreach (var (state, next) in (node as YMap)?.Entries ?? [])
            {
                var fromOk = StateValue(state, values, key.Value, diags);
                foreach (var item in (next as YSeq)?.Items.OfType<YScalar>() ?? [])
                    if (StateValue(item, values, key.Value, diags) && fromOk)
                        machine.Moves.Add((state.Value, item.Value, item));
            }
        }
    }

    /// <summary>KARU802 at <paramref name="node"/> when it is not one of the field's values.</summary>
    static bool StateValue(YScalar node, IReadOnlyList<string> values, string machine, List<Diagnostic> diags)
    {
        if (values.Contains(node.Value)) return true;
        var s = ReferenceRules.Suggest(node.Value, values);
        diags.Add(Diagnostic.Error(node, Codes.StateValue,
            $"'{node.Value}' is not a value of '{machine}', whose values are {string.Join(", ", values)}" +
            (s != null ? $"; did you mean '{s}'?" : "")));
        return false;
    }

    // ---- commands ----

    /// <summary>Returns false when a command was reported without knowing its entity (name or <c>on</c>).</summary>
    static bool CheckCommands(SymbolTable table, FeatureSymbols f, Dictionary<EntitySymbol, List<Machine>> machines, bool roles,
        IReadOnlyList<DialectLimits> limits, List<Diagnostic> diags)
    {
        var kinds = new Dictionary<(string Entity, string Kind), string>();
        var complete = true;
        foreach (var (key, node) in (f.App!["commands"] as YMap)?.Entries ?? [])
        {
            if (!NameRules.CheckCommand(key, f, diags)) { complete = false; continue; }
            if (node is not YMap c) continue;
            var name = key.Value;
            var ctx = $"command '{name}'";
            var entity = c["on"] is YScalar on ? ReferenceRules.Resolve(table, f, on, ctx, diags) : null;
            if (entity != null && !AggregateRules.Misuse(entity, (YScalar)c["on"]!, ((YScalar)c["on"]!).Value, diags))
                KeyRules.Refuse(entity, (YScalar)c["on"]!, ((YScalar)c["on"]!).Value, "and cannot be the target of a command", diags);
            var kind = (c["kind"] as YScalar)?.Value;
            var transitionKey = c.KeyOf("transition");

            // Shape (KARU807): rules and emits alone do nothing; a handler does (add-handlers-and-events D4), and so does a
            // collection action (add-collection-commands D3).
            var collectionCommand = c.KeyOf("collection") != null;
            if (kind == null && transitionKey == null && c.KeyOf("sets") == null && c.KeyOf("handler") == null && !collectionCommand)
                diags.Add(Diagnostic.Error(key, Codes.CommandShape,
                    $"{ctx} does nothing: a command declares 'transition', 'sets', 'handler', 'collection' or 'kind'"));
            if (kind != null)
            {
                if (transitionKey != null)
                    diags.Add(Diagnostic.Error(transitionKey, Codes.CommandShape,
                        $"{ctx} has kind: {kind}, and a standard command cannot change state; remove 'transition', or remove 'kind' to make a transition command"));
                foreach (var k in new[] { "input", "sets" })
                    if (c.KeyOf(k) is { } at)
                        diags.Add(Diagnostic.Error(at, Codes.CommandShape,
                            $"{ctx} has kind: {kind}, and a standard command takes the record itself, so it declares no '{k}'; remove '{k}', or remove 'kind' to make a custom command"));
                if (kind == "create" && c.KeyOf("availableWhen") is { } aw)
                    diags.Add(Diagnostic.Error(aw, Codes.CommandShape,
                        $"{ctx} has kind: create, which has no record to test yet, so it declares no 'availableWhen'; remove it"));
                if (entity != null && !kinds.TryAdd((entity.QualifiedName, kind), name))
                    diags.Add(Diagnostic.Error(key, Codes.CommandShape,
                        $"'{entity.Name}' already has the {kind} command '{kinds[(entity.QualifiedName, kind)]}'; an entity has at most one command of each kind"));
            }
            if (kind == "delete" && c.KeyOf("rules") is { } rulesKey)
                diags.Add(Diagnostic.Error(rulesKey, Codes.RuleTarget, "delete commands take no rules yet"));
            if (c.KeyOf("field") is { } fieldKey && transitionKey == null)
                diags.Add(Diagnostic.Error(fieldKey, Codes.CommandShape,
                    $"{ctx} declares 'field', which names the state field of a transition, but has no 'transition'; remove 'field'"));

            // Input fields: the entity field rules. A collection command's input is derived from child fields, which the
            // entity rules have checked, and CollectionCommandRules reports what is wrong with its block (KARU338).
            var inputs = c["input"] as YMap;
            if (c["idempotent"] is YScalar idempotent && !collectionCommand) CheckIdempotent(ctx, kind, idempotent, inputs, diags);
            var columns = new Dictionary<string, string>();
            foreach (var (inputKey, inputNode) in collectionCommand ? [] : inputs?.Entries ?? [])
            {
                NameRules.CheckField(inputKey, columns, diags, reference: inputNode is YMap m && m["ref"] != null);
                if (inputNode is not YMap input) continue;
                foreach (var k in new[] { "computed", "stored" })
                    if (input.KeyOf(k) is { } at)
                        diags.Add(Diagnostic.Error(at, Codes.ComputedShape, $"'{k}' applies to entity fields only, not to command inputs"));
                RenameRules.CheckInput(inputKey, input, diags);
                if (input.KeyOf("value") != null)
                {
                    diags.Add(Diagnostic.Error(inputKey, Codes.ValueFieldMisuse,
                        $"'{inputKey.Value}' is a value field; command inputs take scalar fields only"));
                    continue;
                }
                FieldRules.Check(inputKey, input, limits, diags);
                if (input["ref"] is YScalar r
                    && ReferenceRules.Resolve(table, f, r, $"input '{inputKey.Value}' of {ctx}", diags) is { } inputTarget)
                {
                    if (!AggregateRules.Misuse(inputTarget, r, r.Value, diags))
                        KeyRules.Refuse(inputTarget, r, r.Value, "and cannot be referenced", diags);
                }
            }

            if (entity == null) { complete = false; continue; }
            var entityMachines = machines.GetValueOrDefault(entity) ?? [];
            if (kind == null && c["transition"] is YMap transition)
                CheckTransition(entity, entityMachines, c, transitionKey!, transition, ctx, diags);
            if (kind == null && c["sets"] is YMap sets)
                CheckSets(table, f, entity, entityMachines, sets, inputs, roles, ctx, diags);
            if (kind != "create" && c["availableWhen"] is { } when)
                CheckCondition(table, entity, when, $"{ctx} availableWhen", diags);
        }
        return complete;
    }

    static void CheckTransition(EntitySymbol entity, List<Machine> machines, YMap c, YScalar transitionKey, YMap transition,
        string ctx, List<Diagnostic> diags)
    {
        Machine machine;
        if (c["field"] is YScalar field)
        {
            var named = machines.FirstOrDefault(m => m.Field == field.Value);
            if (named == null)
            {
                diags.Add(Diagnostic.Error(field, Codes.TransitionTarget,
                    $"{ctx} names field '{field.Value}', but '{entity.Name}' has no state machine on it" +
                    (machines.Count > 0 ? $". State machines: {string.Join(", ", machines.Select(m => m.Name))}"
                        : $"; declare stateMachines: {{ {entity.Name}.{field.Value}: ... }}")));
                return;
            }
            machine = named;
        }
        else if (machines.Count == 0)
        {
            diags.Add(Diagnostic.Error(transitionKey, Codes.TransitionTarget,
                $"{ctx} declares a transition, but '{entity.Name}' has no state machine; declare one under stateMachines, or use 'sets' instead"));
            return;
        }
        else if (machines.Count > 1)
        {
            diags.Add(Diagnostic.Error(transitionKey, Codes.TransitionTarget,
                $"{ctx} declares a transition, but '{entity.Name}' has several state machines ({string.Join(", ", machines.Select(m => m.Field))}); add field: <name> to say which one"));
            foreach (var m in machines) m.Tainted = true;
            return;
        }
        else machine = machines[0];

        List<YScalar> from = transition["from"] switch
        {
            YScalar s => [s],
            YSeq seq => seq.Items.OfType<YScalar>().ToList(),
            _ => [],
        };
        if (transition["to"] is not YScalar to || machine.Values.Count == 0) return;   // schema or KARU302 already
        var ok = StateValue(to, machine.Values, machine.Name, diags);
        foreach (var s in from) ok &= StateValue(s, machine.Values, machine.Name, diags);
        if (!ok) { machine.Tainted = true; return; }
        var notAllowed = from.Where(s => !machine.Allows(s.Value, to.Value)).Select(s => $"{s.Value} → {to.Value}").ToList();
        if (notAllowed.Count > 0)
        {
            var allowed = machine.Moves.Select(m => $"{m.From} → {m.To}").ToList();
            diags.Add(Diagnostic.Error(transitionKey, Codes.MoveNotAllowed,
                $"{ctx}: {string.Join(", ", notAllowed)} {(notAllowed.Count == 1 ? "is not an allowed move" : "are not allowed moves")} of '{machine.Name}'" +
                (allowed.Count > 0 ? $"; allowed moves: {string.Join(", ", allowed)}" : "")));
            machine.Tainted = true;
            return;
        }
        foreach (var s in from) machine.Covered.Add((s.Value, to.Value));
    }

    static void CheckSets(SymbolTable table, FeatureSymbols f, EntitySymbol entity, List<Machine> machines, YMap sets, YMap? inputs,
        bool roles, string ctx, List<Diagnostic> diags)
    {
        foreach (var (targetKey, valueNode) in sets.Entries)
        {
            var target = targetKey.Value;
            if (entity.Fields?.KeyOf(target) == null)
            {
                var names = entity.Fields?.Entries.Select(e => e.Key.Value).ToList() ?? [];
                var s = ReferenceRules.Suggest(target, names);
                diags.Add(Diagnostic.Error(targetKey, Codes.SetsTarget,
                    $"{ctx} sets '{target}', but entity '{entity.Name}' has no declared field '{target}'" +
                    (s != null ? $"; did you mean '{s}'?" : names.Count > 0 ? $". Fields: {string.Join(", ", names)}" : "")));
                continue;
            }
            if (entity.Fields[target] is YMap snapshot && snapshot["snapshot"] is YScalar copied)
            {
                diags.Add(Diagnostic.Error(targetKey, Codes.SnapshotField,
                    $"{ctx} sets '{target}', but '{target}' is a snapshot of {copied.Value}; the platform copies it when '{copied.Value.Split('.')[0]}' is set, so a command cannot set it"));
                continue;
            }
            if ((entity.Fields[target] as YMap)?.KeyOf("computed") != null)
            {
                diags.Add(Diagnostic.Error(targetKey, Codes.SetsTarget,
                    $"sets target '{target}' is computed; computed fields are calculated, not set"));
                continue;
            }
            if ((entity.Fields[target] as YMap)?.KeyOf("value") != null)
            {
                diags.Add(Diagnostic.Error(targetKey, Codes.ValueFieldMisuse, $"'{target}' is a value field; cannot be set by sets"));
                continue;
            }
            if (machines.Any(m => m.Field == target))
            {
                diags.Add(Diagnostic.Error(targetKey, Codes.SetsTarget,
                    $"{ctx} sets '{target}', but '{target}' is a state field of '{entity.Name}', and a state field changes only through 'transition'"));
                continue;
            }
            if ((entity.Body?["ownership"] as YMap)?["field"] is YScalar { Value: var ownerField } && ownerField == target)
            {
                diags.Add(Diagnostic.Error(targetKey, Codes.OwnerSet,
                    $"{ctx} sets '{target}', but '{target}' is the owner field of '{entity.Name}'; the platform sets it from the signed-in user when a record is created, and it never changes"));
                continue;
            }
            if (valueNode is not YScalar value) continue;   // reported by the schema check
            var targetShape = Shape(entity.Fields[target] as YMap);
            var token = SetToken.TryParse(value.Value);
            switch (token?.Kind)
            {
                case null:
                    diags.Add(Diagnostic.Error(value, Codes.SetsValue,
                        $"{ctx} sets '{target}' to '{value.Value}', which is not a sets value; use $input.<name>, $now or $user"));
                    break;
                case SetTokenKind.Now:
                    if (targetShape != null && targetShape.Type is not (FieldType.Date or FieldType.DateTime))
                        diags.Add(Diagnostic.Error(value, Codes.SetsValue,
                            $"{ctx} sets '{target}' to $now, but $now sets date or datetime fields only, and '{target}' is {TypeText(targetShape)}"));
                    break;
                case SetTokenKind.User:
                    if (!roles)
                        diags.Add(Diagnostic.Error(value, Codes.SetsValue,
                            $"{ctx} sets '{target}' to $user, but app.yaml declares no roles, so access checks are off and there is no signed-in user; declare roles in app.yaml or remove '{target}'"));
                    else if (targetShape != null && targetShape.Type != FieldType.String)
                        diags.Add(Diagnostic.Error(value, Codes.SetsValue,
                            $"{ctx} sets '{target}' to $user, but $user sets string fields only, and '{target}' is {TypeText(targetShape)}"));
                    break;
                case SetTokenKind.Input:
                    var inputName = token.InputName!;
                    if (inputs?.KeyOf(inputName) == null)
                    {
                        var names = inputs?.Entries.Select(e => e.Key.Value).ToList() ?? [];
                        var s = ReferenceRules.Suggest(inputName, names);
                        diags.Add(Diagnostic.Error(value, Codes.SetsValue,
                            $"{ctx} sets '{target}' from '{value.Value}', but the command declares no input '{inputName}'" +
                            (s != null ? $"; did you mean '{s}'?" : names.Count > 0 ? $". Inputs: {string.Join(", ", names)}"
                                : $"; declare it under input, e.g. input: {{ {inputName}: {{ type: string }} }}")));
                        break;
                    }
                    if (targetShape != null && Shape(inputs[inputName] as YMap) is { } inputShape
                        && Mismatch(table, f, entity.Feature, inputShape, targetShape) is { } why)
                        diags.Add(Diagnostic.Error(value, Codes.SetsValue,
                            $"{ctx} sets '{target}' from '{value.Value}', but {why}"));
                    break;
            }
        }
    }

    /// <summary>The type compatibility of design D3 for <c>$input.x</c> → target field, or null when it fits.</summary>
    static string? Mismatch(SymbolTable table, FeatureSymbols inputFeature, FeatureSymbols targetFeature, FieldShape input, FieldShape target)
    {
        if (input.Type != target.Type)
            return $"the input is {TypeText(input)} and the field is {TypeText(target)}; an input sets a field of the same type";
        switch (target.Type)
        {
            case FieldType.Enum:
                var extra = input.Values.Except(target.Values).ToList();
                return extra.Count == 0 ? null
                    : $"the input allows {string.Join(", ", extra)}, which the field does not; the field's values are {string.Join(", ", target.Values)}";
            case FieldType.Ref:
                var a = input.Ref == null ? null : ReferenceRules.Resolve(table, inputFeature, input.Ref, "", null);
                var b = target.Ref == null ? null : ReferenceRules.Resolve(table, targetFeature, target.Ref, "", null);
                return a == null || b == null || a.QualifiedName == b.QualifiedName ? null
                    : $"the input refers to {a.QualifiedName} and the field to {b.QualifiedName}; both must refer to the same entity";
            case FieldType.Decimal:
                return input.Scale > target.Scale || input.Precision > target.Precision
                    ? $"the input has precision {input.Precision} and scale {input.Scale}, which do not fit the field's precision {target.Precision} and scale {target.Scale}"
                    : null;
            case FieldType.String:
                if (target.Max is not { } max) return null;
                if (input.Max is not { } inputMax)
                    return $"the field allows at most {max} characters and the input has no max; add max: {max} (or less) to the input";
                return inputMax > max ? $"the input allows {inputMax} characters and the field at most {max}; lower the input's max" : null;
            default:
                return null;
        }
    }

    static FieldShape? Shape(YMap? field)
    {
        if (field == null) return null;
        if (field["ref"] is YScalar r) return new FieldShape(FieldType.Ref, [], r, null, 0, 0);
        if (field["type"] is not YScalar t || FieldRules.TypeOf(t.Value) is not { } type) return null;
        var values = (field["values"] as YSeq)?.Items.OfType<YScalar>().Select(v => v.Value).ToArray() ?? [];
        return new FieldShape(type, values, null, Number(field["max"]),
            (int?)Number(field["precision"]) ?? FieldDef.DefaultPrecision, (int?)Number(field["scale"]) ?? FieldDef.DefaultScale);
    }

    static decimal? Number(YNode? n) =>
        n is YScalar { IsPlain: true } s && decimal.TryParse(s.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : null;

    static string TypeText(FieldShape s) => s.Type switch
    {
        FieldType.Ref => "a reference",
        FieldType.Enum => "an enum",
        FieldType.Int => "an int",
        var t => $"a {t.ToString().ToLowerInvariant()}",
    };

    // ---- conditions ----

    /// <summary>An ADR-0002 condition on <paramref name="entity"/>'s field paths, checked like a query's where
    /// (KARU320–322); <c>{ param: ... }</c> is KARU323, with a message saying that conditions take no parameters.</summary>
    internal static void CheckCondition(SymbolTable table, EntitySymbol entity, YNode node, string ctx, List<Diagnostic> diags)
    {
        QueryRules.ReadCondition(node, p => QueryRules.ResolvePath(table, entity, p, ctx, diags), ctx, diags,
            "conditions take no parameters; write a value instead");
    }
}
