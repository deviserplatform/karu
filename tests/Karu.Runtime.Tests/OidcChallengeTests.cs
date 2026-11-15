using System.Net;
using System.Web;
using Karu.Runtime.Identity;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Karu.Runtime.Tests;

/// <summary>add-oidc-sign-in 9.1: the real OpenID Connect handler over a static configuration (no network): challenge
/// parameters, cookies, failure redirects, events (spec identity-provider "Authorization code flow with PKCE").</summary>
public class OidcChallengeTests
{
    private static async Task<(HttpResponseMessage Response, System.Collections.Specialized.NameValueCollection Query)> Challenge(
        OidcRuntimeFactory factory, HttpClient client, string returnUrl = "/catalogue/product")
    {
        var response = await client.GetAsync("/auth/sign-in?returnUrl=" + Uri.EscapeDataString(returnUrl));
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        return (response, HttpUtility.ParseQueryString(response.Headers.Location!.Query));
    }

    [Fact]
    public async Task Challenge_redirects_to_the_authorization_endpoint_with_the_code_flow_parameters()
    {
        using var factory = new OidcRuntimeFactory(testScheme: false);
        using var client = factory.Plain();
        var (response, query) = await Challenge(factory, client);
        var location = response.Headers.Location!;
        Assert.Equal("http://localhost:5190/connect/authorize", location.GetLeftPart(UriPartial.Path));
        Assert.Equal("code", query["response_type"]);
        Assert.Equal("S256", query["code_challenge_method"]);
        Assert.False(string.IsNullOrEmpty(query["code_challenge"]));
        Assert.Equal("openid profile", query["scope"]);
        Assert.EndsWith("/signin-oidc", query["redirect_uri"]);
        Assert.Equal("karu-dev", query["client_id"]);
        Assert.False(string.IsNullOrEmpty(query["state"]));
        Assert.False(string.IsNullOrEmpty(query["nonce"]));
        Assert.DoesNotContain("sk-test-123", location.OriginalString);
    }

