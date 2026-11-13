using Karu.Model.Diagnostics;
using Karu.Model.Yaml;

namespace Karu.Model;

/// <summary>Source positions in <c>infra/connectors.yaml</c> for diagnostics raised at startup (KARU709, design D5).</summary>
public static class ConnectorPositions
{
    public const string File = "infra/connectors.yaml";

    /// <summary>An error at the <c>setting</c>/<c>secret</c> value of <c>bindings.&lt;port&gt;.settings.&lt;key&gt;</c>; the file at 1:1 when not found.</summary>
    public static Diagnostic SettingAt(LoadedModel model, string port, string key, string code, string message)
    {
        var file = model.Connectors?.Path ?? File;
        var binding = ((model.Connectors?.Root as YMap)?["bindings"] as YMap)?[port] as YMap;
        var reference = (binding?["settings"] as YMap)?[key] as YMap;
        var node = reference?.Entries.FirstOrDefault(e => e.Key.Value is "setting" or "secret").Value;
        return node == null ? Diagnostic.FileError(file, code, message) : Diagnostic.Error(node, code, message);
    }
}
