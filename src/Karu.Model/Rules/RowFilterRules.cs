using System.Text.RegularExpressions;
using Karu.Model.Diagnostics;
using Karu.Model.Yaml;

namespace Karu.Model.Rules;

/// <summary>The entity side of row filters (add-conditions-audit-row-filter design D4): an entity's
/// <c>rowFilter</c> must name a rowFilter contract of its own feature that filters that entity, and a child entity has
/// none (KARU909). The contract's own shape (KARU901) and the unused warning (KARU908) are in
/// <see cref="ContractRules"/>. The map form <c>{ where, staff }</c> (add-yaml-row-filters design D1) is checked here too:
/// a child entity, a <c>where</c> that is not a valid condition on the entity (paths, values, no <c>{ param }</c>) and a
/// staff role app.yaml does not declare are KARU909. A feature whose application file has YAML or schema errors is skipped.</summary>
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
                if ((f.App["entities"] as YMap)?[entity.Name] is not YMap body || body["rowFilter"] is not { } filter) continue;
                if (filter is YMap map)
                {
                    CheckMap(model, table, f, entity, map, diags);
                    continue;
                }
                if (filter is not YScalar named) continue;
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

    static readonly Regex RoleName = new("^[A-Z][A-Za-z0-9]*$", RegexOptions.CultureInvariant);

    /// <summary>A YAML row filter: not on a child entity; <c>where</c> read like a query's where against the entity, with
    /// every problem it reports (paths, values, <c>{ param }</c>) as KARU909 at the same place; <c>staff</c> roles declared.</summary>
    static void CheckMap(LoadedModel model, SymbolTable table, FeatureSymbols f, EntitySymbol entity, YMap map, List<Diagnostic> diags)
    {
        var at = entity.Body!.KeyOf("rowFilter")!;
        if (f.Children.TryGetValue(entity.Name, out var child))
        {
            diags.Add(Diagnostic.Error(at, Codes.RowFilterTarget,
                $"{entity.Name} is a child entity; its rows are reached through {child.Root} and cannot have a rowFilter."));
            return;
        }
        if (map["where"] is { } where)
        {
            var ctx = $"the rowFilter of {entity.Name}";
            var found = new List<Diagnostic>();
            QueryRules.ReadCondition(where, p => QueryRules.ResolvePath(table, entity, p, ctx, found), ctx, found,
                "a row filter takes no parameters; write a value instead");
            diags.AddRange(found.Select(d => d with { Code = Codes.RowFilterTarget }));
        }
        if (map["staff"] is not YSeq staff) return;
        var declared = (((model.Manifest?.Root as YMap)?["roles"] as YSeq)?.Items ?? []).OfType<YScalar>()
            .Select(s => s.Value).Distinct().ToList();
        foreach (var role in staff.Items.OfType<YScalar>())
        {
            var where2 = $"the staff roles of the rowFilter of '{entity.Name}'";
            if (role.Value == "System")
            {
                diags.Add(Diagnostic.Error(role, Codes.RowFilterTarget,
                    $"System in {where2} is the platform caller, which always sees every record; remove it"));
                continue;
            }
            if (!RoleName.IsMatch(role.Value) || declared.Contains(role.Value)) continue;
            string hint;
            if (declared.Count == 0) hint = $"; app.yaml declares no roles, so add 'roles: [{role.Value}]' to app.yaml";
            else
            {
                var s = ReferenceRules.Suggest(role.Value, declared);
                hint = (s != null ? $"; did you mean '{s}'? " : ". ") + $"Declared roles: {string.Join(", ", declared)}";
            }
            diags.Add(Diagnostic.Error(role, Codes.RowFilterTarget, $"role '{role.Value}' in {where2} is not declared in app.yaml{hint}"));
        }
    }
}