    [Theory]
    [InlineData("Development", false)]
    [InlineData("Production", true)]
    public async Task Correlation_and_nonce_cookies_are_lax_and_secure_as_the_session_cookie(string environment, bool secure)
    {
        using var factory = new OidcRuntimeFactory(environment, testScheme: false);
        using var client = factory.Plain();
        var (response, _) = await Challenge(factory, client);
        var lines = response.Headers.GetValues("Set-Cookie").ToList();
        var correlation = Assert.Single(lines, l => l.StartsWith(".AspNetCore.Correlation.", StringComparison.Ordinal));
        var nonce = Assert.Single(lines, l => l.StartsWith(".AspNetCore.OpenIdConnect.Nonce.", StringComparison.Ordinal));
        foreach (var line in new[] { correlation, nonce })
        {
            Assert.Contains("samesite=lax", line, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("httponly", line, StringComparison.OrdinalIgnoreCase);
            Assert.Equal(secure, line.Contains("; secure", StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain("samesite=none", line, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task Handler_options_follow_the_design()
    {
        using var factory = new OidcRuntimeFactory(testScheme: false);
        var o = factory.Services.GetRequiredService<Microsoft.Extensions.Options.IOptionsMonitor<OpenIdConnectOptions>>().Get(OidcSession.OidcScheme);
        Assert.Equal(("code", true, "query", false, false, false), (o.ResponseType, o.UsePkce, o.ResponseMode, o.SaveTokens, o.GetClaimsFromUserInfoEndpoint, o.MapInboundClaims));
        Assert.Equal(["openid", "profile"], o.Scope);
        Assert.Equal(("/signin-oidc", true, false, "KaruSession"), (o.CallbackPath.Value, o.RequireHttpsMetadata is false, o.UseTokenLifetime, o.SignInScheme));
        Assert.Equal((IdentityTestSupport.Authority, "karu-dev"), (o.Authority, o.ClientId));
        Assert.Same(factory.Clock, o.TimeProvider);
    }

    [Fact]
    public async Task Handler_options_outside_Development_require_https_metadata()
    {
        using var factory = new OidcRuntimeFactory("Production", testScheme: false);
        var o = factory.Services.GetRequiredService<Microsoft.Extensions.Options.IOptionsMonitor<OpenIdConnectOptions>>().Get(OidcSession.OidcScheme);
        Assert.True(o.RequireHttpsMetadata);
        await Task.CompletedTask;
    }

    [Fact]
    public async Task Provider_error_at_the_callback_sends_the_browser_to_the_error_page_without_a_session()
    {
        using var factory = new OidcRuntimeFactory(testScheme: false);
        using var client = factory.Plain();
        using var r = await client.GetAsync("/signin-oidc?error=access_denied&error_description=nope&state=abc");
        Assert.Equal(HttpStatusCode.Redirect, r.StatusCode);
        Assert.Equal("/?signInError=1", r.Headers.Location!.OriginalString);
        Assert.Null(OidcRuntimeFactory.CookieOf(r, "karu_session"));
        Assert.Equal(System.Text.Json.JsonValueKind.Null, (await factory.Session(client, null)).GetProperty("user").ValueKind);
        Assert.DoesNotContain(factory.Logs.Messages, m => m.Contains("sk-test-123"));
    }

    [Fact]
    public async Task Token_validated_replaces_the_principal_with_the_Karu_session_principal()
    {
        using var factory = new OidcRuntimeFactory(testScheme: false);
        var http = new DefaultHttpContext { RequestServices = factory.Services };
        var options = new OpenIdConnectOptions();
        var scheme = new AuthenticationScheme(OidcSession.OidcScheme, null, typeof(OpenIdConnectHandler));
        var token = TestClaims.For("u-9", "Una", roles: ["Manager", "Auditor"]).ToPrincipal();
        var context = new TokenValidatedContext(http, scheme, options, token, new AuthenticationProperties());
        await OidcSession.TokenValidated(context);
        Assert.Null(context.Result);
        Assert.Equal("KaruSession", context.Principal!.Identity!.AuthenticationType);
        Assert.Equal(["Manager"], context.Principal.FindAll(System.Security.Claims.ClaimTypes.Role).Select(c => c.Value));
        Assert.Equal("oidc:http://localhost:5190|u-9", context.Principal.FindFirst("karu:subject")!.Value);
        Assert.NotNull(factory.Users.Find("oidc:http://localhost:5190|u-9"));
    }

    [Fact]
    public async Task Token_validated_fails_the_context_when_nothing_can_be_stored()
    {
        using var factory = new OidcRuntimeFactory(testScheme: false);
        factory.BreakPersistence();
        var http = new DefaultHttpContext { RequestServices = factory.Services };
        var scheme = new AuthenticationScheme(OidcSession.OidcScheme, null, typeof(OpenIdConnectHandler));
        var token = TestClaims.For("u-9", "Una", roles: ["Manager"]).ToPrincipal();
        var context = new TokenValidatedContext(http, scheme, new OpenIdConnectOptions(), token, new AuthenticationProperties());
        await OidcSession.TokenValidated(context);
        Assert.False(context.Result!.Succeeded);
        Assert.Same(token, context.Principal);
        Assert.Null(factory.Users.Find("oidc:http://localhost:5190|u-9"));
    }

    [Fact]
    public async Task Token_validated_takes_the_issuer_of_the_validated_token_when_the_principal_has_none()
    {
        using var factory = new OidcRuntimeFactory(testScheme: false);
        var http = new DefaultHttpContext { RequestServices = factory.Services };
        var scheme = new AuthenticationScheme(OidcSession.OidcScheme, null, typeof(OpenIdConnectHandler));
        var noIss = new System.Security.Claims.ClaimsPrincipal(new System.Security.Claims.ClaimsIdentity([new("sub", "u-10")], "t"));
        var context = new TokenValidatedContext(http, scheme, new OpenIdConnectOptions(), noIss, new AuthenticationProperties())
        {
            SecurityToken = new System.IdentityModel.Tokens.Jwt.JwtSecurityToken(issuer: "http://issuer.test"),
        };
        await OidcSession.TokenValidated(context);
        Assert.Equal("oidc:http://issuer.test|u-10", context.Principal!.FindFirst("karu:subject")!.Value);
    }
}
