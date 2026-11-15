using System.Net;
using System.Text.Json;
using Karu.Runtime.Identity;

namespace Karu.Runtime.Tests;

/// <summary>add-oidc-sign-in 9.3: the cookie session (spec identity-provider "Session required for the API", "Sign-out ends the
/// session", "Tokens never reach the browser" restart scenario), through the test provider scheme.</summary>
public class OidcSessionTests
{
    private static string[] Roles(JsonElement session) =>
        [.. session.GetProperty("user").GetProperty("roles").EnumerateArray().Select(r => r.GetString()!)];

    [Fact]
    public async Task No_session_is_401_without_a_redirect()
    {
        using var factory = new OidcRuntimeFactory();
        using var client = factory.Plain();
        foreach (var path in new[] { "/api/metadata", OidcRuntimeFactory.Product })
        {
            using var r = await client.GetAsync(path);
            Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
            Assert.False(r.Headers.Contains("Location"));
            var error = (await OidcRuntimeFactory.Json(r)).GetProperty("errors")[0];
            Assert.Equal("unauthenticated", error.GetProperty("code").GetString());
        }
    }

    [Fact]
    public async Task Session_shows_identity_name_and_roles_and_no_dev_users()
    {
        using var factory = new OidcRuntimeFactory();
        using var client = factory.Plain();
        var anonymous = await factory.Session(client, null);
        Assert.Equal(JsonValueKind.Null, anonymous.GetProperty("user").ValueKind);
        var (_, cookie) = await factory.SignIn(client, TestClaims.For("u-1", "Una Manager", roles: ["Manager", "Sales"]));
        var session = await factory.Session(client, cookie);
        Assert.Equal("oidc", session.GetProperty("identity").GetString());
        Assert.Equal("Una Manager", session.GetProperty("user").GetProperty("name").GetString());
        Assert.Equal(["Sales", "Manager"], Roles(session));
        Assert.Equal(0, session.GetProperty("devUsers").GetArrayLength());
        using var data = await OidcRuntimeFactory.Send(client, HttpMethod.Get, OidcRuntimeFactory.Product, cookie);
        Assert.Equal(HttpStatusCode.OK, data.StatusCode);
    }

    [Fact]
    public async Task Dev_sign_in_is_not_mapped_with_the_provider_running()
    {
        using var factory = new OidcRuntimeFactory();
        using var client = factory.Plain();
        using var r = await OidcRuntimeFactory.Send(client, HttpMethod.Post, "/api/session", null, new { user = "manager.dev" });
        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
        Assert.False(r.Headers.Contains("Set-Cookie"));
    }

