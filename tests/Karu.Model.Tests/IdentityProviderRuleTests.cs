using Karu.Metamodel.Infra;
using Karu.Model.Diagnostics;

namespace Karu.Model.Tests;

/// <summary>Provider rules and loading (add-oidc-sign-in group 1): KARU712 on scopes, KARU706 for a file with neither key,
/// and building the provider. The identity-provider-* and identity-empty fixtures' expected.txt pin the exact positions.</summary>
public class IdentityProviderRuleTests
{
    const string IdentityFile = "infra/identity.yaml";
    const string Lookups = """
        provider:
          kind: oidc
          authority: { setting: "Identity:Authority" }
          clientId: { setting: "Identity:ClientId" }
          clientSecret: { secret: KARU_OIDC_CLIENT_SECRET }

        """;

    static string Fixture(string name) => Path.Combine(TestPaths.Fixtures, name);

    /// <summary>A temporary copy of identity-provider-valid whose identity file is <paramref name="identity"/>.</summary>
    sealed class TempModel : IDisposable
    {
        public string Dir { get; } = Path.Combine(Path.GetTempPath(), "karu-identity-provider-" + Guid.NewGuid().ToString("N"));

        public TempModel(string identity, bool withRoles = true)
        {
            var from = Fixture("identity-provider-valid");
            foreach (var file in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
            {
                var rel = Path.GetRelativePath(from, file);
                if (rel is "expected.txt") continue;
                var to = Path.Combine(Dir, rel);
                Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                File.Copy(file, to);
            }
            File.WriteAllText(Path.Combine(Dir, IdentityFile), identity);
            if (!withRoles)
                File.WriteAllText(Path.Combine(Dir, "app.yaml"), "schemaVersion: 1\nname: backoffice\nlabel: Back office\nfeatures: [catalogue]\n");
        }

        public void Dispose() => Directory.Delete(Dir, recursive: true);
    }

    [Fact]
    public void Scopes_without_openid_is_KARU712_at_scopes()
    {
        var d = Assert.Single(ModelLoader.Load(Fixture("identity-provider-scopes")).Diagnostics, x => x.Message.StartsWith("scopes"));
        Assert.Equal(Codes.IdentityProvider, d.Code);
        Assert.Equal(Severity.Error, d.Severity);
        Assert.Equal(IdentityFile, d.File);
        Assert.Equal((6, 3), (d.Line, d.Col));
        Assert.Equal("scopes must include openid; add openid to the list.", d.Message);
    }

    [Fact]
    public void A_repeated_scope_is_KARU712_at_the_second_occurrence()
    {
        var d = Assert.Single(ModelLoader.Load(Fixture("identity-provider-scopes")).Diagnostics, x => x.Message.StartsWith("Scope"));
        Assert.Equal(Codes.IdentityProvider, d.Code);
        Assert.Equal((6, 28), (d.Line, d.Col));
        Assert.Equal("Scope 'email' is listed twice.", d.Message);
    }

    [Fact]
    public void Only_a_repeated_scope_with_openid_reports_only_the_repeat()
    {
        using var temp = new TempModel(Lookups + "  scopes: [openid, email, email]\n");
        var d = Assert.Single(ModelLoader.Load(temp.Dir).Diagnostics);
        Assert.Equal(Codes.IdentityProvider, d.Code);
        Assert.Equal((6, 27), (d.Line, d.Col));
    }

    [Fact]
    public void An_identity_file_with_neither_key_is_KARU706_at_the_file()
    {
        var d = Assert.Single(ModelLoader.Load(Fixture("identity-empty")).Diagnostics);
        Assert.Equal(Codes.IdentityMissing, d.Code);
        Assert.Equal(IdentityFile, d.File);
        Assert.Equal((1, 1), (d.Line, d.Col));
        Assert.Equal("infra/identity.yaml declares neither devIdentity nor provider; declare at least one.", d.Message);
    }

    [Fact]
    public void Roles_without_an_identity_file_still_say_the_file_is_missing()
    {
        using var temp = new TempModel(Lookups);
        File.Delete(Path.Combine(temp.Dir, IdentityFile));
        var d = Assert.Single(ModelLoader.Load(temp.Dir).Diagnostics);
        Assert.Equal(Codes.IdentityMissing, d.Code);
        Assert.StartsWith("app.yaml declares roles, so the model needs infra/identity.yaml", d.Message);
    }

    [Fact]
    public void Provider_loads_with_defaults()
    {
        using var temp = new TempModel(Lookups);
        var built = MetamodelBuilder.Build(temp.Dir);
        Assert.Empty(built.Diagnostics);
        var provider = Assert.IsType<IdentityProviderDef>(built.Identity!.Provider);
        Assert.Equal(["openid", "profile"], provider.Scopes);
        Assert.Equal("roles", provider.RolesClaim);
        Assert.Equal("name", provider.NameClaim);
        Assert.Null(provider.ClaimMapping);
        Assert.Equal(new SettingRefDef("authority", SettingSource.Setting, "Identity:Authority"), provider.Authority);
        Assert.Equal(new SettingRefDef("clientId", SettingSource.Setting, "Identity:ClientId"), provider.ClientId);
        Assert.Equal(new SettingRefDef("clientSecret", SettingSource.Secret, "KARU_OIDC_CLIENT_SECRET"), provider.ClientSecret);
    }

