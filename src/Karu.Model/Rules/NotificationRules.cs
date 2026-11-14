using Karu.Metamodel;
using Karu.Model.Diagnostics;
using Karu.Model.Yaml;
using YamlDotNet.Core;

namespace Karu.Model.Rules;

/// <summary>Notification rule semantics on positioned YAML (add-notifications design D1, D2, D4): rule names (KARU305,
/// KARU505), triggers (KARU818), recipients (KARU819) and message placeholders (KARU820). Structural errors stay with
/// schema validation; a feature whose file has YAML or schema errors is skipped, and names into it are not reported.
/// The metamodel builder never throws on what fails here: a model with errors is simply never built.</summary>
static class NotificationRules
{
    static readonly string[] ApprovalEvents = ["requested", "decided", "escalated", "completed"];

    /// <summary>What a trigger resolved to; every part is null/empty when it did not resolve (already reported).</summary>
    sealed record Trigger(bool IsApproval, string? Event, List<EntitySymbol> Entities, string EventName, bool Resolved);

    public static void Check(LoadedModel model, List<Diagnostic> diags)
    {
        var table = CommandRules.Symbols(model);
        var usable = new HashSet<FeatureSymbols>();
        for (var i = 0; i < model.Features.Count; i++)
            if (!table.Features[i].Incomplete && !CommandRules.HasStructuralErrors(model.Features[i].App!.Path, diags))
                usable.Add(table.Features[i]);
        var roles = (((model.Manifest?.Root as YMap)?["roles"] as YSeq)?.Items ?? [])
            .OfType<YScalar>().Select(s => s.Value).Where(s => s != "System").ToList();
        var sources = new SourceText(model.Root);

        for (var i = 0; i < model.Features.Count; i++)
        {
            var f = table.Features[i];
            if (!usable.Contains(f)) continue;
            foreach (var (key, node) in (f.App!["notifications"] as YMap)?.Entries ?? [])
            {
                NameRules.CheckNotification(key, f, model.Features[i].Ui?.Root as YMap, diags);
                if (node is not YMap rule) continue;
                var trigger = CheckTrigger(table, usable, f, rule["trigger"] as YMap, diags);
                CheckRecipient(roles, trigger, rule["to"] as YMap, diags);
                if (rule["message"] is YMap message && message["text"] is YScalar text)
                    CheckText(table, sources, trigger, text, diags);
            }
        }
    }

    // ---- trigger (KARU818) ----

    static Trigger CheckTrigger(SymbolTable table, HashSet<FeatureSymbols> usable, FeatureSymbols f, YMap? trigger, List<Diagnostic> diags)
    {
        var none = new Trigger(false, null, [], "", false);
        if (trigger?["event"] is not YScalar eventNode) return none;
        var step = trigger["step"] as YScalar;
        if (trigger["approval"] is YScalar approvalNode)
            return CheckApprovalTrigger(table, usable, f, approvalNode, eventNode, step, diags);

        if (step != null)
            diags.Add(Diagnostic.Error(step, Codes.NotificationTrigger, "'step' needs an approval trigger."));
        var (target, name) = Split(table, f, eventNode.Value);
        if (target == null)
        {
            diags.Add(Diagnostic.Error(eventNode, Codes.NotificationTrigger,
                $"No event '{eventNode.Value}' exists (there is no feature '{eventNode.Value[..eventNode.Value.IndexOf('.')]}')."));
            return none;
        }
        if (!usable.Contains(target)) return none;
        var events = target.App!["events"] as YMap;
        if (events?.KeyOf(name) == null)
        {
            diags.Add(Diagnostic.Error(eventNode, Codes.NotificationTrigger,
                Unknown("event", $"{target.Qualifier}.{name}", name, events?.Entries.Select(e => e.Key.Value).ToList() ?? [])));
            return none;
        }
        return new Trigger(false, null, Emitters(table, target, name), name, true);
    }

