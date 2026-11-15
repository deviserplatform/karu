using System.Runtime.CompilerServices;
using Karu.Metamodel.Infra;

namespace Karu.Metamodel.Tests;

/// <summary>The provider of the identity and <see cref="Caller.Subject"/> (add-oidc-sign-in group 1, design D3).</summary>
public class IdentityProviderMetamodelTests
{
    static string Here([CallerFilePath] string p = "") => Path.GetDirectoryName(p)!;

    static SettingRefDef Setting(string key) => new(key, SettingSource.Setting, "Identity:" + key);
    static SettingRefDef Secret(string key) => new(key, SettingSource.Secret, "KARU_OIDC_" + key.ToUpperInvariant());

    static IdentityProviderDef Make(SettingRefDef? secret = null, IReadOnlyList<string>? scopes = null, string rolesClaim = "roles",
        string nameClaim = "name", string? mapping = null) =>
        new(Setting("authority"), Setting("clientId"), secret ?? Secret("clientSecret"), scopes ?? ["openid"], rolesClaim, nameClaim, mapping);

    [Fact]
    public void The_defaults_are_constants()
    {
        Assert.Equal(["openid", "profile"], IdentityProviderDef.DefaultScopes);
        Assert.Equal("roles", IdentityProviderDef.DefaultRolesClaim);
        Assert.Equal("name", IdentityProviderDef.DefaultNameClaim);
    }

    [Fact]
    public void A_valid_provider_keeps_what_it_is_given()
    {
        var p = new IdentityProviderDef(Setting("authority"), Secret("clientId"), Secret("clientSecret"), ["openid", "email"], "groups", "nick", "MapGroups");
        Assert.Equal("authority", p.Authority.Key);
        Assert.Equal(SettingSource.Secret, p.ClientId.Source);
        Assert.Equal(["openid", "email"], p.Scopes);
        Assert.Equal(("groups", "nick", "MapGroups"), (p.RolesClaim, p.NameClaim, p.ClaimMapping));
        Assert.Null(Make().ClaimMapping);
    }

    [Fact]
    public void A_client_secret_from_a_setting_is_refused()
    {
        var e = Assert.Throws<ArgumentException>(() => Make(secret: Setting("clientSecret")));
        Assert.Equal("ClientSecret", e.ParamName);
    }

    [Theory]
    [InlineData("", "name", "RolesClaim")]
    [InlineData("roles", "", "NameClaim")]
    public void An_empty_claim_name_is_refused(string roles, string name, string parameter) =>
        Assert.Equal(parameter, Assert.Throws<ArgumentException>(() => Make(rolesClaim: roles, nameClaim: name)).ParamName);

    [Theory]
    [InlineData("profile")]
    [InlineData("OpenID")]
    public void Scopes_without_openid_are_refused(string scope) =>
        Assert.Equal("Scopes", Assert.Throws<ArgumentException>(() => Make(scopes: [scope])).ParamName);

    [Fact]
    public void Scopes_are_not_empty() =>
        Assert.Throws<ArgumentException>(() => Make(scopes: []));

    [Fact]
    public void The_identity_keeps_its_constructor_shape_and_a_null_provider_by_default()
    {
        var users = new[] { new DevUserDef("a.dev", ["A"]) };
        var identity = new IdentityDef(users);
        Assert.Null(identity.Provider);
        Assert.Same(users, identity.DevUsers);
        var parameters = typeof(IdentityDef).GetConstructors().Single().GetParameters();
        Assert.Equal(["DevUsers", "Provider"], parameters.Select(p => p.Name));
        Assert.True(parameters[1].IsOptional);
        var provider = Make();
        Assert.Same(provider, new IdentityDef([], provider).Provider);
    }

    [Fact]
    public void Caller_subject_is_null_by_default()
    {
        Assert.Null(new Caller("a", new HashSet<string>()).Subject);
        Assert.Null(Caller.Unrestricted.Subject);
        Assert.Equal("dev:a", (new Caller("a", new HashSet<string>()) { Subject = "dev:a" }).Subject);
    }

    [Fact]
    public void Caller_subject_does_not_change_an_access_decision()
    {
        var plain = new Caller("a", new HashSet<string> { "Sales" });
        var withSubject = plain with { Subject = "oidc:https://issuer|42" };
        Assert.True(withSubject.HasAnyRole(["Sales"]));
        Assert.False(withSubject.HasAnyRole(["Admin"]));
        Assert.Equal(plain.HasAnyRole(["Sales"]), withSubject.HasAnyRole(["Sales"]));
        // No member of Access reads Subject.
        var accessSource = File.ReadAllText(Path.Combine(Here(), "..", "..", "src", "Karu.Metamodel", "Access.cs"));
        Assert.DoesNotContain(".Subject", accessSource[accessSource.IndexOf("static class Access", StringComparison.Ordinal)..]);
    }
}
