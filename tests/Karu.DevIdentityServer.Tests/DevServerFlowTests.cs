using System.Net;
using System.Text.Json;
using System.Web;

namespace Karu.DevIdentityServer.Tests;

/// <summary>Spec dev-identity-server: discovery, the sign-in page, the code flow and the tokens (design D11), over samples/backoffice (read only).</summary>
public sealed class DevServerFlowTests : IClassFixture<ServerFixture>
{
    private readonly ServerFixture s;
    public DevServerFlowTests(ServerFixture fixture) => s = fixture;

    [Fact]
    public async Task Discovery_document_names_issuer_endpoints_code_only_S256_only_and_a_signing_key()
    {
        var doc = await s.JsonAsync("/.well-known/openid-configuration");
        Assert.Equal(s.BaseUrl + "/", doc.GetProperty("issuer").GetString()!.TrimEnd('/') + "/");
        Assert.Equal(s.BaseUrl + "/connect/authorize", doc.GetProperty("authorization_endpoint").GetString());
        Assert.Equal(s.BaseUrl + "/connect/token", doc.GetProperty("token_endpoint").GetString());
        Assert.Equal(["code"], doc.GetProperty("response_types_supported").EnumerateArray().Select(e => e.GetString()!).ToArray());
        Assert.Equal(["authorization_code"], doc.GetProperty("grant_types_supported").EnumerateArray().Select(e => e.GetString()!).ToArray());
        Assert.Equal(["S256"], doc.GetProperty("code_challenge_methods_supported").EnumerateArray().Select(e => e.GetString()!).ToArray());
        var jwks = await s.JsonAsync(new Uri(doc.GetProperty("jwks_uri").GetString()!).AbsolutePath);
        var key = Assert.Single(jwks.GetProperty("keys").EnumerateArray());
        Assert.Equal("RSA", key.GetProperty("kty").GetString());
        Assert.False(string.IsNullOrEmpty(key.GetProperty("n").GetString()));
    }

    [Fact]
    public async Task Users_listed_in_file_order_with_roles_and_no_password_field()
    {
        using var response = await s.Authorize(s.AuthorizationRequest());
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.StartsWith("text/html", response.Content.Headers.ContentType!.MediaType);
        var html = await response.Content.ReadAsStringAsync();
        var names = System.Text.RegularExpressions.Regex.Matches(html, "<button type=\"submit\" name=\"karu_user\" value=\"([^\"]*)\">")
            .Select(m => m.Groups[1].Value).ToArray();
        Assert.Equal(["sales.dev", "warehouse.dev", "support.dev", "manager.dev", "finance.dev", "admin.dev", "owner.dev"], names);
        Assert.Contains("<span class=\"roles\">Manager, Sales</span>", html);
        Assert.DoesNotContain("password", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("type=\"password\"", html);
        // the authorization parameters travel as hidden fields
        Assert.Contains("<input type=\"hidden\" name=\"client_id\" value=\"karu-dev\">", html);
        Assert.Contains("name=\"code_challenge\"", html);
        Assert.DoesNotContain("name=\"karu_user\" value=\"\"", html);
    }

    [Fact]
    public async Task Unknown_user_posted_shows_the_page_again_and_issues_no_code()
    {
        using var response = await s.PostAuthorize(s.AuthorizationRequest(), "boss.dev");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = await response.Content.ReadAsStringAsync();
        Assert.Contains("boss.dev is not a development user.", html);
        Assert.Contains("value=\"sales.dev\"", html);
        Assert.Null(response.Headers.Location);
    }

    [Fact]
    public async Task Manager_signs_in_and_the_id_token_carries_sub_name_roles_and_a_signature_the_jwks_key_verifies()
    {
        var pkce = TestPkce.Create();
        var code = await s.CodeFor("manager.dev", pkce);
        using var response = await s.Token(code, pkce.Verifier);
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, body);
        var tokens = JsonDocument.Parse(body).RootElement;
        var jwt = TestJwt.Read(tokens.GetProperty("id_token").GetString()!);
        Assert.Equal("manager.dev", jwt.Payload.GetProperty("sub").GetString());
        Assert.Equal("manager.dev", jwt.Payload.GetProperty("name").GetString());
        Assert.Equal(["Manager", "Sales"], jwt.Strings("roles"));
        Assert.Equal("karu-dev", jwt.Strings("aud").Single());
        Assert.Equal("n-1", jwt.Payload.GetProperty("nonce").GetString());
        var issuer = jwt.Payload.GetProperty("iss").GetString()!;
        Assert.Equal(s.BaseUrl, issuer.TrimEnd('/'));
        var doc = await s.JsonAsync("/.well-known/openid-configuration");
        Assert.Equal(issuer, doc.GetProperty("issuer").GetString());
        var jwks = await s.JsonAsync(new Uri(doc.GetProperty("jwks_uri").GetString()!).AbsolutePath);
        Assert.True(jwt.VerifiesWith(jwks));
        // a tampered payload does not verify
        var parts = tokens.GetProperty("id_token").GetString()!.Split('.');
        var forged = TestJwt.Read(parts[0] + "." + TestPkce.Base64Url(System.Text.Encoding.UTF8.GetBytes("""{"sub":"owner.dev"}""")) + "." + parts[2]);
        Assert.False(forged.VerifiesWith(jwks));
        // the access token is a signed JWT with the same roles
        var access = TestJwt.Read(tokens.GetProperty("access_token").GetString()!);
        Assert.Equal(["Manager", "Sales"], access.Strings("roles"));
        Assert.True(access.VerifiesWith(jwks));
    }

