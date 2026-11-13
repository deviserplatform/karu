using System.Xml;
using Karu.Metamodel.Infra;
using Karu.Model.Diagnostics;
using Karu.Model.Yaml;

namespace Karu.Model.Rules;

/// <summary>KARU708 on <c>infra/connectors.yaml</c> and at the <c>uses</c> items that need it (add-connector-ports
/// design D4), and KARU305 for setting keys. A binding key is a declared, qualified port name; the timeout is an ISO 8601
/// duration from PT1S to PT30S; every used port has a binding (also without the file). A binding file with YAML or
/// schema errors is skipped. The adapter classes (KARU931, KARU932) are checked with the extension projects.</summary>
static class ConnectorBindingRules
{
    const string File = "infra/connectors.yaml";

    public static void Check(LoadedModel model, SymbolTable table, List<Diagnostic> diags)
    {
        var declared = PortRules.Declared(table);
        var bound = new HashSet<string>(StringComparer.Ordinal);
        var checkedFile = true;
        if (model.Connectors is { } file)
        {
            if (CommandRules.HasStructuralErrors(file.Path, diags)) checkedFile = false;
            else if (file.Root is YMap root && root["bindings"] is YMap bindings)
                foreach (var (key, node) in bindings.Entries)
                {
                    bound.Add(key.Value);
                    CheckKey(key, declared, diags);
                    if (node is not YMap binding) continue;
                    if (binding["timeout"] is YScalar timeout) CheckTimeout(timeout, diags);
                    foreach (var (setting, _) in (binding["settings"] as YMap)?.Entries ?? [])
                        NameRules.CheckSettingKey(setting, diags);
                }
        }
        if (!checkedFile) return;
        foreach (var use in UsesRules.All(model, table, diags))
            if (!bound.Contains(use.Port))
                diags.Add(Diagnostic.Error(use.Item, Codes.ConnectorBinding,
                    $"{use.Port} is used by {use.Contract} but not bound in {File}; add bindings: {{ {use.Port}: {{ adapter: <class> }} }}."));
    }

    static void CheckKey(YScalar key, List<string> declared, List<Diagnostic> diags)
    {
        var text = key.Value;
        if (declared.Contains(text)) return;
        string message;
        if (!text.Contains('.'))
        {
            var local = declared.Select(d => d[(d.IndexOf('.') + 1)..]).ToList();
            var name = local.Contains(text) ? text : ReferenceRules.Suggest(text, local);
            var match = name == null ? null : declared.First(d => d.EndsWith("." + name, StringComparison.Ordinal));
            message = "Binding keys are qualified port names, written Feature.Port" + (match != null ? $" (did you mean '{match}'?)." : ".");
        }
        else if (ReferenceRules.Suggest(text, declared) is { } suggestion)
            message = $"No port '{text}' is declared (did you mean '{suggestion}'?).";
        else
            message = $"No port '{text}' is declared; " + (declared.Count == 0 ? "this model declares no ports." : $"declared ports: {string.Join(", ", declared)}.");
        diags.Add(Diagnostic.Error(key, Codes.ConnectorBinding, message));
    }

    static void CheckTimeout(YScalar node, List<Diagnostic> diags)
    {
        TimeSpan? parsed = null;
        try { parsed = XmlConvert.ToTimeSpan(node.Value); }
        catch (Exception e) when (e is FormatException or OverflowException) { }
        if (parsed is { } t && t >= PortBindingDef.MinTimeout && t <= PortBindingDef.MaxTimeout) return;
        diags.Add(Diagnostic.Error(node, Codes.ConnectorBinding,
            $"'{node.Value}' is not a port timeout: write an ISO 8601 duration from PT1S to PT30S; a port call holds the command's transaction."));
    }
}