    [Fact]
    public void Declared_scopes_claims_and_mapping_are_built()
    {
        using var temp = new TempModel(Lookups.Replace("{ setting: \"Identity:ClientId\" }", "{ secret: OIDC_CLIENT_ID }")
            + "  scopes: [openid, email]\n  rolesClaim: groups\n  nameClaim: preferred_username\n  claimMapping: MapGroups\n");
        var provider = MetamodelBuilder.Build(temp.Dir).Identity!.Provider!;
        Assert.Equal(["openid", "email"], provider.Scopes);
        Assert.Equal("groups", provider.RolesClaim);
        Assert.Equal("preferred_username", provider.NameClaim);
        Assert.Equal("MapGroups", provider.ClaimMapping);
        Assert.Equal(new SettingRefDef("clientId", SettingSource.Secret, "OIDC_CLIENT_ID"), provider.ClientId);
    }

    [Fact]
    public void Provider_only_builds_no_dev_users_and_the_claim_mapping()
    {
        var built = MetamodelBuilder.Build(Fixture("identity-provider-valid"));
        Assert.Empty(built.Diagnostics);
        Assert.Empty(built.Identity!.DevUsers);
        Assert.Equal("MapGroups", built.Identity.Provider!.ClaimMapping);
    }

    [Fact]
    public void A_model_with_only_dev_identity_builds_no_provider()
    {
        var built = MetamodelBuilder.Build(Fixture("identity-pilot"));
        Assert.Empty(built.Diagnostics);
        Assert.Null(built.Identity!.Provider);
        Assert.Equal(6, built.Identity.DevUsers.Count);
    }

    [Fact]
    public void Both_identities_build_both()
    {
        using var temp = new TempModel(Lookups + File.ReadAllText(Path.Combine(Fixture("identity-pilot"), IdentityFile)));
        var built = MetamodelBuilder.Build(temp.Dir);
        Assert.Empty(built.Diagnostics);
        Assert.Equal(6, built.Identity!.DevUsers.Count);
        Assert.NotNull(built.Identity.Provider);
    }

    [Fact]
    public void A_provider_with_rule_errors_builds_no_identity_and_does_not_throw()
    {
        var built = MetamodelBuilder.Build(Fixture("identity-provider-scopes"));
        Assert.True(built.HasErrors);
        Assert.Null(built.Identity);
    }

    [Fact]
    public void The_sample_builds_with_the_provider_beside_the_dev_users()
    {
        var sample = Path.GetFullPath(Path.Combine(TestPaths.Fixtures, "..", "..", "..", "samples", "backoffice"));
        var built = MetamodelBuilder.Build(sample);
        Assert.Empty(built.Diagnostics);
        var provider = Assert.IsType<IdentityProviderDef>(built.Identity!.Provider);
        Assert.Equal(7, built.Identity.DevUsers.Count);
        Assert.Equal(new SettingRefDef("authority", SettingSource.Setting, "Identity:Authority"), provider.Authority);
        Assert.Equal(new SettingRefDef("clientId", SettingSource.Setting, "Identity:ClientId"), provider.ClientId);
        Assert.Equal(new SettingRefDef("clientSecret", SettingSource.Secret, "KARU_OIDC_CLIENT_SECRET"), provider.ClientSecret);
        Assert.Equal(["openid", "profile"], provider.Scopes);
        Assert.Null(provider.ClaimMapping);
    }

    [Fact]
    public void Positions_of_the_provider_keys_are_reachable_from_the_loaded_model()
    {
        var loaded = ModelLoader.Load(Fixture("identity-provider-valid"));
        var secret = IdentityPositions.ProviderLookupAt(loaded, "clientSecret", Codes.SettingMissing, "x");
        Assert.Equal((IdentityFile, 5, 27), (secret.File, secret.Line, secret.Col));
        var authority = IdentityPositions.ProviderLookupAt(loaded, "authority", Codes.SettingMissing, "x");
        Assert.Equal((3, 25), (authority.Line, authority.Col));
        var mapping = Assert.IsType<Yaml.YScalar>(IdentityPositions.ProviderValue(loaded, "claimMapping"));
        Assert.Equal((6, 17), (mapping.Line, mapping.Col));
        var missing = IdentityPositions.ProviderLookupAt(loaded, "nothing", Codes.SettingMissing, "x");
        Assert.Equal((1, 1), (missing.Line, missing.Col));
    }
}
