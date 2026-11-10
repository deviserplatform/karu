using Karu.Model.Diagnostics;
using Karu.Model.Yaml;

namespace Karu.Model.Rules;

/// <summary>The handler, event and subscriber rules of add-handlers-and-events (design D3, D4): event names (KARU305,
/// KARU505, through <see cref="NameRules.CheckEvent"/>) and event field names (KARU3xx, through
/// <see cref="NameRules.CheckField"/>), a contract's <c>event</c> (KARU922), a command's <c>handler</c> (KARU921), its
/// <c>emits</c> items (KARU923) and their payloads (KARU924), subscribers (KARU925, KARU926) and events no command emits
/// (KARU927, warning). Contract shapes (KARU901) and the uses that silence KARU908 are <see cref="ContractRules"/>'s. A
/// feature whose application file has YAML or schema errors is skipped, and names into it are not reported, so one
/// broken key does not cascade. The metamodel builder relies on these rules: whatever passes here, it can build.</summary>
static class EventRules
{
    const string EventTypesText = "event fields are string, int, decimal, bool, date or datetime";

    /// <summary>The events and contracts of one checked feature, as declared.</summary>
    sealed class Feature(FeatureSymbols symbols)
    {
        public FeatureSymbols Symbols { get; } = symbols;
        public Dictionary<string, (YScalar Key, YMap? Body)> Events { get; } = new();
        public Dictionary<string, YMap> Contracts { get; } = new();
        public HashSet<string> Emitted { get; } = new();
    }

    public static void Check(LoadedModel model, List<Diagnostic> diags)
    {
        var table = CommandRules.Symbols(model);
        var misnamed = new HashSet<YScalar>();   // a reported name gets no unemitted warning on top
        foreach (var f in table.Features)
            foreach (var (key, _) in (f.App?["events"] as YMap)?.Entries ?? [])
                if (!NameRules.CheckEvent(key, f, diags)) misnamed.Add(key);

        var features = new Dictionary<FeatureSymbols, Feature>();
        for (var i = 0; i < model.Features.Count; i++)
        {
            var f = table.Features[i];
            if (f.Incomplete || CommandRules.HasStructuralErrors(model.Features[i].App!.Path, diags)) continue;
            var feature = new Feature(f);
            foreach (var (key, body) in (f.App!["events"] as YMap)?.Entries ?? [])
            {
                feature.Events.TryAdd(key.Value, (key, body as YMap));
                var columns = new Dictionary<string, string>();
                foreach (var (fieldKey, _) in ((body as YMap)?["fields"] as YMap)?.Entries ?? [])
                    NameRules.CheckField(fieldKey, columns, diags);
            }
            foreach (var (key, body) in (f.App!["contracts"] as YMap)?.Entries ?? [])
                if (body is YMap b) feature.Contracts.TryAdd(key.Value, b);
            features[f] = feature;
        }

        foreach (var feature in features.Values)
            foreach (var (key, body) in (feature.Symbols.App!["contracts"] as YMap)?.Entries ?? [])
                if (body is YMap c && Kind(c) == "eventHandler" && c["event"] is YScalar e)
                    ResolveEvent(table, features, feature.Symbols, e, diags, Codes.ContractEvent,
                        (target, hint) => $"contract '{key.Value}' handles '{e.Value}', which is not an event of feature '{target.Folder}'{hint}",
                        q => $"contract '{key.Value}' handles '{e.Value}', but there is no feature '{q}'");

        foreach (var feature in features.Values)
        {
            foreach (var (key, node) in (feature.Symbols.App!["commands"] as YMap)?.Entries ?? [])
                if (node is YMap c) CheckCommand(table, features, feature, key, c, diags);
            CheckSubscribers(table, features, feature, diags);
        }

        foreach (var feature in features.Values)
            foreach (var (name, (key, _)) in feature.Events)
                if (!feature.Emitted.Contains(name) && !misnamed.Contains(key))
                    diags.Add(Diagnostic.Warning(key, Codes.UnemittedEvent, $"event '{name}' is not emitted by any command"));
    }

    // ---- commands ----

