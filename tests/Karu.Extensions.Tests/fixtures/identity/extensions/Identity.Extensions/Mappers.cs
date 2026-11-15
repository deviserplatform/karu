using Karu.Extensions.Sdk;

namespace Identity.Extensions;

/// <summary>The good adapter of the identity fixture: group g-42 is Manager.</summary>
public sealed class MapGroups : IdentityAdapter
{
    public override IdentityMapping Map(IdentityClaims claims) =>
        new(claims.ValuesOf("groups").Where(g => g == "g-42").Select(_ => "Manager").ToList());
}

public abstract class AbstractMapper : IdentityAdapter
{
}

internal sealed class HiddenMapper : IdentityAdapter
{
    public override IdentityMapping Map(IdentityClaims claims) => new([]);
}

public sealed class NoDefaultConstructorMapper : IdentityAdapter
{
    public NoDefaultConstructorMapper(string name) { Name = name; }
    public string Name { get; }
    public override IdentityMapping Map(IdentityClaims claims) => new([]);
}

public sealed class ThrowingMapper : IdentityAdapter
{
    public ThrowingMapper() => throw new InvalidOperationException("The mapper cannot start");
    public override IdentityMapping Map(IdentityClaims claims) => new([]);
}

/// <summary>Not an adapter: named like one but without the base class.</summary>
public sealed class NotAMapper
{
    public IdentityMapping Map(IdentityClaims claims) => new([]);
}

/// <summary>Also in Identity2.Extensions: a claimMapping named SharedMapper is ambiguous.</summary>
public sealed class SharedMapper : IdentityAdapter
{
    public override IdentityMapping Map(IdentityClaims claims) => new([]);
}
