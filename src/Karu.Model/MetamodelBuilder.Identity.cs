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
        return new IdentityDef(users);
    }
}