    static void CheckCommand(SymbolTable table, Dictionary<FeatureSymbols, Feature> features, Feature feature, YScalar key, YMap c,
        List<Diagnostic> diags)
    {
        var f = feature.Symbols;
        var entity = c["on"] is YScalar on ? ReferenceRules.Resolve(table, f, on, "", null) : null;   // reported by CommandRules
        if (c["handler"] is YScalar handler) CheckHandler(table, features, f, entity, handler, diags);

        List<YScalar> emits = c["emits"] switch
        {
            YScalar s => [s],
            YSeq seq => seq.Items.OfType<YScalar>().ToList(),
            _ => [],
        };
        var seen = new HashSet<string>();
        foreach (var item in emits)
        {
            var text = item.Value;
            var dot = text.IndexOf('.');
            var name = dot >= 0 ? text[(dot + 1)..] : text;
            if (dot >= 0 && text[..dot] != f.Qualifier)
            {
                diags.Add(Diagnostic.Error(item, Codes.EmitsTarget,
                    $"command '{key.Value}' emits '{text}'; a command emits events of its own feature '{f.Folder}'"));
                continue;
            }
            if (!seen.Add(name))
            {
                diags.Add(Diagnostic.Error(item, Codes.EmitsTarget, $"event '{text}' is listed twice"));
                continue;
            }
            if (!feature.Events.TryGetValue(name, out var declared))
            {
                var s = ReferenceRules.Suggest(name, feature.Events.Keys);
                var hint = s != null ? $"; did you mean '{(dot >= 0 ? f.Qualifier + "." : "")}{s}'?"
                    : feature.Events.Count > 0 ? $". Events: {string.Join(", ", feature.Events.Keys)}" : "";
                diags.Add(Diagnostic.Error(item, Codes.EmitsTarget, $"'{text}' is not an event of feature '{f.Folder}'{hint}"));
                continue;
            }
            feature.Emitted.Add(name);
            if (entity != null && features.ContainsKey(entity.Feature))
                CheckPayload(key.Value, c["input"] as YMap, entity, item, declared.Body, diags);
        }
    }

    /// <summary>KARU921: <paramref name="handler"/> names a command handler whose input is the command's entity
    /// (<paramref name="entity"/>, null when <c>on</c> did not resolve, so only the name and kind are checked).</summary>
    static void CheckHandler(SymbolTable table, Dictionary<FeatureSymbols, Feature> features, FeatureSymbols f, EntitySymbol? entity,
        YScalar handler, List<Diagnostic> diags)
    {
        var text = handler.Value;
        var (target, name) = Split(table, f, text);
        if (target == null)
        {
            diags.Add(Diagnostic.Error(handler, Codes.HandlerTarget, $"'{text}' is not a contract: there is no feature '{text[..text.IndexOf('.')]}'"));
            return;
        }
        if (!features.TryGetValue(target, out var feature)) return;
        if (!feature.Contracts.TryGetValue(name, out var contract))
        {
            var s = ReferenceRules.Suggest(name, feature.Contracts.Keys);
            var handlers = feature.Contracts.Where(e => Kind(e.Value) == "commandHandler").Select(e => e.Key).ToList();
            var hint = s != null ? $"; did you mean '{(text.Contains('.') ? target.Qualifier + "." : "")}{s}'?"
                : handlers.Count > 0 ? $". Command handlers: {string.Join(", ", handlers)}" : "";
            diags.Add(Diagnostic.Error(handler, Codes.HandlerTarget, $"'{text}' is not a contract of feature '{target.Folder}'{hint}"));
            return;
        }
        if (Kind(contract) != "commandHandler")
        {
            diags.Add(Diagnostic.Error(handler, Codes.HandlerTarget,
                $"'{text}' is {ContractRules.KindText(Kind(contract))}; handler names a command handler"));
            return;
        }
        if (entity != null && Input(target, contract) is { } input && input != entity)
            diags.Add(Diagnostic.Error(handler, Codes.HandlerTarget,
                $"command handler '{text}' has input '{input.QualifiedName}', not '{entity.QualifiedName}'"));
    }

