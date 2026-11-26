using Karu.Metamodel;
using Karu.Model.Diagnostics;
using Karu.Model.Yaml;
using YamlDotNet.Core;

namespace Karu.Model.Rules;

/// <summary>
/// Snapshots and reference conditions (add-reference-snapshot, ADR-0034).
/// <list type="bullet">
/// <item><see cref="Apply"/> runs right after <see cref="FieldTypeExpansion"/>, so every source field is in its long form,
/// and before every other rule. It checks each <c>snapshot</c> field (KARU339, design D1) and rewrites a valid one in place
/// into a typed field: the source's <c>type</c>, <c>min</c>, <c>max</c>, <c>values</c>, <c>precision</c> and
/// <c>scale</c>, and the derived <c>required</c> (design D2), beside its <c>snapshot</c> and <c>renamedFrom</c>. Later
/// rules therefore see a typed field that still carries <c>snapshot</c>; the field rules skip it, and the
/// <c>sets</c>, ownership and collection rules refuse it by that key.</item>
/// <item><see cref="Check"/> runs after the reference rules and checks <c>refWhen</c> (KARU340, design D5).</item>
/// </list>
/// A feature whose application file has YAML or schema errors is skipped.
/// </summary>
static class SnapshotRules
{
    const string SnapshotKey = "snapshot";
    const string RefWhenKey = "refWhen";
    /// <summary>The source keys a snapshot copies (design D2).</summary>
    static readonly string[] Copied = ["type", "min", "max", "values", "precision", "scale"];

    /// <summary>True when <paramref name="field"/> is declared with <c>snapshot</c>.</summary>
    public static bool IsSnapshot(YNode? field) => field is YMap m && m.KeyOf(SnapshotKey) != null;

    public static void Apply(LoadedModel model)
    {
        var diags = model.Diagnostics;
        var table = CommandRules.Symbols(model);
        var skipped = new HashSet<FeatureSymbols>();
        for (var i = 0; i < model.Features.Count; i++)
            if (table.Features[i].Incomplete || CommandRules.HasStructuralErrors(model.Features[i].App!.Path, diags))
                skipped.Add(table.Features[i]);

        // Keys a snapshot cannot declare, and snapshot or refWhen on command inputs.
        foreach (var f in table.Features.Where(f => !skipped.Contains(f)))
        {
            foreach (var entity in f.Entities.Values)
                foreach (var (key, node) in entity.Fields?.Entries ?? [])
                    if (node is YMap field && field["snapshot"] is YScalar path) StrayKeys(key, field, path, diags);
            foreach (var (command, node) in (f.App!["commands"] as YMap)?.Entries ?? [])
                foreach (var (input, inputNode) in ((node as YMap)?["input"] as YMap)?.Entries ?? [])
                    if (inputNode is YMap m)
                    {
                        if (m.KeyOf(SnapshotKey) is { } s)
                            diags.Add(Diagnostic.Error(s, Codes.SnapshotField,
                                $"'{input.Value}' is an input of command {command.Value}; a snapshot belongs on an entity field, which copies it when its reference is set"));
                        if (m.KeyOf(RefWhenKey) is { } w)
                        {
                            diags.Add(Diagnostic.Error(w, Codes.ReferenceCondition,
                                $"refWhen applies to entity reference fields; '{input.Value}' is an input of command {command.Value}"));
                            Remove(m, RefWhenKey);
                        }
                    }
        }

        var resolver = new Resolver(table, skipped, diags);
        foreach (var f in table.Features.Where(f => !skipped.Contains(f)))
            foreach (var entity in f.Entities.Values)
                foreach (var (key, node) in entity.Fields?.Entries ?? [])
                    if (IsSnapshot(node)) resolver.Resolve(entity, key.Value);
    }

    /// <summary>KARU339 (KARU340 for <c>refWhen</c>) at every key beside <c>snapshot</c> and <c>renamedFrom</c>; the key
    /// is removed so that later rules do not report it again.</summary>
    static void StrayKeys(YScalar name, YMap field, YScalar path, List<Diagnostic> diags)
    {
        foreach (var (key, _) in field.Entries.ToArray())
        {
            if (key.Value is SnapshotKey or "renamedFrom") continue;
            diags.Add(key.Value == RefWhenKey
                ? Diagnostic.Error(key, Codes.ReferenceCondition,
                    $"refWhen applies to reference fields; '{name.Value}' is a snapshot of {path.Value}")
                : Diagnostic.Error(key, Codes.SnapshotField,
                    $"'{name.Value}' is a snapshot, which takes its type, constraints and required from {path.Value}; remove '{key.Value}' (only renamedFrom may be added)"));
            Remove(field, key.Value);
        }
    }

