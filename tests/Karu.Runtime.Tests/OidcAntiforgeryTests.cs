using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Karu.Runtime.Identity;

namespace Karu.Runtime.Tests;

/// <summary>add-oidc-sign-in 10.1: antiforgery on unsafe calls of a provider session (spec identity-provider "Antiforgery on unsafe
/// calls"; design D10, D1.5).</summary>
public class OidcAntiforgeryTests
{
    /// <summary>The 400 body of design D10, verbatim.</summary>
    private const string Body = "{\"errors\":[{\"field\":null,\"code\":\"antiforgery\",\"message\":\"The request has no valid antiforgery token; reload the page.\"}]}";
    private const string Brand = "/api/data/catalogue/Brand";

    /// <summary>A signed-in browser: the Cookie header of its requests (session plus the framework's cookie token) and the
    /// request token the page would echo.</summary>
    internal sealed record Browser(string Cookie, string Token, string SessionCookie);

    internal static async Task<Browser> Open(OidcRuntimeFactory factory, HttpClient client, string subject, params string[] roles)
    {
        var (_, session) = await factory.SignIn(client, TestClaims.For(subject, subject, roles: roles));
        Assert.NotNull(session);
        using var r = await OidcRuntimeFactory.Send(client, HttpMethod.Get, "/api/session", session);
        var token = OidcRuntimeFactory.CookieOf(r, Antiforgery.TokenCookieName);
        var cookieToken = OidcRuntimeFactory.CookieOf(r, Antiforgery.CookieName);
        Assert.NotNull(token);
        Assert.NotNull(cookieToken);
        return new Browser(session + "; " + cookieToken, Uri.UnescapeDataString(token![(Antiforgery.TokenCookieName.Length + 1)..]), session!);
    }

    internal static async Task<HttpResponseMessage> Call(HttpClient client, HttpMethod method, string path, string cookie, string? token, object? body = null)
    {
        using var request = new HttpRequestMessage(method, path);
        request.Headers.Add("Cookie", cookie);
        if (token is not null) request.Headers.Add(Antiforgery.HeaderName, token);
        if (body is not null) request.Content = JsonContent.Create(body);
        return await client.SendAsync(request);
    }

    private static async Task<string> ExpectRefused(HttpResponseMessage r)
    {
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        var text = await r.Content.ReadAsStringAsync();
        Assert.Equal(Body, text);
        return text;
    }

    private static async Task<int> Brands(HttpClient client, Browser who) =>
        (await OidcRuntimeFactory.Json(await Call(client, HttpMethod.Get, Brand, who.Cookie, null))).GetProperty("total").GetInt32();

    [Fact]
    public async Task Missing_token_is_400_with_the_exact_body_and_nothing_is_written()
    {
        using var factory = new OidcRuntimeFactory();
        using var client = factory.Plain();
        var a = await Open(factory, client, "a", "Manager");
        using (var r = await Call(client, HttpMethod.Post, Brand, a.Cookie, null, new { name = "Acme" })) await ExpectRefused(r);
        // The header alone is not enough: the framework's cookie token must come with it.
        using (var r = await Call(client, HttpMethod.Post, Brand, a.SessionCookie, a.Token, new { name = "Acme" })) await ExpectRefused(r);
        Assert.Equal(0, await Brands(client, a));
    }

    [Fact]
    public async Task Token_from_another_session_is_400()
    {
        using var factory = new OidcRuntimeFactory();
        using var client = factory.Plain();
        var a = await Open(factory, client, "a", "Manager");
        var b = await Open(factory, client, "b", "Manager");
        using (var r = await Call(client, HttpMethod.Post, Brand, a.Cookie, b.Token, new { name = "Acme" })) await ExpectRefused(r);
        // A's session with B's whole antiforgery cookie pair: the token is bound to the session's user.
        var bTokenCookie = b.Cookie[(b.SessionCookie.Length + 2)..];
        using (var r = await Call(client, HttpMethod.Post, Brand, a.SessionCookie + "; " + bTokenCookie, b.Token, new { name = "Acme" })) await ExpectRefused(r);
        Assert.Equal(0, await Brands(client, a));
    }

