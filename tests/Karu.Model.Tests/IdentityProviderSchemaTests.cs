using System.Text.Json;
using Karu.Model.Diagnostics;
using Karu.Model.Schema;
using Karu.Model.Yaml;

namespace Karu.Model.Tests;

/// <summary>The <c>provider</c> of infra/identity.yaml in the schema (add-oidc-sign-in group 1, design D2).</summary>
public class IdentityProviderSchemaTests
{
    const string Valid = """
        provider:
          kind: oidc
          authority: { setting: "Identity:Authority" }
          clientId: { setting: "Identity:ClientId" }
          clientSecret: { secret: KARU_OIDC_CLIENT_SECRET }

        """;

    static IReadOnlyList<Diagnostic> Check(string yaml)
    {
        var diagnostics = new List<Diagnostic>();
        var file = YamlTreeLoader.LoadText(yaml, "infra/identity.yaml", diagnostics);
        diagnostics.AddRange(new SchemaCheck().Validate(file, SchemaCheck.Identity));
        return diagnostics;
    }

    static (int Line, int Col) At(string text, string token)
    {
        var offset = text.IndexOf(token, StringComparison.Ordinal);
        Assert.True(offset >= 0, $"Token {token} not found");
        return (text[..offset].Count(c => c == '\n') + 1, offset - text.LastIndexOf('\n', offset));
    }

    [Fact]
    public void A_provider_with_the_required_keys_is_valid() => Assert.Empty(Check(Valid));

    [Fact]
    public void A_provider_alone_and_a_dev_identity_alone_are_valid_and_an_empty_map_is_the_rules_concern()
    {
        Assert.Empty(Check("devIdentity:\n  users:\n    - { name: a.dev, roles: [A] }\n"));
        Assert.Empty(Check("{}\n"));
    }

    [Fact]
    public void All_optional_keys_are_accepted()
    {
        var yaml = Valid + "  scopes: [openid, profile, email]\n  rolesClaim: groups\n  nameClaim: preferred_username\n  claimMapping: MapGroups\n";
        Assert.Empty(Check(yaml));
    }

    [Fact]
    public void Literal_client_secret_names_the_form_and_never_prints_the_value()
    {
        var yaml = Valid.Replace("{ secret: KARU_OIDC_CLIENT_SECRET }", "s3cr3t");
        var d = Assert.Single(Check(yaml));
        Assert.Equal(Codes.WrongType, d.Code);
        Assert.Equal(At(yaml, "s3cr3t"), (d.Line, d.Col));
        Assert.Contains("'clientSecret'", d.Message);
        Assert.Contains("{ secret: NAME }", d.Message);
        Assert.DoesNotContain("s3cr3t", d.Message);
    }

    [Fact]
    public void Literal_authority_and_client_id_never_print_the_value()
    {
        var yaml = Valid.Replace("""{ setting: "Identity:Authority" }""", "https://login.example/tenant")
            .Replace("""{ setting: "Identity:ClientId" }""", "client-123");
        var found = Check(yaml);
        Assert.Equal(2, found.Count);
        Assert.All(found, d =>
        {
            Assert.Equal(Codes.WrongType, d.Code);
            Assert.Contains("{ setting: Name } or { secret: NAME }", d.Message);
            Assert.DoesNotContain("login.example", d.Message);
            Assert.DoesNotContain("client-123", d.Message);
        });
    }

    [Fact]
    public void Client_secret_from_configuration_names_the_allowed_key()
    {
        var yaml = Valid.Replace("{ secret: KARU_OIDC_CLIENT_SECRET }", """{ setting: "Identity:ClientSecret" }""");
        var found = Check(yaml);
        var d = Assert.Single(found, x => x.Code == Codes.UnknownKey);
        Assert.Equal(At(yaml, "setting: \"Identity:ClientSecret\""), (d.Line, d.Col));
        Assert.Contains("unknown key 'setting'", d.Message);
        Assert.EndsWith("Allowed keys: secret", d.Message);
        Assert.DoesNotContain("Identity:ClientSecret", d.Message);
    }

    [Fact]
    public void Authority_and_client_id_may_be_secrets()
    {
        var yaml = Valid.Replace("""{ setting: "Identity:Authority" }""", "{ secret: OIDC_AUTHORITY }");
        Assert.Empty(Check(yaml));
    }