    static Trigger CheckApprovalTrigger(SymbolTable table, HashSet<FeatureSymbols> usable, FeatureSymbols f, YScalar approvalNode,
        YScalar eventNode, YScalar? step, List<Diagnostic> diags)
    {
        var none = new Trigger(true, null, [], "", false);
        string? approvalEvent = null;
        if (ApprovalEvents.Contains(eventNode.Value)) approvalEvent = eventNode.Value;
        else
            diags.Add(Diagnostic.Error(eventNode, Codes.NotificationTrigger,
                $"'{eventNode.Value}' is not an approval event; use requested, decided, escalated or completed."));
        if (step != null && approvalEvent == "completed")
            diags.Add(Diagnostic.Error(step, Codes.NotificationTrigger, "step applies to requested, decided and escalated only."));

        var (target, name) = Split(table, f, approvalNode.Value);
        if (target == null)
        {
            diags.Add(Diagnostic.Error(approvalNode, Codes.NotificationTrigger,
                $"No approval '{approvalNode.Value}' exists (there is no feature '{approvalNode.Value[..approvalNode.Value.IndexOf('.')]}')."));
            return none with { Event = approvalEvent };
        }
        if (!usable.Contains(target)) return none with { Event = approvalEvent };
        var approvals = target.App!["approvals"] as YMap;
        if (approvals?[name] is not YMap approval)
        {
            diags.Add(Diagnostic.Error(approvalNode, Codes.NotificationTrigger,
                Unknown("approval", $"{target.Qualifier}.{name}", name, approvals?.Entries.Select(e => e.Key.Value).ToList() ?? [])));
            return none with { Event = approvalEvent };
        }
        if (approvalEvent == "escalated")
        {
            var stepMaps = ((approval["steps"] as YSeq)?.Items ?? []).OfType<YMap>()
                .Select(s => (Name: (s["name"] as YScalar)?.Value, Escalates: s.KeyOf("escalate") != null))
                .Where(s => s.Name != null).ToList();
            var escalating = stepMaps.Where(s => s.Escalates).Select(s => s.Name!).ToList();
            if (escalating.Count == 0)
                diags.Add(Diagnostic.Error(eventNode, Codes.NotificationTrigger,
                    $"No step of {name} escalates; add escalate to a step ({string.Join(", ", stepMaps.Select(s => s.Name))}) to notify on escalated."));
            // a step that does not exist is reported below as an unknown step
            if (step != null && stepMaps.Any(s => s.Name == step.Value && !s.Escalates))
                diags.Add(Diagnostic.Error(step, Codes.NotificationTrigger,
                    $"{step.Value} does not escalate; escalated applies to steps with escalate " +
                    $"({(escalating.Count == 0 ? $"none in {name}" : string.Join(", ", escalating))})."));
        }
        if (step != null && approvalEvent != "completed")
        {
            var steps = ((approval["steps"] as YSeq)?.Items ?? []).OfType<YMap>().Select(s => (s["name"] as YScalar)?.Value)
                .OfType<string>().ToList();
            if (!steps.Contains(step.Value))
                diags.Add(Diagnostic.Error(step, Codes.NotificationTrigger,
                    $"{name} has no step '{step.Value}'; its steps are {string.Join(", ", steps)}."));
        }
        var entities = new List<EntitySymbol>();
        if (approval["on"] is YScalar on)
        {
            var dot = on.Value.IndexOf('.');
            if (dot < 0 || on.Value[..dot] == target.Qualifier)
                if (target.Entities.TryGetValue(dot < 0 ? on.Value : on.Value[(dot + 1)..], out var entity)) entities.Add(entity);
        }
        return new Trigger(true, approvalEvent, entities, name, true);
    }

    /// <summary>The entities whose commands emit <paramref name="eventName"/> (an event of <paramref name="target"/>), in
    /// declaration order, each once.</summary>
    static List<EntitySymbol> Emitters(SymbolTable table, FeatureSymbols target, string eventName)
    {
        var entities = new List<EntitySymbol>();
        foreach (var (_, node) in (target.App!["commands"] as YMap)?.Entries ?? [])
        {
            if (node is not YMap command || command["on"] is not YScalar on) continue;
            var emits = command["emits"] switch { YScalar s => [s], YSeq seq => seq.Items.OfType<YScalar>().ToList(), _ => [] };
            if (!emits.Any(e => e.Value == eventName || e.Value == $"{target.Qualifier}.{eventName}")) continue;
            if (ReferenceRules.Resolve(table, target, on, "", null) is { } entity && !entities.Contains(entity)) entities.Add(entity);
        }
        return entities;
    }

    // ---- recipient (KARU819) ----

    static void CheckRecipient(List<string> roles, Trigger trigger, YMap? to, List<Diagnostic> diags)
    {
        if (to == null) return;
        if (to["role"] is YScalar role)
        {
            if (role.Value == "System")
                diags.Add(Diagnostic.Error(role, Codes.NotificationRecipient, "System is not a role people hold; name an application role."));
            else if (roles.Count == 0)
                diags.Add(Diagnostic.Error(role, Codes.NotificationRecipient, "This model declares no roles, so a rule cannot notify a role."));
            else if (!roles.Contains(role.Value))
                diags.Add(Diagnostic.Error(role, Codes.NotificationRecipient,
                    $"Role '{role.Value}' is not declared in app.yaml; declared roles: {string.Join(", ", roles)}"));
        }
        // An approval trigger whose event is not valid is reported (KARU818) and judged no further.
        if (to.KeyOf("approvers") is { } approvers && (!trigger.IsApproval || trigger.Event is not (null or "requested" or "escalated")))
            diags.Add(Diagnostic.Error(approvers, Codes.NotificationRecipient,
                "Approvers are told only when a step asks them; use approvers with event requested or escalated."));
        if (to.KeyOf("requester") is { } requester && !trigger.IsApproval)
            diags.Add(Diagnostic.Error(requester, Codes.NotificationRecipient, "Only approval triggers have a requester."));
    }

