using Karu.Model.Diagnostics;
using Karu.Model.Yaml;

namespace Karu.Model.Rules;

/// <summary>The entity side of row filters (add-conditions-audit-row-filter design D4): an entity's
/// <c>rowFilter</c> must name a rowFilter contract of its own feature that filters that entity, and a child entity has
/// none (KARU909). The contract's own shape (KARU901) and the unused warning (KARU908) are in
/// <see cref="ContractRules"/>. A feature whose application file has YAML or schema errors is skipped.</summary>
static class RowFilterRules
{
    public static void Check(LoadedModel model, List<Diagnostic> diags)
    {
        var table = CommandRules.Symbols(model);
        for (var i = 0; i < model.Features.Count; i++)
        {
            var f = table.Features[i];
            if (f.Incomplete || CommandRules.HasStructuralErrors(model.Features[i].App!.Path, diags)) continue;
            var contracts = (f.App!["contracts"] as YMap)?.Entries.ToList() ?? [];
            foreach (var entity in f.Entities.Values)
            {
                if ((f.App["entities"] as YMap)?[entity.Name] is not YMap body || body["rowFilter"] is not YScalar named) continue;
                if (f.Children.TryGetValue(entity.Name, out var child))
                {
                    diags.Add(Diagnostic.Error(named, Codes.RowFilterTarget,
                        $"{entity.Name} is a child entity; its rows are reached through {child.Root} and cannot have a rowFilter."));
                    continue;
                }
                var prefix = $"rowFilter must name a rowFilter contract for {entity.Name} in this feature; ";
                var contract = contracts.FirstOrDefault(c => c.Key.Value == named.Value);
                if (contract.Key == null)
                {
                    var suggestion = ReferenceRules.Suggest(named.Value,
                        contracts.Where(c => (c.Value as YMap)?["kind"] is YScalar { Value: "rowFilter" }).Select(c => c.Key.Value));
                    diags.Add(Diagnostic.Error(named, Codes.RowFilterTarget,
                        $"{prefix}'{named.Value}' names no contract{(suggestion != null ? $" (did you mean '{suggestion}'?)" : "")}."));
                    continue;
                }
                if (contract.Value is not YMap contractBody || contractBody["kind"] is not YScalar kind) continue;   // schema check
                if (kind.Value != "rowFilter")
                {
                    diags.Add(Diagnostic.Error(named, Codes.RowFilterTarget, $"{prefix}'{named.Value}' is {ContractRules.KindText(kind.Value)}."));
                    continue;
                }
                // A missing or foreign entity is KARU901 at the contract.
                if (contractBody["entity"] is YScalar target && ContractRules.LocalName(target.Value, f.Qualifier) is { } local && local != entity.Name && f.Entities.ContainsKey(local))
                    diags.Add(Diagnostic.Error(named, Codes.RowFilterTarget, $"{prefix}'{named.Value}' filters {local}."));
            }
        }
    }
}