    [Fact]
    public async Task Valid_token_lets_post_put_and_delete_run()
    {
        using var factory = new OidcRuntimeFactory();
        using var client = factory.Plain();
        var admin = await Open(factory, client, "ad", "Manager", "Admin");
        using var created = await Call(client, HttpMethod.Post, Brand, admin.Cookie, admin.Token, new { name = "Acme" });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var id = (await OidcRuntimeFactory.Json(created)).GetProperty("id").GetInt64();

        using (var r = await Call(client, HttpMethod.Put, $"{Brand}/{id}", admin.Cookie, null, new { name = "Acme 2" })) await ExpectRefused(r);
        using (var r = await Call(client, HttpMethod.Put, $"{Brand}/{id}", admin.Cookie, admin.Token, new { name = "Acme 2" }))
            Assert.Equal(HttpStatusCode.OK, r.StatusCode);

        using (var r = await Call(client, HttpMethod.Delete, "/api/data/catalogue/Product/999999", admin.Cookie, null)) await ExpectRefused(r);
        using (var r = await Call(client, HttpMethod.Delete, "/api/data/catalogue/Product/999999", admin.Cookie, admin.Token))
            Assert.Equal(HttpStatusCode.NotFound, r.StatusCode); // past the antiforgery check, the entity does not exist
    }

    [Fact]
    public async Task Sign_out_needs_the_token_too()
    {
        using var factory = new OidcRuntimeFactory();
        using var client = factory.Plain();
        var a = await Open(factory, client, "a", "Manager");
        using (var r = await Call(client, HttpMethod.Delete, "/api/session", a.Cookie, null)) await ExpectRefused(r);
        Assert.Equal("a", (await factory.Session(client, a.SessionCookie)).GetProperty("user").GetProperty("name").GetString());
        using (var r = await Call(client, HttpMethod.Delete, "/api/session", a.Cookie, a.Token))
            Assert.Equal(HttpStatusCode.NoContent, r.StatusCode);
        Assert.Equal(JsonValueKind.Null, (await factory.Session(client, a.SessionCookie)).GetProperty("user").ValueKind);
    }

    [Fact]
    public async Task Reads_need_no_token_and_the_session_sets_the_script_readable_cookie()
    {
        using var factory = new OidcRuntimeFactory();
        using var client = factory.Plain();
        var a = await Open(factory, client, "a", "Manager");
        using (var r = await Call(client, HttpMethod.Get, OidcRuntimeFactory.Product, a.SessionCookie, null)) Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        using var session = await Call(client, HttpMethod.Get, "/api/session", a.Cookie, null);
        var line = OidcRuntimeFactory.SetCookieLine(session, "XSRF-TOKEN").ToLowerInvariant();
        Assert.DoesNotContain("httponly", line);
        Assert.Contains("samesite=strict", line);
        Assert.Contains("path=/", line);
        Assert.DoesNotContain("secure", line.Replace("samesite", "")); // Development over http
    }

    [Fact]
    public async Task Outside_Development_both_cookies_are_secure_and_the_framework_cookie_is_http_only_and_strict()
    {
        using var factory = new OidcRuntimeFactory("Production");
        using var client = factory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions
        { AllowAutoRedirect = false, HandleCookies = false, BaseAddress = new Uri("https://localhost") });
        var (_, session) = await factory.SignIn(client, TestClaims.For("a", "a", roles: ["Manager"]));
        using var r = await OidcRuntimeFactory.Send(client, HttpMethod.Get, "/api/session", session);
        var token = OidcRuntimeFactory.SetCookieLine(r, "XSRF-TOKEN").ToLowerInvariant();
        var framework = OidcRuntimeFactory.SetCookieLine(r, "karu_antiforgery").ToLowerInvariant();
        Assert.Contains("secure", token);
        Assert.DoesNotContain("httponly", token);
        Assert.Contains("samesite=strict", token);
        Assert.Contains("secure", framework);
        Assert.Contains("httponly", framework);
        Assert.Contains("samesite=strict", framework);
    }

    [Fact]
    public async Task Outside_Development_a_request_that_is_not_https_gets_no_token_and_unsafe_calls_are_refused()
    {
        using var factory = new OidcRuntimeFactory("Production");
        using var client = factory.Plain(); // http: the runtime cannot set Secure cookies for it
        var (_, session) = await factory.SignIn(client, TestClaims.For("a", "a", roles: ["Manager"]));
        using var r = await OidcRuntimeFactory.Send(client, HttpMethod.Get, "/api/session", session);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.False(r.Headers.Contains("Set-Cookie"));
        using var post = await Call(client, HttpMethod.Post, Brand, session!, "any", new { name = "Acme" });
        await ExpectRefused(post);
    }

    [Fact]
    public async Task Dev_identity_is_exempt_and_hands_out_no_token()
    {
        using var factory = new RuntimeFactory();
        using var client = factory.SignedInClient();
        using var created = await client.PostAsJsonAsync(Brand, new { name = "Acme" });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        using var session = await client.GetAsync("/api/session");
        Assert.False(session.Headers.TryGetValues("Set-Cookie", out var cookies) && cookies.Any(c => c.StartsWith("XSRF-TOKEN=", StringComparison.Ordinal)));
    }
}
