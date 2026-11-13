using Karu.Model.Diagnostics;
using Karu.Model.Yaml;

namespace Karu.Model.Rules;

/// <summary>The <c>uses</c> list of contracts (add-connector-ports design D4, KARU930): only command handlers use ports
/// (ADR-0028 for event handlers), each item names a declared port of the own feature (<c>Port</c>) or another
/// (<c>Feature.Port</c>) and appears once. A feature whose application file has YAML or schema errors is skipped.</summary>
static class UsesRules
{
    /// <summary>A resolved <c>uses</c> item of a command handler.</summary>
    internal readonly record struct Use(string Contract, YScalar Item, string Port);

    public static void Check(LoadedModel model, SymbolTable table, List<Diagnostic> diags)
    {
        var declared = PortRules.Declared(table);
        for (var i = 0; i < model.Features.Count; i++)
        {
            var f = table.Features[i];
            if (f.Incomplete || CommandRules.HasStructuralErrors(model.Features[i].App!.Path, diags)) continue;
            foreach (var (_, node) in (f.App!["contracts"] as YMap)?.Entries ?? [])
            {
                if (node is not YMap contract || contract.KeyOf("uses") is not { } usesKey) continue;
                var kind = (contract["kind"] as YScalar)?.Value;
                if (kind == "eventHandler")
                    diags.Add(Diagnostic.Error(usesKey, Codes.UsesTarget,
                        "Event handlers run inside the command's transaction and make no outside calls (ADR-0028); send outside effects through a notification, or a command whose handler uses the port."));
                else if (kind != "commandHandler")
                    diags.Add(Diagnostic.Error(usesKey, Codes.UsesTarget, $"Only command handlers use ports; {ContractRules.KindText(kind)} does not."));
                else
                    foreach (var _ in Resolve(f, "", contract, declared, diags)) { }
            }
        }
    }

    /// <summary>The valid, resolved <c>uses</c> items of every command handler of the checked features, in file order
    /// (no diagnostics).</summary>
    internal static List<Use> All(LoadedModel model, SymbolTable table, List<Diagnostic> diags)
    {
        var declared = PortRules.Declared(table);
        var all = new List<Use>();
        for (var i = 0; i < model.Features.Count; i++)
        {
            var f = table.Features[i];
            if (f.Incomplete || CommandRules.HasStructuralErrors(model.Features[i].App!.Path, diags)) continue;
            foreach (var (key, node) in (f.App!["contracts"] as YMap)?.Entries ?? [])
                if (node is YMap contract && (contract["kind"] as YScalar)?.Value == "commandHandler")
                    all.AddRange(Resolve(f, $"{f.Qualifier}.{key.Value}", contract, declared, null));
        }
        return all;
    }

    static IEnumerable<Use> Resolve(FeatureSymbols feature, string contractName, YMap contract, List<string> declared, List<Diagnostic>? diags)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in (contract["uses"] as YSeq)?.Items.OfType<YScalar>() ?? [])
        {
            var text = item.Value;
            var qualified = text.Contains('.') ? text : $"{feature.Qualifier}.{text}";
            if (!seen.Add(qualified))
            {
                diags?.Add(Diagnostic.Error(item, Codes.UsesTarget, $"{qualified} is listed twice."));
                continue;
            }
            if (declared.Contains(qualified)) { yield return new Use(contractName, item, qualified); continue; }
            diags?.Add(Diagnostic.Error(item, Codes.UsesTarget, Unknown(feature, text, qualified, declared)));
        }
    }

    static string Unknown(FeatureSymbols feature, string text, string qualified, List<string> declared)
    {
        if (!text.Contains('.'))
        {
            var elsewhere = declared.FirstOrDefault(d => d.EndsWith("." + text, StringComparison.Ordinal));
            if (elsewhere != null)
                return $"No port '{qualified}' exists; did you mean '{elsewhere}'? A port of another feature is written Feature.Port.";
            var own = ReferenceRules.Suggest(text, declared.Where(d => d.StartsWith(feature.Qualifier + ".", StringComparison.Ordinal))
                .Select(d => d[(feature.Qualifier.Length + 1)..]));
            if (own != null) return $"No port '{qualified}' exists (did you mean '{own}'?).";
        }
        else if (ReferenceRules.Suggest(text, declared) is { } qualifiedSuggestion)
            return $"No port '{qualified}' exists (did you mean '{qualifiedSuggestion}'?).";
        return $"No port '{qualified}' exists; " + (declared.Count == 0 ? "this model declares no ports." : $"declared ports: {string.Join(", ", declared)}.");
    }
}
