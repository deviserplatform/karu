using System.Net;
using System.Text.Json;
using System.Web;

namespace Karu.DevIdentityServer.Tests;

/// <summary>Authorization requests the server refuses (spec "Authorization code with PKCE only", "Client and redirect checked").</summary>
public sealed class DevServerRefusalTests : IClassFixture<ServerFixture>
{
    private readonly ServerFixture s;
    public DevServerRefusalTests(ServerFixture fixture) => s = fixture;

    /// <summary>The OAuth error of a refusal: from the query or fragment of a redirect, or the JSON/HTML body of a direct answer.</summary>
    private static async Task<(string? Error, Uri? Redirect, string Body)> ErrorOf(HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync();
        if (response.Headers.Location is { } location)
            return (HttpUtility.ParseQueryString(location.Query)["error"], location, body);
        if (response.Content.Headers.ContentType?.MediaType == "application/json")
            return (JsonDocument.Parse(body).RootElement.GetProperty("error").GetString(), null, body);
        // OpenIddict's default answer for a refused authorization request without a redirect: text/plain "error:<code>" lines
        var line = body.Split('\n').FirstOrDefault(l => l.StartsWith("error:", StringComparison.Ordinal));
        return (line?["error:".Length..].Trim(), null, body);
    }

    private static void AssertNoSignInPage(string body)
    {
        Assert.DoesNotContain("karu_user", body);
        Assert.DoesNotContain("<button", body);
    }

    [Fact]
    public async Task Missing_code_challenge_answers_invalid_request_and_shows_no_sign_in_page()
    {
        using var response = await s.Authorize(s.AuthorizationRequest(null, ("code_challenge", null), ("code_challenge_method", null)));
        var (error, _, body) = await ErrorOf(response);
        Assert.Equal("invalid_request", error);
        AssertNoSignInPage(body);
    }

    [Fact]
    public async Task Plain_code_challenge_method_is_refused()
    {
        using var response = await s.Authorize(s.AuthorizationRequest(null, ("code_challenge_method", "plain")));
        var (error, _, body) = await ErrorOf(response);
        Assert.Equal("invalid_request", error);
        AssertNoSignInPage(body);
    }

    [Theory]
    [InlineData("id_token")]
    [InlineData("token")]
    [InlineData("code id_token")]
    [InlineData("code token")]
    public async Task Implicit_and_hybrid_flows_are_refused_with_unsupported_response_type(string responseType)
    {
        using var response = await s.Authorize(s.AuthorizationRequest(null, ("response_type", responseType)));
        var (error, _, body) = await ErrorOf(response);
        Assert.Equal("unsupported_response_type", error);
        AssertNoSignInPage(body);
    }

    [Fact]
    public async Task Unknown_client_is_refused_with_invalid_client_and_no_redirect_to_the_request()
    {
        using var response = await s.Authorize(s.AuthorizationRequest(null, ("client_id", "other")));
        var (error, redirect, body) = await ErrorOf(response);
        Assert.Equal("invalid_client", error);
        Assert.Null(redirect);
        AssertNoSignInPage(body);
        Assert.NotEqual(HttpStatusCode.Redirect, response.StatusCode);
    }

    [Fact]
    public async Task Other_redirect_uri_is_refused_with_invalid_request_and_no_redirect()
    {
        using var response = await s.Authorize(s.AuthorizationRequest(null, ("redirect_uri", "http://localhost:5180/elsewhere")));
        var (error, redirect, body) = await ErrorOf(response);
        Assert.Equal("invalid_request", error);
        Assert.Null(redirect);
        AssertNoSignInPage(body);
    }

    [Fact]
    public async Task Redirect_uri_must_match_exactly()
    {
        using var response = await s.Authorize(s.AuthorizationRequest(null, ("redirect_uri", "http://localhost:5180/signin-oidc/")));
        var (error, redirect, _) = await ErrorOf(response);
        Assert.Equal("invalid_request", error);
        Assert.Null(redirect);
    }

    [Fact]
    public async Task Unknown_user_post_for_a_refused_request_does_not_issue_a_code()
    {
        using var response = await s.PostAuthorize(s.AuthorizationRequest(null, ("client_id", "other")), "manager.dev");
        var (error, redirect, _) = await ErrorOf(response);
        Assert.Equal("invalid_client", error);
        Assert.Null(redirect);
    }

    [Fact]
    public async Task Unsupported_grant_types_are_refused_at_the_token_endpoint()
    {
        foreach (var grant in new[] { "password", "client_credentials", "refresh_token" })
        {
            using var response = await s.Http.PostAsync("/connect/token", new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = grant, ["client_id"] = "karu-dev", ["client_secret"] = ServerFixture.Secret,
                ["username"] = "manager.dev", ["password"] = "x", ["refresh_token"] = "x",
            }));
            Assert.False(response.IsSuccessStatusCode, grant);
            Assert.Equal("unsupported_grant_type", JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.GetProperty("error").GetString());
        }
    }
}
