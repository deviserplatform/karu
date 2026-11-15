namespace Karu.Metamodel.Infra;

/// <summary>The identity of a model, built from <c>infra/identity.yaml</c>. Part of the infrastructure model and kept
/// apart from <see cref="AppModel"/> like the UI overrides: the application model never references it.</summary>
/// <param name="DevUsers">The development users of <c>devIdentity</c>, in file order; empty without it.</param>
/// <param name="Provider">The OpenID Connect provider of <c>provider</c>, or null without it.</param>
public sealed record IdentityDef(IReadOnlyList<DevUserDef> DevUsers, IdentityProviderDef? Provider = null)
{
    /// <summary>The dev user with this name, or null.</summary>
    public DevUserDef? FindDevUser(string name) => DevUsers.FirstOrDefault(u => u.Name == name);
}

/// <summary>A development user that a developer can pick in Development.</summary>
/// <param name="Name">User name, e.g. sales.dev.</param>
/// <param name="Roles">Roles of the user, in file order.</param>
public sealed record DevUserDef(string Name, IReadOnlyList<string> Roles);

/// <summary>The OpenID Connect provider of <c>infra/identity.yaml</c>. Holds lookups, never values: the runtime resolves
/// <see cref="Authority"/>, <see cref="ClientId"/> and <see cref="ClientSecret"/> at startup.</summary>
public sealed record IdentityProviderDef
{
    /// <summary>Scopes requested when <c>scopes</c> is not declared.</summary>
    public static readonly IReadOnlyList<string> DefaultScopes = ["openid", "profile"];
    /// <summary>The ID token claim read for roles when <c>rolesClaim</c> is not declared.</summary>
    public const string DefaultRolesClaim = "roles";
    /// <summary>The ID token claim read for the display name when <c>nameClaim</c> is not declared.</summary>
    public const string DefaultNameClaim = "name";

    /// <param name="Authority">Lookup of the issuer URL (key <c>authority</c>).</param>
    /// <param name="ClientId">Lookup of the client id (key <c>clientId</c>).</param>
    /// <param name="ClientSecret">Lookup of the client secret (key <c>clientSecret</c>); always a secret, never a setting.</param>
    /// <param name="Scopes">Requested scopes, including <c>openid</c>.</param>
    /// <param name="RolesClaim">Name of the ID token claim that holds the roles.</param>
    /// <param name="NameClaim">Name of the ID token claim that holds the display name.</param>
    /// <param name="ClaimMapping">Class name of the identity adapter, or null.</param>
    public IdentityProviderDef(SettingRefDef Authority, SettingRefDef ClientId, SettingRefDef ClientSecret,
        IReadOnlyList<string> Scopes, string RolesClaim, string NameClaim, string? ClaimMapping)
    {
        ArgumentNullException.ThrowIfNull(Authority);
        ArgumentNullException.ThrowIfNull(ClientId);
        ArgumentNullException.ThrowIfNull(ClientSecret);
        ArgumentNullException.ThrowIfNull(Scopes);
        if (string.IsNullOrEmpty(RolesClaim)) throw new ArgumentException("The roles claim needs a name", nameof(RolesClaim));
        if (string.IsNullOrEmpty(NameClaim)) throw new ArgumentException("The name claim needs a name", nameof(NameClaim));
        if (ClientSecret.Source != SettingSource.Secret)
            throw new ArgumentException("The client secret is looked up as a secret (an environment variable), not as a setting", nameof(ClientSecret));
        if (!Scopes.Contains("openid", StringComparer.Ordinal))
            throw new ArgumentException("The scopes include openid", nameof(Scopes));
        this.Authority = Authority; this.ClientId = ClientId; this.ClientSecret = ClientSecret;
        this.Scopes = Scopes; this.RolesClaim = RolesClaim; this.NameClaim = NameClaim; this.ClaimMapping = ClaimMapping;
    }

    public SettingRefDef Authority { get; }
    public SettingRefDef ClientId { get; }
    public SettingRefDef ClientSecret { get; }
    public IReadOnlyList<string> Scopes { get; }
    public string RolesClaim { get; }
    public string NameClaim { get; }
    public string? ClaimMapping { get; }
}
