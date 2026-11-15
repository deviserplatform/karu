using Karu.Model.Diagnostics;
using Karu.Model.Yaml;

namespace Karu.Model.Rules;

/// <summary>Rules for <c>infra/identity.yaml</c> that JSON Schema cannot express: a file that declares neither
/// <c>devIdentity</c> nor <c>provider</c> (KARU706), and the <c>scopes</c> of the provider (KARU712). Like the other rules
/// they skip a file the schema check has already refused. The adapter class named by <c>claimMapping</c> (KARU934) is
/// checked when the extension projects are loaded, not here.</summary>
public static class IdentityRules
{
    public static void Check(LoadedModel model, List<Diagnostic> diags)
    {
        if (model.Identity is not { Root: YMap root } file) return;
        if (diags.Any(d => d.File == file.Path && d.Severity == Severity.Error)) return;
        if (root["devIdentity"] == null && root["provider"] == null)
        {
            diags.Add(Diagnostic.FileError(file.Path, Codes.IdentityMissing,
                "infra/identity.yaml declares neither devIdentity nor provider; declare at least one."));
            return;
        }
        if (root["provider"] is YMap provider) CheckScopes(provider, diags);
    }

    static void CheckScopes(YMap provider, List<Diagnostic> diags)
    {
        if (provider["scopes"] is not YSeq scopes) return;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in scopes.Items.OfType<YScalar>())
            if (!seen.Add(item.Value))
                diags.Add(Diagnostic.Error(item, Codes.IdentityProvider, $"Scope '{item.Value}' is listed twice."));
        if (!seen.Contains("openid") && provider.KeyOf("scopes") is { } key)
            diags.Add(Diagnostic.Error(key, Codes.IdentityProvider, "scopes must include openid; add openid to the list."));
    }
}