    /// <summary>KARU924 (design D4): each event field resolves to the command's input of that name first, then to a
    /// field of its entity, of the same type (an enum may fill a string). References and fields calculated on read
    /// never fill. Each problem is reported at the emits item, in event field order.</summary>
    static void CheckPayload(string command, YMap? inputs, EntitySymbol entity, YScalar item, YMap? @event, List<Diagnostic> diags)
    {
        var text = item.Value;
        foreach (var (fieldKey, typeNode) in (@event?["fields"] as YMap)?.Entries ?? [])
        {
            var field = fieldKey.Value;
            if (field is "id" or "deletedAt" || typeNode is not YScalar { Value: var type }) continue;   // KARU3xx or schema
            var prefix = $"event '{text}' field '{field}'";
            string? problem;
            if (inputs?[field] is YMap input)
                problem = input.KeyOf("value") != null ? null   // KARU316 at the input (CommandRules)
                    : Fill(input, type, $"input '{field}' of '{command}'", prefix);
            else if (entity.Fields?[field] is YMap { } valueField && valueField.KeyOf("value") != null)
            {
                diags.Add(Diagnostic.Error(fieldKey, Codes.ValueFieldMisuse,
                    $"'{field}' is a value field; events take scalar fields only"));
                continue;
            }
            else if (entity.Fields?[field] is YMap declared)
            {
                var source = $"'{entity.Name}.{field}'";
                problem = declared.KeyOf("computed") != null && !IsTrue(declared["stored"])
                    ? $"{prefix} cannot be filled from {source}, which is calculated on read and not stored"
                    : Fill(declared, type, source, prefix);
            }
            else problem = $"{prefix} is neither an input of '{command}' nor a field of '{entity.Name}'";
            if (problem != null) diags.Add(Diagnostic.Error(item, Codes.EventPayload, problem));
        }
    }

    /// <summary>Null when <paramref name="source"/> (an input or an entity field) fills an event field of
    /// <paramref name="type"/>; otherwise the message.</summary>
    static string? Fill(YMap source, string type, string sourceText, string prefix)
    {
        if (source.KeyOf("ref") != null) return $"{prefix} cannot be filled from {sourceText}, a reference; {EventTypesText}";
        if (source["type"] is not YScalar { Value: var sourceType }) return null;   // reported by the schema check
        if (sourceType == type || sourceType == "enum" && type == "string") return null;
        return $"{prefix} is {type}, but {sourceText} is {sourceType}";
    }

    static bool IsTrue(YNode? n) =>
        n is YScalar s && YamlTreeLoader.ScalarToJson(s) is { Type: Newtonsoft.Json.Linq.JTokenType.Boolean } j && (bool)j;

    // ---- subscribers ----

    static void CheckSubscribers(SymbolTable table, Dictionary<FeatureSymbols, Feature> features, Feature feature, List<Diagnostic> diags)
    {
        var f = feature.Symbols;
        var subscribed = new HashSet<string>();
        foreach (var node in (f.App!["subscribers"] as YSeq)?.Items ?? [])
        {
            if (node is not YMap s || s["on"] is not YScalar on || s["handler"] is not YScalar handler) continue;   // schema
            var @event = ResolveEvent(table, features, f, on, diags, Codes.SubscriberTarget,
                (target, hint) => $"'{on.Value}' is not an event of feature '{target.Folder}'{hint}",
                q => $"'{on.Value}' is not an event: there is no feature '{q}'");

            var text = handler.Value;
            var dot = text.IndexOf('.');
            if (dot >= 0 && text[..dot] != f.Qualifier)
            {
                diags.Add(Diagnostic.Error(handler, Codes.SubscriberTarget,
                    $"a subscriber's handler is a contract of its own feature '{f.Folder}'; '{text}' is not"));
                continue;
            }
            var name = dot >= 0 ? text[(dot + 1)..] : text;
            if (!feature.Contracts.TryGetValue(name, out var contract))
            {
                var suggestion = ReferenceRules.Suggest(name, feature.Contracts.Keys);
                var handlers = feature.Contracts.Where(e => Kind(e.Value) == "eventHandler").Select(e => e.Key).ToList();
                var hint = suggestion != null ? $"; did you mean '{(dot >= 0 ? f.Qualifier + "." : "")}{suggestion}'?"
                    : handlers.Count > 0 ? $". Event handlers: {string.Join(", ", handlers)}" : "";
                diags.Add(Diagnostic.Error(handler, Codes.SubscriberTarget, $"'{text}' is not a contract of feature '{f.Folder}'{hint}"));
                continue;
            }
            if (Kind(contract) != "eventHandler")
            {
                diags.Add(Diagnostic.Error(handler, Codes.SubscriberTarget,
                    $"'{text}' is {ContractRules.KindText(Kind(contract))}; a subscriber's handler is an event handler"));
                continue;
            }
            if (!subscribed.Add(name))
            {
                diags.Add(Diagnostic.Error(handler, Codes.SubscriberEvent, $"'{text}' is subscribed twice"));
                continue;
            }
            if (@event == null || contract["event"] is not YScalar handles
                || ResolveEvent(table, features, f, handles, null) is not { } handled) continue;
            if (handled != @event)
                diags.Add(Diagnostic.Error(handler, Codes.SubscriberEvent, $"'{text}' handles '{handled}', not '{@event}'"));
        }
    }

