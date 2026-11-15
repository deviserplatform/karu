using Karu.Model.Diagnostics;
using Karu.Model.Yaml;

namespace Karu.Model;

/// <summary>Where the keys of the <c>provider</c> in <c>infra/identity.yaml</c> are, for startup diagnostics (KARU709) that
/// name a lookup that has no value.</summary>
public static class IdentityPositions
{
    public const string File = "infra/identity.yaml";

    /// <summary>An error at the <c>setting</c>/<c>secret</c> value of the provider's <paramref name="key"/> (authority,
    /// clientId or clientSecret); the file at 1:1 when not found.</summary>
    public static Diagnostic ProviderLookupAt(LoadedModel model, string key, string code, string message)
    {
        var file = model.Identity?.Path ?? File;
        var reference = ((model.Identity?.Root as YMap)?["provider"] as YMap)?[key] as YMap;
        var node = reference?.Entries.FirstOrDefault(e => e.Key.Value is "setting" or "secret").Value;
        return node == null ? Diagnostic.FileError(file, code, message) : Diagnostic.Error(node, code, message);
    }

    /// <summary>The value node of a provider key (for example <c>claimMapping</c>), or null when absent; an error placed at it
    /// is reported at the value.</summary>
    public static YNode? ProviderValue(LoadedModel model, string key) =>
        ((model.Identity?.Root as YMap)?["provider"] as YMap)?[key];
}
