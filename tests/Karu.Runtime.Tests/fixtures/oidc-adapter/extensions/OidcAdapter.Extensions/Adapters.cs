using Karu.Extensions.Sdk;

namespace OidcAdapter.Extensions;

/// <summary>The good adapter: the group g-42 is Manager (the fixture's identity.yaml selects it).</summary>
public sealed class MapGroups : IdentityAdapter
{
    public override IdentityMapping Map(IdentityClaims claims) =>
        new(claims.ValuesOf("groups").Where(g => g == "g-42").Select(_ => "Manager").ToList(),
            displayName: claims.ValuesOf("name").FirstOrDefault() is { } name ? "Mapped " + name : null,
            email: claims.ValuesOf("mail").FirstOrDefault());
}

/// <summary>Returns a declared and an undeclared role (the test's identity.yaml copy selects it).</summary>
public sealed class MapRoot : IdentityAdapter
{
    public override IdentityMapping Map(IdentityClaims claims) => new(["Manager", "Root"]);
}

/// <summary>Throws with a message that quotes a claim value, so a test can prove the log never shows it.</summary>
public sealed class ThrowingMap : IdentityAdapter
{
    public override IdentityMapping Map(IdentityClaims claims) =>
        throw new InvalidOperationException("cannot map " + claims.ValuesOf("groups").FirstOrDefault());
}