    [Fact]
    public async Task A_user_with_one_role_gets_that_role_in_the_roles_claim()
    {
        var pkce = TestPkce.Create();
        var code = await s.CodeFor("sales.dev", pkce);
        using var response = await s.Token(code, pkce.Verifier);
        var jwt = TestJwt.Read(JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.GetProperty("id_token").GetString()!);
        Assert.Equal(["Sales"], jwt.Strings("roles"));
        Assert.Equal("sales.dev", jwt.Payload.GetProperty("sub").GetString());
    }

    [Fact]
    public async Task Redirect_carries_the_state_of_the_request()
    {
        using var response = await s.PostAuthorize(s.AuthorizationRequest(null, ("state", "abc 123")), "owner.dev");
        Assert.Equal("abc 123", HttpUtility.ParseQueryString(response.Headers.Location!.Query)["state"]);
    }

    [Fact]
    public async Task Wrong_code_verifier_answers_invalid_grant()
    {
        var pkce = TestPkce.Create();
        var code = await s.CodeFor("manager.dev", pkce);
        using var response = await s.Token(code, TestPkce.Create().Verifier);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("invalid_grant", JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.GetProperty("error").GetString());
    }

    [Fact]
    public async Task Wrong_client_secret_answers_invalid_client()
    {
        var pkce = TestPkce.Create();
        var code = await s.CodeFor("manager.dev", pkce);
        using var response = await s.Token(code, pkce.Verifier, secret: "sk-test-999");
        Assert.Equal("invalid_client", JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.GetProperty("error").GetString());
        Assert.False(response.IsSuccessStatusCode);
    }

    [Fact]
    public async Task Unknown_client_at_the_token_endpoint_answers_invalid_client()
    {
        var pkce = TestPkce.Create();
        var code = await s.CodeFor("manager.dev", pkce);
        using var response = await s.Token(code, pkce.Verifier, clientId: "other");
        Assert.Equal("invalid_client", JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.GetProperty("error").GetString());
    }

    [Fact]
    public async Task Other_redirect_uri_at_the_token_endpoint_is_refused()
    {
        var pkce = TestPkce.Create();
        var code = await s.CodeFor("manager.dev", pkce);
        using var response = await s.Token(code, pkce.Verifier, redirectUri: "http://localhost:5180/elsewhere");
        Assert.False(response.IsSuccessStatusCode);
    }
}