    // ---- helpers ----

    /// <summary>Resolves <c>Event</c> (in <paramref name="from"/>) or <c>Feature.Event</c> to its qualified name. An
    /// unknown event is reported with <paramref name="report"/> (given the target feature and a hint: a did-you-mean,
    /// qualified when the name is, or the list of events), an unknown feature with <paramref name="noFeature"/>; a name
    /// into a feature that is not checked returns null silently. With null <paramref name="diags"/> nothing is
    /// reported.</summary>
    static string? ResolveEvent(SymbolTable table, Dictionary<FeatureSymbols, Feature> features, FeatureSymbols from, YScalar node,
        List<Diagnostic>? diags, string code = "", Func<FeatureSymbols, string, string>? report = null, Func<string, string>? noFeature = null)
    {
        var text = node.Value;
        var (target, name) = Split(table, from, text);
        if (target == null)
        {
            if (diags != null && noFeature != null) diags.Add(Diagnostic.Error(node, code, noFeature(text[..text.IndexOf('.')])));
            return null;
        }
        if (!features.TryGetValue(target, out var feature)) return null;
        if (feature.Events.ContainsKey(name)) return $"{target.Qualifier}.{name}";
        if (diags == null || report == null) return null;
        var s = ReferenceRules.Suggest(name, feature.Events.Keys);
        var hint = s != null ? $"; did you mean '{(text.Contains('.') ? target.Qualifier + "." : "")}{s}'?"
            : feature.Events.Count > 0 ? $". Events: {string.Join(", ", feature.Events.Keys)}" : "";
        diags.Add(Diagnostic.Error(node, code, report(target, hint)));
        return null;
    }

    /// <summary>The feature and the unqualified name of <c>Name</c> (in <paramref name="from"/>) or
    /// <c>Feature.Name</c>; the feature is null when the qualifier names no feature.</summary>
    static (FeatureSymbols? Feature, string Name) Split(SymbolTable table, FeatureSymbols from, string text)
    {
        var dot = text.IndexOf('.');
        return dot < 0 ? (from, text) : (table.Find(text[..dot]), text[(dot + 1)..]);
    }

    static string? Kind(YMap contract) => (contract["kind"] as YScalar)?.Value;

    /// <summary>The input entity of a contract of <paramref name="feature"/>, or null when it does not resolve to an
    /// entity of that feature (reported by <see cref="ContractRules"/>, KARU901).</summary>
    static EntitySymbol? Input(FeatureSymbols feature, YMap contract)
    {
        if (contract["input"] is not YScalar input) return null;
        var text = input.Value;
        var dot = text.IndexOf('.');
        if (dot >= 0 && text[..dot] != feature.Qualifier) return null;
        return feature.Entities.GetValueOrDefault(dot >= 0 ? text[(dot + 1)..] : text);
    }
}