    /// <summary>Resolves snapshot paths, following snapshots of snapshots first and refusing cycles.</summary>
    sealed class Resolver(SymbolTable table, HashSet<FeatureSymbols> skipped, List<Diagnostic> diags)
    {
        /// <summary>A resolved snapshot (true) or one with an error (false), by entity and field.</summary>
        readonly Dictionary<(EntitySymbol, string), bool> _done = new();
        readonly List<(EntitySymbol Entity, string Field)> _stack = [];

        public bool Resolve(EntitySymbol entity, string name)
        {
            if (_done.TryGetValue((entity, name), out var ok)) return ok;
            var field = (YMap)entity.Fields![name]!;
            var pathNode = (YScalar)field["snapshot"]!;
            var at = _stack.FindIndex(s => s.Entity == entity && s.Field == name);
            if (at >= 0)
            {
                // A cycle: reported once, at the snapshot where it was entered.
                var cycle = _stack.Skip(at).Append((Entity: entity, Field: name)).Select(s => $"{s.Entity.Name}.{s.Field}");
                var (first, firstName) = _stack[at];
                diags.Add(Diagnostic.Error((YScalar)((YMap)first.Fields![firstName]!)["snapshot"]!, Codes.SnapshotField,
                    $"snapshots lead back to themselves: {string.Join(" → ", cycle)}; one of them must copy a field that is not a snapshot"));
                foreach (var s in _stack.Skip(at)) _done[s] = false;
                return false;
            }
            _stack.Add((entity, name));
            var source = Walk(entity, name, pathNode);
            _stack.RemoveAt(_stack.Count - 1);
            if (_done.TryGetValue((entity, name), out var marked)) return marked;   // failed inside a cycle
            if (source is { } s1)
                Expand(field, pathNode, s1.Source, s1.Required);
            _done[(entity, name)] = source != null;
            return source != null;
        }

        /// <summary>The source field and whether every step is required, or null after an error.</summary>
        (YMap Source, bool Required)? Walk(EntitySymbol entity, string name, YScalar pathNode)
        {
            var path = pathNode.Value;
            var segs = path.Split('.');
            var ctx = $"snapshot '{name}' of {entity.Name} copies {path}";
            if (segs.Length < 2) return Fail(pathNode, $"{ctx}, but a snapshot path starts at a reference field, such as '{segs[0]}.name'");
            var current = entity;
            var required = true;
            for (var i = 0; i < segs.Length; i++)
            {
                var seg = segs[i];
                var last = i == segs.Length - 1;
                var fields = current.Fields;
                if (fields?.KeyOf(seg) == null)
                {
                    if (skipped.Contains(current.Feature)) return null;
                    if (i == 0 && current.Feature.Children.TryGetValue(current.Name, out var owner) && seg == AggregateRules.OwnerField(owner.Root))
                        return Fail(pathNode, $"{ctx}, but '{seg}' is the owner reference of {current.Name}; a snapshot starts at a reference field the item is given");
                    if (seg is "id" or "deletedAt")
                        return Fail(pathNode, $"{ctx}, but '{seg}' is a platform field; a snapshot copies a declared, stored field");
                    var names = fields?.Entries.Select(e => e.Key.Value).ToList() ?? [];
                    var s = ReferenceRules.Suggest(seg, names);
                    return Fail(pathNode, $"{ctx}, but {current.Name} has no field '{seg}'" +
                        (s != null ? $"; did you mean '{s}'?" : names.Count > 0 ? $". Fields: {string.Join(", ", names)}" : ""));
                }
                if (fields[seg] is not YMap body) return null;   // reported by the schema check
                if (IsSnapshot(body))
                {
                    if (!last) return Fail(pathNode, $"{ctx}, but '{seg}' is a snapshot, not a reference, so it has no field '{segs[i + 1]}'");
                    if (!Resolve(current, seg)) return null;
                    return (body, required && QueryRules.IsTrue(body["required"]));
                }
                if (body["ref"] is YScalar r)
                {
                    if (last)
                        return Fail(pathNode, $"{ctx}, but '{seg}' is a reference; a snapshot ends at a field that is not a reference, such as '{path}.name'");
                    required &= QueryRules.IsTrue(body["required"]);
                    // An unresolved ref is reported where the field is declared.
                    if (ReferenceRules.Resolve(table, current.Feature, r, "", null) is not { } target) return null;
                    current = target;
                    continue;
                }
                if (body.KeyOf("value") != null && body.KeyOf("type") == null)
                {
                    if (ValueObjectRules.OfField(table, current.Feature, body) is not { } vo) return null;   // KARU315 at the field
                    var parts = vo.Fields?.Entries ?? [];
                    if (last)
                        return Fail(pathNode, $"{ctx}, but '{seg}' is a value field; a snapshot copies one of its parts, such as '{path}.{(parts.Count > 0 ? parts[0].Key.Value : "<part>")}'");
                    var partName = segs[i + 1];
                    if (vo.Fields?[partName] is not { } partNode)
                    {
                        var s = ReferenceRules.Suggest(partName, parts.Select(e => e.Key.Value));
                        return Fail(pathNode, $"{ctx}, but value object '{vo.Name}' has no field '{partName}'" + (s != null ? $"; did you mean '{s}'?" : ""));
                    }
                    if (i + 2 < segs.Length)
                        return Fail(pathNode, $"{ctx}, but '{partName}' is not a reference, so it has no field '{segs[i + 2]}'");
                    if (partNode is not YMap part || part["type"] is not YScalar) return null;   // reported at the part
                    return (part, required && QueryRules.IsTrue(body["required"]) && QueryRules.IsTrue(part["required"]));
                }
                if (!last)
                    return Fail(pathNode, i == 0
                        ? $"{ctx}, but '{seg}' is not a reference; a snapshot starts at a reference field of {entity.Name}"
                        : $"{ctx}, but '{seg}' is not a reference, so it has no field '{segs[i + 1]}'");
                if (body.KeyOf("computed") != null && !QueryRules.IsTrue(body["stored"]))
                    return Fail(pathNode, $"{ctx}, but '{seg}' is calculated on read and has no column; a snapshot copies a stored field");
                if (body["type"] is not YScalar t || FieldRules.TypeOf(t.Value) == null) return null;   // reported at the field
                return (body, required && QueryRules.IsTrue(body["required"]));
            }
            return null;
        }