    [Fact]
    public async Task Session_cookie_is_http_only_lax_and_holds_a_key_only()
    {
        using var factory = new OidcRuntimeFactory();
        using var client = factory.Plain();
        var (response, cookie) = await factory.SignIn(client, TestClaims.For("u-1", "Una", roles: ["Manager"]));
        var line = OidcRuntimeFactory.SetCookieLine(response, "karu_session");
        Assert.Contains("httponly", line, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=lax", line, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("path=/", line, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("secure", line.Replace("samesite", ""), StringComparison.OrdinalIgnoreCase); // Development: same as request
        Assert.DoesNotContain("expires=", line, StringComparison.OrdinalIgnoreCase); // a browser-session cookie
        Assert.DoesNotContain("Una", cookie!);
        Assert.DoesNotContain("Manager", cookie!);
    }

    [Fact]
    public async Task Session_cookie_is_secure_outside_Development()
    {
        using var factory = new OidcRuntimeFactory(environment: "Production");
        using var client = factory.Plain();
        var (response, _) = await factory.SignIn(client, TestClaims.For("u-1", roles: ["Manager"]));
        var line = OidcRuntimeFactory.SetCookieLine(response, "karu_session");
        Assert.Contains("; secure", line, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("httponly", line, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=lax", line, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Expired_session_is_401_after_the_idle_lifetime_and_slides_with_use()
    {
        using var factory = new OidcRuntimeFactory();
        using var client = factory.Plain();
        var (_, cookie) = await factory.SignIn(client, TestClaims.For("u-1", roles: ["Manager"]));
        async Task<HttpStatusCode> Get()
        {
            using var r = await OidcRuntimeFactory.Send(client, HttpMethod.Get, OidcRuntimeFactory.Product, cookie);
            return r.StatusCode;
        }
        factory.Clock.Advance(TimeSpan.FromHours(7));
        Assert.Equal(HttpStatusCode.OK, await Get());   // renews the idle window
        factory.Clock.Advance(TimeSpan.FromHours(7));
        Assert.Equal(HttpStatusCode.OK, await Get());   // 14 hours after sign-in, 7 idle
        factory.Clock.Advance(TimeSpan.FromHours(8) + TimeSpan.FromSeconds(1));
        Assert.Equal(HttpStatusCode.Unauthorized, await Get());
        Assert.Equal(JsonValueKind.Null, (await factory.Session(client, cookie)).GetProperty("user").ValueKind);
    }

    [Fact]
    public async Task A_session_older_than_eight_hours_without_use_is_401()
    {
        using var factory = new OidcRuntimeFactory();
        using var client = factory.Plain();
        var (_, cookie) = await factory.SignIn(client, TestClaims.For("u-1", roles: ["Manager"]));
        factory.Clock.Advance(TimeSpan.FromHours(8) + TimeSpan.FromMinutes(1));
        using var r = await OidcRuntimeFactory.Send(client, HttpMethod.Get, OidcRuntimeFactory.Product, cookie);
        Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
        Assert.False(r.Headers.Contains("Location"));
    }

    [Fact]
    public async Task Restart_ends_sessions()
    {
        using var first = new OidcRuntimeFactory();
        string? cookie;
        using (var client = first.Plain())
        {
            (_, cookie) = await first.SignIn(client, TestClaims.For("u-1", roles: ["Manager"]));
            using var ok = await OidcRuntimeFactory.Send(client, HttpMethod.Get, OidcRuntimeFactory.Product, cookie);
            Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        }
        // a new runtime over the same model and the same data protection keys: the cookie still unprotects, the store is empty
        using var restarted = new OidcRuntimeFactory(existing: first);
        using var again = restarted.Plain();
        using var r = await OidcRuntimeFactory.Send(again, HttpMethod.Get, OidcRuntimeFactory.Product, cookie);
        Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
        Assert.Equal("unauthenticated", (await OidcRuntimeFactory.Json(r)).GetProperty("errors")[0].GetProperty("code").GetString());
    }

    [Fact]
    public async Task Replayed_cookie_after_sign_out_is_refused()
    {
        using var factory = new OidcRuntimeFactory();
        using var client = factory.Plain();
        var browser = await OidcAntiforgeryTests.Open(factory, client, "u-1", "Manager");
        var cookie = browser.SessionCookie;
        var copy = cookie;
        using var signOut = await OidcAntiforgeryTests.Call(client, HttpMethod.Delete, "/api/session", browser.Cookie, browser.Token);
        Assert.Equal(HttpStatusCode.NoContent, signOut.StatusCode);
        var deleted = OidcRuntimeFactory.SetCookieLine(signOut, "karu_session");
        Assert.Contains("expires=", deleted, StringComparison.OrdinalIgnoreCase);
        Assert.StartsWith("karu_session=;", deleted);
        var session = await factory.Session(client, copy);
        Assert.Equal(JsonValueKind.Null, session.GetProperty("user").ValueKind);
        using var data = await OidcRuntimeFactory.Send(client, HttpMethod.Get, OidcRuntimeFactory.Product, copy);
        Assert.Equal(HttpStatusCode.Unauthorized, data.StatusCode);
    }

    [Fact]
    public async Task Sign_out_without_a_session_is_204()
    {
        using var factory = new OidcRuntimeFactory();
        using var client = factory.Plain();
        using var r = await OidcRuntimeFactory.Send(client, HttpMethod.Delete, "/api/session", null);
        Assert.Equal(HttpStatusCode.NoContent, r.StatusCode);
    }

    [Fact]
    public async Task Two_sessions_of_one_user_are_independent()
    {
        using var factory = new OidcRuntimeFactory();
        using var client = factory.Plain();
        var first = await OidcAntiforgeryTests.Open(factory, client, "u-1", "Manager");
        var second = await OidcAntiforgeryTests.Open(factory, client, "u-1", "Manager");
        var (a, b) = (first.SessionCookie, second.SessionCookie);
        Assert.NotEqual(a, b);
        using var _ = await OidcAntiforgeryTests.Call(client, HttpMethod.Delete, "/api/session", first.Cookie, first.Token);
        Assert.Equal(JsonValueKind.Null, (await factory.Session(client, a)).GetProperty("user").ValueKind);
        Assert.Equal("u-1", (await factory.Session(client, b)).GetProperty("user").GetProperty("name").GetString());
    }

    [Fact]
    public async Task The_store_refuses_an_expired_ticket_by_the_clock_and_removes_sign_out()
    {
        var clock = new Karu.Tests.TestClock();
        using var store = new KaruSessionStore(new Microsoft.Extensions.Caching.Memory.MemoryCache(new Microsoft.Extensions.Caching.Memory.MemoryCacheOptions()), clock);
        var props = new Microsoft.AspNetCore.Authentication.AuthenticationProperties { ExpiresUtc = clock.GetUtcNow().AddHours(8) };
        var ticket = new Microsoft.AspNetCore.Authentication.AuthenticationTicket(new System.Security.Claims.ClaimsPrincipal(), props, "KaruSession");
        var key = await store.StoreAsync(ticket);
        Assert.Equal(32, key.Length);
        Assert.Same(ticket, await store.RetrieveAsync(key));
        await store.RemoveAsync(key);
        Assert.Null(await store.RetrieveAsync(key));
        var second = await store.StoreAsync(ticket);
        Assert.NotEqual(key, second);
        clock.Advance(TimeSpan.FromHours(8) + TimeSpan.FromSeconds(1));
        Assert.Null(await store.RetrieveAsync(second));
    }

    [Fact]
    public void The_readme_section_matches_the_options_and_paths()
    {
        var readme = File.ReadAllText(Path.Combine(TestSupport.RepoRoot, "src", "Karu.Runtime", "README.md"));
        var start = readme.IndexOf("## Sign-in with an OpenID Connect provider", StringComparison.Ordinal);
        Assert.True(start >= 0);
        var section = readme[start..readme.IndexOf("\n## ", start + 5, StringComparison.Ordinal)];
        foreach (var expected in new[]
        {
            OidcSession.SignInPath, OidcSession.CallbackPath, OidcSession.CookieName, OidcSession.FailureRedirect, "8 hours idle",
            "DELETE /api/session", "SameSite=Lax", "oidc:<issuer>|<sub>", "KARU_OIDC_CLIENT_SECRET", "--identity oidc", "S256", "rolesClaim", "nameClaim",
            "scopes", "claimMapping", "restart signs everyone out",
        })
            Assert.Contains(expected, section);
        Assert.Equal(TimeSpan.FromHours(8), OidcSession.IdleLifetime);
    }
}
