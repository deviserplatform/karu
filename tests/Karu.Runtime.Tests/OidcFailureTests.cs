using System.Net;
using System.Text.Json;
using Karu.Runtime.Identity;

namespace Karu.Runtime.Tests;

/// <summary>add-oidc-sign-in 10.3: failed sign-in (spec identity-provider "Failed sign-in"): the provider answers with an error, the
/// state does not match, the code cannot be redeemed, or the sign-in cannot be completed. No session, one log line without token or
/// secret values, and the browser lands on <c>/?signInError=1</c>.</summary>
public class OidcFailureTests
{
    private const string Error = "/?signInError=1";

    private static async Task AssertNoSession(OidcRuntimeFactory factory, HttpClient client, HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal(Error, response.Headers.Location!.OriginalString);
        Assert.Null(OidcRuntimeFactory.CookieOf(response, OidcSession.CookieName));
        Assert.Equal(JsonValueKind.Null, (await factory.Session(client, null)).GetProperty("user").ValueKind);
        Assert.Contains(factory.Logs.Messages, m => m.StartsWith("Provider sign-in failed:", StringComparison.Ordinal));
        Assert.DoesNotContain(factory.Logs.Messages, m => m.Contains(IdentityTestSupport.Secret));
    }

    /// <summary>Starts the real handler's flow and returns the callback state and the cookies (correlation, nonce) the browser keeps.</summary>
    private static async Task<(string State, string Cookies)> StartFlow(HttpClient client)
    {
        using var start = await client.GetAsync("/auth/sign-in?returnUrl=/products");
        Assert.Equal(HttpStatusCode.Redirect, start.StatusCode);
        var query = System.Web.HttpUtility.ParseQueryString(start.Headers.Location!.Query);
        var cookies = string.Join("; ", start.Headers.GetValues("Set-Cookie").Select(c => c.Split(';')[0]));
        return (query["state"]!, cookies);
    }

    private static async Task<HttpResponseMessage> Callback(HttpClient client, string query, string? cookies)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/signin-oidc" + query);
        if (cookies is not null) request.Headers.Add("Cookie", cookies);
        return await client.SendAsync(request);
    }

    [Fact]
    public async Task Provider_error_sends_the_browser_to_the_error_page_with_no_session()
    {
        using var factory = new OidcRuntimeFactory(testScheme: false);
        using var client = factory.Plain();
        var (state, cookies) = await StartFlow(client);
        using var r = await Callback(client, $"?error=access_denied&error_description=nope&state={Uri.EscapeDataString(state)}", cookies);
        await AssertNoSession(factory, client, r);
    }

    [Fact]
    public async Task State_mismatch_is_a_failed_sign_in()
    {
        using var factory = new OidcRuntimeFactory(testScheme: false);
        using var client = factory.Plain();
        var (_, cookies) = await StartFlow(client);
        using var tampered = await Callback(client, "?code=abc&state=tampered", cookies);
        await AssertNoSession(factory, client, tampered);
        using var noCorrelation = await Callback(client, "?code=abc&state=tampered", null);
        await AssertNoSession(factory, client, noCorrelation);
    }

    [Fact]
    public async Task A_code_that_cannot_be_redeemed_is_a_failed_sign_in()
    {
        // The state matches the correlation cookie, so the handler calls the token endpoint at http://localhost:5190, which
        // nothing serves (or which refuses the code): the redemption fails and no ID token is ever validated.
        using var factory = new OidcRuntimeFactory(testScheme: false);
        using var client = factory.Plain();
        var (state, cookies) = await StartFlow(client);
        using var r = await Callback(client, $"?code=abc&state={Uri.EscapeDataString(state)}", cookies);
        await AssertNoSession(factory, client, r);
    }

    [Fact]
    public async Task A_token_without_subject_fails_the_sign_in_and_stores_nothing()
    {
        using var factory = new OidcRuntimeFactory();
        using var client = factory.Plain();
        var (response, cookie) = await factory.SignIn(client, TestClaims.For("", "Una", roles: ["Manager"]));
        Assert.Equal(Error, response.Headers.Location!.OriginalString);
        Assert.Null(cookie);
        Assert.Null(factory.Users.Find("oidc:" + TestClaims.Iss + "|"));
    }

    [Fact]
    public async Task The_token_validated_event_failing_ends_in_the_error_page()
    {
        // OnTokenValidated with a principal that has no subject fails the context; the failure handler redirects.
        using var factory = new OidcRuntimeFactory(testScheme: false);
        var http = new Microsoft.AspNetCore.Http.DefaultHttpContext { RequestServices = factory.Services };
        var scheme = new Microsoft.AspNetCore.Authentication.AuthenticationScheme(OidcSession.OidcScheme, null, typeof(Microsoft.AspNetCore.Authentication.OpenIdConnect.OpenIdConnectHandler));
        var context = new Microsoft.AspNetCore.Authentication.OpenIdConnect.TokenValidatedContext(http, scheme,
            new Microsoft.AspNetCore.Authentication.OpenIdConnect.OpenIdConnectOptions(), TestClaims.For("", roles: ["Manager"]).ToPrincipal(),
            new Microsoft.AspNetCore.Authentication.AuthenticationProperties());
        await OidcSession.TokenValidated(context);
        Assert.NotNull(context.Result?.Failure);
        Assert.Contains(factory.Logs.Messages, m => m.StartsWith("Provider sign-in failed: SignInFailedException:", StringComparison.Ordinal));
    }
}