    [Fact]
    public void An_unsupported_kind_lists_oidc()
    {
        var yaml = Valid.Replace("kind: oidc", "kind: saml");
        var d = Assert.Single(Check(yaml));
        Assert.Equal(Codes.NotAllowedValue, d.Code);
        Assert.Equal(At(yaml, "saml"), (d.Line, d.Col));
        Assert.Equal("'saml' is not allowed as 'kind' in 'provider'. Use one of: oidc", d.Message);
    }

    [Fact]
    public void A_misspelt_provider_key_suggests_the_right_one()
    {
        var yaml = Valid + "  rolesClaims: groups\n";
        var d = Assert.Single(Check(yaml));
        Assert.Equal(Codes.UnknownKey, d.Code);
        Assert.Equal(At(yaml, "rolesClaims"), (d.Line, d.Col));
        Assert.Contains("unknown key 'rolesClaims'", d.Message);
        Assert.Contains("Did you mean 'rolesClaim'?", d.Message);
        Assert.EndsWith("Allowed keys: kind, authority, clientId, clientSecret, scopes, rolesClaim, nameClaim, claimMapping", d.Message);
    }

    [Theory]
    [InlineData("kind")]
    [InlineData("authority")]
    [InlineData("clientId")]
    [InlineData("clientSecret")]
    public void Every_required_key_is_required(string key)
    {
        var lines = Valid.Split('\n').Where(l => !l.TrimStart().StartsWith(key + ":", StringComparison.Ordinal));
        var d = Assert.Single(Check(string.Join('\n', lines)));
        Assert.Equal(Codes.MissingRequired, d.Code);
        Assert.Contains($"missing required key '{key}'", d.Message);
    }

    [Fact]
    public void An_empty_scope_list_is_refused()
    {
        var yaml = Valid + "  scopes: []\n";
        var d = Assert.Single(Check(yaml));
        Assert.Equal(Codes.OutOfRange, d.Code);
        Assert.Equal(At(yaml, "[]"), (d.Line, d.Col));
    }

    [Theory]
    [InlineData("open id")]
    [InlineData("\"a\\\"b\"")]
    public void A_scope_is_an_RFC_6749_scope_token(string scope)
    {
        var yaml = Valid + $"  scopes: [openid, {scope}]\n";
        Assert.Contains(Check(yaml), d => d.Code is Codes.BadPattern or Codes.WrongType or Codes.YamlSyntax);
    }

    [Theory]
    [InlineData("claimMapping", "mapGroups")]
    [InlineData("claimMapping", "Map-Groups")]
    [InlineData("rolesClaim", "role s")]
    [InlineData("nameClaim", "")]
    public void Names_are_patterned(string key, string value)
    {
        var yaml = Valid + $"  {key}: \"{value}\"\n";
        var d = Assert.Single(Check(yaml));
        Assert.Equal(Codes.BadPattern, d.Code);
    }

    [Fact]
    public void A_claim_mapping_in_camelCase_names_the_pattern()
    {
        var yaml = Valid + "  claimMapping: mapGroups\n";
        var d = Assert.Single(Check(yaml));
        Assert.Equal(Codes.BadPattern, d.Code);
        Assert.Equal(At(yaml, "mapGroups"), (d.Line, d.Col));
        Assert.Contains("'mapGroups' does not match the required pattern ^[A-Z][A-Za-z0-9]*$", d.Message);
    }

    [Fact]
    public void Setting_value_is_the_same_definition_as_in_the_connectors_schema()
    {
        static JsonElement Definition(string file, string name) =>
            JsonDocument.Parse(File.ReadAllText(Path.Combine(TestPaths.Schemas, file))).RootElement
                .GetProperty("definitions").GetProperty(name).Clone();
        var identity = Definition("identity.schema.json", "settingValue").GetRawText();
        var connectors = Definition("connectors.schema.json", "settingValue").GetRawText();
        Assert.Equal(Normalize(connectors), Normalize(identity));
    }

    static string Normalize(string json) => JsonSerializer.Serialize(JsonDocument.Parse(json).RootElement);

    [Fact]
    public void The_secret_pattern_of_the_secret_value_matches_the_setting_value()
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(TestPaths.Schemas, "identity.schema.json")));
        var defs = doc.RootElement.GetProperty("definitions");
        Assert.Equal(defs.GetProperty("settingValue").GetProperty("properties").GetProperty("secret").GetProperty("pattern").GetString(),
            defs.GetProperty("secretValue").GetProperty("properties").GetProperty("secret").GetProperty("pattern").GetString());
    }
}