    // ---- placeholders (KARU820) ----

    static void CheckText(SymbolTable table, SourceText sources, Trigger trigger, YScalar text, List<Diagnostic> diags)
    {
        var value = text.Value;
        var map = sources.Map(text);
        Diagnostic At(int index, string message) =>
            new(text.File, map.Line(index), map.Col(index), Severity.Error, Codes.NotificationPlaceholder, message);

        var placeholders = new List<(string Name, int Index)>();
        for (var i = 0; i < value.Length;)
        {
            if (value[i] == '}')
            {
                diags.Add(At(i, "The text has a '}' without '{'."));
                i++;
            }
            else if (value[i] == '{')
            {
                var close = value.IndexOfAny(['{', '}'], i + 1);
                if (close < 0 || value[close] == '{')
                {
                    diags.Add(At(i, "The text has an unclosed '{'; placeholders are written {field}."));
                    i = close < 0 ? value.Length : close;
                }
                else if (close == i + 1)
                {
                    diags.Add(At(i, "The text has an empty '{}'; placeholders are written {field}."));
                    i = close + 1;
                }
                else
                {
                    placeholders.Add((value[(i + 1)..close], i));
                    i = close + 1;
                }
            }
            else i++;
        }
        if (placeholders.Count == 0 || !trigger.Resolved) return;

        if (trigger.Entities.Count == 0)
        {
            if (!trigger.IsApproval)   // an approval whose entity does not resolve is reported by ApprovalRules
                diags.Add(At(placeholders[0].Index,
                    $"No command emits {trigger.EventName}, so its record fields are unknown; remove the placeholders."));
            return;
        }
        foreach (var (name, index) in placeholders)
        {
            if (Problem(table, trigger.Entities[0], name) is { } problem) diags.Add(At(index, problem));
            foreach (var other in trigger.Entities.Skip(1))
                if (Problem(table, other, name) != null)
                    diags.Add(At(index, $"'{name}' is not a field of {other.Name}, whose commands also emit {trigger.EventName}."));
        }
    }

    /// <summary>Null when <paramref name="name"/> is a placeholder the entity can fill (<c>id</c>, a stored scalar field
    /// or a value part), otherwise the message.</summary>
    static string? Problem(SymbolTable table, EntitySymbol entity, string name)
    {
        if (name == "id") return null;
        var dot = name.IndexOf('.');
        var first = dot < 0 ? name : name[..dot];
        var fields = entity.Fields;
        if (fields?[first] is not YMap field)
            return $"{entity.Name} has no field '{first}'" + Hint(first, fields?.Entries.Select(e => e.Key.Value) ?? [], "fields");
        if (field.KeyOf("ref") != null)
            return $"'{first}' is a reference; placeholders take {entity.Name}'s own fields{Examples(fields!)}.";
        if (field.KeyOf("value") != null && field.KeyOf("type") == null)
        {
            var parts = ValueObjectRules.OfField(table, entity.Feature, field)?.Fields;
            if (dot < 0)
                return $"'{first}' is a value field; name one of its parts, e.g. {{{first}.{parts?.Entries.FirstOrDefault().Key?.Value ?? "part"}}}.";
            var part = name[(dot + 1)..];
            if (parts?.KeyOf(part) != null) return null;
            return $"'{first}' has no part '{part}'" + Hint(part, parts?.Entries.Select(e => e.Key.Value) ?? [], "parts");
        }
        if (dot >= 0) return $"'{first}' is not a value field, so it has no part '{name[(dot + 1)..]}'.";
        return IsComputedUnstored(field) ? $"'{first}' is computed and not stored; it has no value to show." : null;
    }

    static bool IsComputedUnstored(YMap field) =>
        field.KeyOf("computed") != null && !(field["stored"] is YScalar s && YamlTreeLoader.ScalarToJson(s).Value is true);

    static string Examples(YMap fields)
    {
        var names = fields.Entries
            .Where(e => e.Value is YMap f && f.KeyOf("ref") == null && f.KeyOf("value") == null && !IsComputedUnstored(f))
            .Select(e => e.Key.Value).Take(2).ToList();
        return names.Count > 0 ? $" (e.g. {string.Join(", ", names)})" : "";
    }

    // ---- helpers ----

    static string Hint(string text, IEnumerable<string> candidates, string noun)
    {
        var names = candidates.ToList();
        return ReferenceRules.Suggest(text, names) is { } s ? $" (did you mean '{s}'?)."
            : names.Count > 0 ? $"; its {noun} are {string.Join(", ", names)}." : ".";
    }

