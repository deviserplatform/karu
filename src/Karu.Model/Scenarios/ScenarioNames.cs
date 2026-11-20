using Karu.Model.Rules;
using Karu.Model.Yaml;

namespace Karu.Model.Scenarios;

/// <summary>Declaration-only ADR-0015 lookup. Scenario references never contribute production dependency edges.</summary>
internal static class ScenarioNames
{
    public static (FeatureSymbols Feature, string Name)? Resolve(SymbolTable table, FeatureSymbols from,
        YScalar at, string kind, Func<FeatureSymbols, IEnumerable<string>> candidates, Action<YNode, string> error)
    {
        var text = at.Value;
        var dot = text.IndexOf('.');
        var feature = dot < 0 ? from : table.Find(text[..dot]);
        var name = dot < 0 ? text : text[(dot + 1)..];
        if (feature == null)
        {
            var suggestion = ReferenceRules.Suggest(text[..dot], table.Features.Select(f => f.Qualifier));
            error(at, $"feature '{text[..dot]}' was not found" +
                (suggestion == null ? $"; features: {string.Join(", ", table.Features.Select(f => f.Qualifier))}" : $"; did you mean '{suggestion}.{name}'?"));
            return null;
        }
        var names = candidates(feature).ToArray();
        if (names.Contains(name, StringComparer.Ordinal)) return (feature, name);
        var elsewhere = dot < 0 ? table.Features.FirstOrDefault(f => f != feature && candidates(f).Contains(name, StringComparer.Ordinal)) : null;
        string hint;
        if (elsewhere != null) hint = $"; '{name}' is a {kind} of feature '{elsewhere.Qualifier}', so write '{elsewhere.Qualifier}.{name}'";
        else if (ReferenceRules.Suggest(name, names) is { } suggestion)
            hint = $"; did you mean '{(dot < 0 ? "" : feature.Qualifier + ".")}{suggestion}'?";
        else hint = names.Length == 0 ? "" : $"; {kind}s: {string.Join(", ", names)}";
        error(at, $"{kind} '{text}' was not found in {feature.Qualifier}{hint}");
        return null;
    }
}
