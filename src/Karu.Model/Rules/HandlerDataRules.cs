using Karu.Model.Diagnostics;
using Karu.Model.Yaml;

namespace Karu.Model.Rules;

static class HandlerDataRules
{
    public static void Check(SymbolTable table, List<Diagnostic> diagnostics)
    {
        foreach (var feature in table.Features.Where(f => !f.Incomplete))
        foreach (var (_, node) in (feature.App?["contracts"] as YMap)?.Entries ?? [])
        {
            if (node is not YMap contract || contract["data"] is not YMap data) continue;
            if ((contract["kind"] as YScalar)?.Value != "commandHandler")
                diagnostics.Add(Diagnostic.Error(contract.KeyOf("data")!, Codes.ContractShape, "Only command handlers declare data capabilities."));
            foreach (var key in new[] { "queries", "creates", "commands" })
            {
                var seen = new HashSet<string>(StringComparer.Ordinal);
                foreach (var item in ((data[key] as YSeq)?.Items ?? []).OfType<YScalar>())
                {
                    var parts = item.Value.Split('.');
                    var target = parts.Length == 1 ? feature : table.Features.FirstOrDefault(f => f.Qualifier == parts[0]);
                    var name = parts[^1];
                    var qualified = $"{target?.Qualifier}.{name}";
                    if (!seen.Add(qualified)) diagnostics.Add(Diagnostic.Error(item, Codes.ContractShape, $"Duplicate data {key} target '{item.Value}'."));
                    var section = key == "creates" ? "entities" : key;
                    var found = (target?.App?[section] as YMap)?[name] as YMap;
                    if (found is null || parts.Length > 2)
                        diagnostics.Add(Diagnostic.Error(item, Codes.ContractShape, $"Unknown data {key} target '{item.Value}'."));
                    else if (key == "queries" && (found["sql"] is not null || found["select"] is not YSeq select || !select.Items.OfType<YScalar>().Any(s => s.Value == "id")))
                        diagnostics.Add(Diagnostic.Error(item, Codes.ContractShape, "A handler data query must be a YAML query selecting id."));
                    else if (key == "creates" && target!.Children.ContainsKey(name))
                        diagnostics.Add(Diagnostic.Error(item, Codes.ContractShape, "Handler data creates must target root entities."));
                    else if (key == "commands" && found["kind"] is not null)
                        diagnostics.Add(Diagnostic.Error(item, Codes.ContractShape, "Handler data commands must be custom commands."));
                }
            }
        }
    }
}