    static string Unknown(string kind, string display, string name, List<string> declared) =>
        ReferenceRules.Suggest(name, declared) is { } s ? $"No {kind} '{display}' exists (did you mean '{s}'?)."
        : declared.Count > 0 ? $"No {kind} '{display}' exists; declared {kind}s: {string.Join(", ", declared)}."
        : $"No {kind} '{display}' exists.";

    static (FeatureSymbols? Feature, string Name) Split(SymbolTable table, FeatureSymbols from, string text)
    {
        var dot = text.IndexOf('.');
        return dot < 0 ? (from, text) : (table.Find(text[..dot]), text[(dot + 1)..]);
    }

    /// <summary>Reads source files so that a position inside a text scalar can be computed exactly: the node only knows
    /// where the scalar starts, and quoting and escapes make value offsets differ from source offsets.</summary>
    sealed class SourceText(string root)
    {
        readonly Dictionary<string, string[]?> _lines = new();

        public Offsets Map(YScalar scalar)
        {
            if (!_lines.TryGetValue(scalar.File, out var lines))
            {
                try { lines = File.ReadAllText(Path.Combine(root, scalar.File)).Split('\n'); }
                catch (IOException) { lines = null; }
                _lines[scalar.File] = lines;
            }
            return new Offsets(scalar, lines is { } l ? Decode(scalar, l) : null);
        }

        /// <summary>The source column offset (from the scalar start) of each character of the value, or null when the
        /// scalar spans lines, uses a block style, or does not decode to its value (positions then fall back to the start).</summary>
        static int[]? Decode(YScalar scalar, string[] lines)
        {
            if (scalar.Line < 1 || scalar.Line > lines.Length) return null;
            var raw = lines[scalar.Line - 1].TrimEnd('\r');
            var start = scalar.Col - 1;
            if (start < 0 || start >= raw.Length) return null;
            var offsets = new List<int>();
            var value = scalar.Value;
            switch (scalar.Style)
            {
                case ScalarStyle.Plain:
                    if (string.CompareOrdinal(raw, start, value, 0, value.Length) != 0 || start + value.Length > raw.Length) return null;
                    return Enumerable.Range(0, value.Length).ToArray();
                case ScalarStyle.SingleQuoted:
                    if (raw[start] != '\'') return null;
                    for (var i = start + 1; i < raw.Length && offsets.Count < value.Length; i++)
                    {
                        offsets.Add(i - start);
                        if (raw[i] == '\'' && i + 1 < raw.Length && raw[i + 1] == '\'') i++;
                        else if (raw[i] == '\'') return null;
                    }
                    break;
                case ScalarStyle.DoubleQuoted:
                    if (raw[start] != '"') return null;
                    for (var i = start + 1; i < raw.Length && offsets.Count < value.Length; i++)
                    {
                        offsets.Add(i - start);
                        if (raw[i] != '\\') continue;
                        if (i + 1 >= raw.Length) return null;
                        i += raw[i + 1] switch { 'x' => 3, 'u' => 5, 'U' => 9, _ => 1 };
                    }
                    break;
                default: return null;
            }
            return offsets.Count == value.Length && Reencode(raw, start, scalar) ? offsets.ToArray() : null;
        }

        /// <summary>A quoted scalar must close on the same line and decode back to the value: the check that the offsets
        /// really belong to this scalar (a mismatch means escapes this decoder does not model).</summary>
        static bool Reencode(string raw, int start, YScalar scalar)
        {
            var quote = scalar.Style == ScalarStyle.SingleQuoted ? '\'' : '"';
            var text = new System.Text.StringBuilder();
            for (var i = start + 1; i < raw.Length; i++)
            {
                var c = raw[i];
                if (scalar.Style == ScalarStyle.SingleQuoted)
                {
                    if (c == '\'' && i + 1 < raw.Length && raw[i + 1] == '\'') { text.Append('\''); i++; }
                    else if (c == quote) return text.ToString() == scalar.Value;
                    else text.Append(c);
                }
                else if (c == '\\' && i + 1 < raw.Length && raw[i + 1] is '"' or '\\' or '/')
                {
                    text.Append(raw[i + 1]);
                    i++;
                }
                else if (c == '\\') return false;   // other escapes: not modelled, fall back to the scalar start
                else if (c == quote) return text.ToString() == scalar.Value;
                else text.Append(c);
            }
            return false;
        }
    }

    sealed class Offsets(YScalar scalar, int[]? offsets)
    {
        public int Line(int index) => scalar.Line;
        public int Col(int index) => scalar.Col + (offsets != null && index < offsets.Length ? offsets[index] : 0);
    }
}
