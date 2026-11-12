using Karu.Metamodel.Infra;
using Karu.Model.Diagnostics;
using Karu.Model.Yaml;

namespace Karu.Model.Rules;

/// <summary>KARU707 on <c>infra/notifications.yaml</c> (add-notifications design D4): default channels must be declared
/// and listed once, exactly one channel binds <c>InAppChannel</c>, and it is a default. The file's shape is the schema's;
/// a file with YAML or schema errors is skipped. The adapter classes (KARU928) are checked with the extension projects.</summary>
static class NotificationBindingRules
{
    public static void Check(LoadedModel model, List<Diagnostic> diags)
    {
        if (model.Notifications is not { Root: YMap root } file || CommandRules.HasStructuralErrors(file.Path, diags)) return;
        if (root["channels"] is not YMap channels || root["defaults"] is not YMap defaults) return;

        var declared = channels.Entries.Select(e => e.Key.Value).ToList();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var defaultsKey = defaults.KeyOf("channels");
        foreach (var item in (defaults["channels"] as YSeq)?.Items.OfType<YScalar>() ?? [])
        {
            if (!declared.Contains(item.Value))
                diags.Add(Diagnostic.Error(item, Codes.NotificationBinding,
                    $"Default channel '{item.Value}' is not declared; declared channels: {string.Join(", ", declared)}."));
            else if (!seen.Add(item.Value))
                diags.Add(Diagnostic.Error(item, Codes.NotificationBinding, $"Default channel '{item.Value}' is listed twice."));
        }

        var inApp = channels.Entries
            .Where(e => e.Value is YMap m && (m["adapter"] as YScalar)?.Value == NotificationBindingDef.InAppAdapter)
            .Select(e => e.Key).ToList();
        if (inApp.Count == 0)
            diags.Add(Diagnostic.Error((YNode?)root.KeyOf("channels") ?? channels, Codes.NotificationBinding,
                $"No channel uses {NotificationBindingDef.InAppAdapter}; declare inApp: {{ adapter: {NotificationBindingDef.InAppAdapter} }}."));
        else if (inApp.Count > 1)
        {
            var names = inApp.Select(k => $"'{k.Value}'").Order(StringComparer.Ordinal).ToList();
            var list = names.Count == 2 ? $"{names[0]} and {names[1]} both do"
                : $"{string.Join(", ", names[..^1])} and {names[^1]} all do";
            diags.Add(Diagnostic.Error(inApp[1], Codes.NotificationBinding,
                $"Only one channel may use {NotificationBindingDef.InAppAdapter}; {list}."));
        }
        else if (!seen.Contains(inApp[0].Value))
            diags.Add(Diagnostic.Error((YNode?)defaultsKey ?? defaults, Codes.NotificationBinding,
                $"The in-app channel '{inApp[0].Value}' must be a default channel."));
    }
}
