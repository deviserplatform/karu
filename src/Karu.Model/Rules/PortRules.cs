using Karu.Model.Diagnostics;
using Karu.Model.Yaml;

namespace Karu.Model.Rules;

/// <summary>Port declarations (add-connector-ports design D4): port, operation and field names (KARU305, KARU505) and
/// field types (KARU929: string, int, decimal, bool, date, datetime or a value object; an entity, enum, reference or
/// misspelt name is reported, with did-you-mean). A feature whose application file has YAML or schema errors is
/// skipped. The metamodel builder leaves a field with a reported type out of its operation.</summary>
static class PortRules
{
    const string Scalars = "string, int, decimal, bool, date, datetime";
    static readonly string[] ScalarNames = ["string", "int", "decimal", "bool", "date", "datetime"];

    /// <summary>Every port declared in YAML, qualified (<c>Customers.TaxRegistry</c>), in model order. Features whose
    /// application file could not be read have none.</summary>
    internal static List<string> Declared(SymbolTable table)
    {
        var all = new List<string>();
        foreach (var f in table.Features)
            foreach (var (key, _) in (f.App?["ports"] as YMap)?.Entries ?? [])
                all.Add($"{f.Qualifier}.{key.Value}");
        return all;
    }

    public static void Check(LoadedModel model, SymbolTable table, List<Diagnostic> diags)
    {
        for (var i = 0; i < model.Features.Count; i++)
        {
            var f = table.Features[i];
            if (f.Incomplete || f.App?["ports"] is not YMap ports || CommandRules.HasStructuralErrors(model.Features[i].App!.Path, diags)) continue;
            foreach (var (key, node) in ports.Entries)
            {
                NameRules.CheckPort(key, f, diags);
                if (node is not YMap port || port["operations"] is not YMap operations) continue;
                foreach (var (operation, body) in operations.Entries)
                {
                    NameRules.CheckPortOperation(operation, diags);
                    if (body is not YMap map) continue;
                    foreach (var side in new[] { "input", "output" })
                        foreach (var (field, type) in (map[side] as YMap)?.Entries ?? [])
                        {
                            NameRules.CheckPortField(field, diags);
                            if (type is YScalar { Value.Length: > 0 } t) CheckType(table, f, t, diags);
                        }
                }
            }
        }
    }

    static void CheckType(SymbolTable table, FeatureSymbols feature, YScalar node, List<Diagnostic> diags)
    {
        var text = node.Value;
        if (ScalarNames.Contains(text)) return;
        void Error(string message) => diags.Add(Diagnostic.Error(node, Codes.PortDeclaration, message));
        if (text == "enum")
        {
            Error("'enum' is not a port field type; use " + Scalars + " or a value object.");
            return;
        }
        var dot = text.IndexOf('.');
        var target = dot < 0 ? feature : table.Find(text[..dot]);
        var name = dot < 0 ? text : text[(dot + 1)..];
        if (target != null && target.Entities.ContainsKey(name))
        {
            Error($"'{text}' is an entity; port fields take scalar types and value objects only (ADR-0026).");
            return;
        }
        if (dot < 0)
        {
            if (feature.ValueObjects.ContainsKey(name)) return;
            // A value object of another feature gets the resolver's "write Feature.Name" hint.
            if (!table.Features.Any(x => x != feature && x.ValueObjects.ContainsKey(name)))
            {
                var suggestion = ReferenceRules.Suggest(text, ScalarNames.Concat(feature.ValueObjects.Keys));
                Error($"'{text}' is not a port field type" + (suggestion != null ? $" (did you mean '{suggestion}'?)" : "")
                    + "; use " + Scalars + " or a value object.");
                return;
            }
        }
        // Qualified value objects, and the other-feature hint: the value-object resolver's wording (KARU315), reported as KARU929.
        var found = new List<Diagnostic>();
        if (ValueObjectRules.Resolve(table, feature, node, found) == null)
            foreach (var d in found) Error(d.Message);
    }
}