        (YMap, bool)? Fail(YNode at, string message)
        {
            diags.Add(Diagnostic.Error(at, Codes.SnapshotField, message));
            return null;
        }
    }

    /// <summary>Gives a valid snapshot field the source's type and constraints and the derived required, in place.</summary>
    static void Expand(YMap field, YScalar pathNode, YMap source, bool required)
    {
        foreach (var key in Copied)
            if (source.KeyOf(key) is { } k) field.Entries.Add(new(k, source[key]!));
        field.Entries.Add(new(Scalar(pathNode, "required"), Scalar(pathNode, required ? "true" : "false")));
    }

    // ---- reference conditions ----

    /// <summary>KARU340: <c>refWhen</c> only on reference fields of entities (a snapshot or command input was reported by
    /// <see cref="Apply"/>), as an ADR-0002 condition on the target's fields and reference paths without parameters.
    /// Errors of the condition checker are reported with its message under KARU340.</summary>
    public static void Check(LoadedModel model, List<Diagnostic> diags)
    {
        var table = CommandRules.Symbols(model);
        for (var i = 0; i < model.Features.Count; i++)
        {
            var f = table.Features[i];
            if (f.Incomplete || CommandRules.HasStructuralErrors(model.Features[i].App!.Path, diags)) continue;
            foreach (var entity in f.Entities.Values)
                foreach (var (key, node) in entity.Fields?.Entries ?? [])
                {
                    if (node is not YMap field || field.KeyOf(RefWhenKey) is not { } at || field[RefWhenKey] is not { } condition) continue;
                    if (field["ref"] is not YScalar r)
                    {
                        diags.Add(Diagnostic.Error(at, Codes.ReferenceCondition,
                            $"refWhen is a condition on the record a reference points at; '{key.Value}' is not a reference"));
                        continue;
                    }
                    if (ReferenceRules.Resolve(table, f, r, "", null) is not { } target) continue;   // reported by the reference rules
                    var ctx = $"the refWhen of '{key.Value}' of {entity.Name}";
                    var found = new List<Diagnostic>();
                    QueryRules.ReadCondition(condition, p => QueryRules.ResolvePath(table, target, p, ctx, found), ctx, found,
                        "a reference condition has no parameters; write a value instead");
                    diags.AddRange(found.Select(d => d.Severity == Severity.Error ? d with { Code = Codes.ReferenceCondition } : d));
                }
        }
    }

    static void Remove(YMap map, string key) => map.Entries.RemoveAll(e => e.Key.Value == key);

    static YScalar Scalar(YNode at, string value) =>
        new() { File = at.File, Line = at.Line, Col = at.Col, Value = value, Style = ScalarStyle.Plain };
}
