namespace Karu.Extensions.Sdk;

/// <summary>
/// The base class of an identity adapter (identity-provider and extension-sdk specs, design D5). The runtime creates one
/// instance per process, calls <see cref="Map"/> synchronously once per sign-in, and filters the returned roles to the
/// roles the model declares. An exception fails the sign-in. The adapter sees no settings, services, connections or model.
/// </summary>
public abstract class IdentityAdapter
{
    /// <summary>Maps the ID token claims to roles and an optional display name and email.</summary>
    public abstract IdentityMapping Map(IdentityClaims claims);
}

/// <summary>One ID token claim: its type and one value (a claim with several values is several pairs).</summary>
public sealed record IdentityClaim
{
    public IdentityClaim(string type, string value)
    {
        Type = type ?? throw new ArgumentNullException(nameof(type));
        Value = value ?? throw new ArgumentNullException(nameof(value));
    }

    public string Type { get; }
    public string Value { get; }

    public void Deconstruct(out string type, out string value) { type = Type; value = Value; }
}

/// <summary>
/// What the adapter is given: the validated issuer and subject, the ID token claims in token order, and the roles the
/// model declares. The lists are copied read-only; the caller's list cannot change them afterwards.
/// </summary>
public sealed record IdentityClaims
{
    public IdentityClaims(string issuer, string subject, IReadOnlyList<IdentityClaim> claims, IReadOnlyList<string> declaredRoles)
    {
        Issuer = issuer ?? throw new ArgumentNullException(nameof(issuer));
        Subject = subject ?? throw new ArgumentNullException(nameof(subject));
        Claims = Copy(claims, nameof(claims));
        DeclaredRoles = Copy(declaredRoles, nameof(declaredRoles));
    }

    public string Issuer { get; }
    public string Subject { get; }
    public IReadOnlyList<IdentityClaim> Claims { get; }
    public IReadOnlyList<string> DeclaredRoles { get; }

    /// <summary>The values of the claims whose type equals <paramref name="type"/> (ordinal), in token order; empty if none.</summary>
    public IEnumerable<string> ValuesOf(string type)
    {
        ArgumentNullException.ThrowIfNull(type);
        var values = new List<string>();
        foreach (var claim in Claims)
            if (string.Equals(claim.Type, type, StringComparison.Ordinal)) values.Add(claim.Value);
        return values.AsReadOnly();
    }

    internal static IReadOnlyList<T> Copy<T>(IReadOnlyList<T> source, string name) where T : class
    {
        ArgumentNullException.ThrowIfNull(source, name);
        var copy = new T[source.Count];
        for (var i = 0; i < copy.Length; i++)
            copy[i] = source[i] ?? throw new ArgumentException("A list element is null.", name);
        return Array.AsReadOnly(copy);
    }
}

/// <summary>What the adapter returns. Roles are filtered to the declared roles by the runtime; the list is copied read-only.</summary>
public sealed record IdentityMapping
{
    public IdentityMapping(IReadOnlyList<string> roles, string? displayName = null, string? email = null)
    {
        Roles = IdentityClaims.Copy(roles, nameof(roles));
        DisplayName = displayName;
        Email = email;
    }

    public IReadOnlyList<string> Roles { get; }
    public string? DisplayName { get; }
    public string? Email { get; }
}
