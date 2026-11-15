using Karu.Extensions.Sdk;

namespace Identity2.Extensions;

/// <summary>Also in Identity.Extensions: a claimMapping named SharedMapper is ambiguous.</summary>
public sealed class SharedMapper : IdentityAdapter
{
    public override IdentityMapping Map(IdentityClaims claims) => new([]);
}
