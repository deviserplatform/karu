using Karu.Metamodel.Infra;
using Karu.Model.Yaml;

namespace Karu.Model;

public static partial class MetamodelBuilder
{
    // ---- identity (infra/identity.yaml; the schema has already checked its shape) ----

    /// <summary>The dev users of <c>infra/identity.yaml</c> in file order, or null when the model has no identity file.</summary>
    static IdentityDef? BuildIdentity(LoadedModel loaded)
    {
        if (loaded.Identity?.Root is not YMap root) return null;
        var users = (((root["devIdentity"] as YMap)?["users"] as YSeq)?.Items ?? [])
            .OfType<YMap>()
            .Select(u => new DevUserDef(Text(u["name"]), ((u["roles"] as YSeq)?.Items ?? []).Select(Text).ToArray()))
            .ToArray();
        return new IdentityDef(users, BuildProvider(root["provider"] as YMap));
    }

    /// <summary>The provider, or null when it is absent or invalid (the rules report why; the builder never throws and
    /// never resolves a lookup).</summary>
    static IdentityProviderDef? BuildProvider(YMap? provider)
    {
        if (provider == null) return null;
        var authority = Lookup(provider["authority"], "authority");
        var clientId = Lookup(provider["clientId"], "clientId");
        var clientSecret = Lookup(provider["clientSecret"], "clientSecret");
        if (authority == null || clientId == null || clientSecret == null) return null;
        var scopes = provider["scopes"] is YSeq list
            ? list.Items.Select(OptionalText).OfType<string>().Where(t => t.Length > 0).Distinct(StringComparer.Ordinal).ToArray()
            : IdentityProviderDef.DefaultScopes;
        try
        {
            return new IdentityProviderDef(authority, clientId, clientSecret, scopes,
                OptionalText(provider["rolesClaim"]) ?? IdentityProviderDef.DefaultRolesClaim,
                OptionalText(provider["nameClaim"]) ?? IdentityProviderDef.DefaultNameClaim,
                OptionalText(provider["claimMapping"]));
        }
        catch (ArgumentException) { return null; }
    }

    static SettingRefDef? Lookup(YNode? node, string key)
    {
        if (node is not YMap map || map.Entries.Count != 1) return null;
        try
        {
            return map["setting"] != null && OptionalText(map["setting"]) is { Length: > 0 } setting ? new SettingRefDef(key, SettingSource.Setting, setting)
                : map["secret"] != null && OptionalText(map["secret"]) is { Length: > 0 } secret ? new SettingRefDef(key, SettingSource.Secret, secret)
                : null;
        }
        catch (ArgumentException) { return null; }
    }
}
