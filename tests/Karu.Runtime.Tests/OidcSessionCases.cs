using System.Net;
using System.Text.Json;

namespace Karu.Runtime.Tests;

/// <summary>
/// add-oidc-sign-in 9.2 and 9.3: sign-in persistence and the session through the test provider scheme, run on SQLite
/// (<c>false</c>) or PostgreSQL (<c>true</c>) by <see cref="OidcRolesTests"/>, <see cref="OidcSessionTests"/> and
/// <see cref="PostgresOidcSessionTests"/>. Each case keeps the <c>Set-Cookie</c>, session name and roles, and redirect assertions.
/// </summary>
internal static class OidcSessionCases
{
    private static string[] Roles(JsonElement session) =>
        [.. session.GetProperty("user").GetProperty("roles").EnumerateArray().Select(r => r.GetString()!)];

    public static async Task Sign_in_stores_the_user_and_the_filtered_roles(bool postgres)
    {
        using var factory = new OidcRuntimeFactory(postgres: postgres);
        using var client = factory.Plain();
        const string subject = "oidc:" + TestClaims.Iss + "|u-9";
        var (response, cookie) = await factory.SignIn(client, TestClaims.For("u-9", "Pia", "pia@example.test", ["Manager", "Auditor", "Sales", "System"]));
        Assert.NotNull(cookie);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/", response.Headers.Location!.OriginalString);
        var line = OidcRuntimeFactory.SetCookieLine(response, "karu_session");
        Assert.Contains("httponly", line, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(["Manager", "Sales"], factory.StoredRoles(subject).Order(StringComparer.Ordinal));
        var user = factory.Users.Find(subject)!;
        Assert.Equal(("Pia", "pia@example.test"), (user.DisplayName, user.Email));
        var session = await factory.Session(client, cookie);
        Assert.Equal("Pia", session.GetProperty("user").GetProperty("name").GetString());
        Assert.Equal(["Sales", "Manager"], session.GetProperty("user").GetProperty("roles").EnumerateArray().Select(r => r.GetString()));
        using var data = await OidcRuntimeFactory.Send(client, HttpMethod.Get, OidcRuntimeFactory.Product, cookie);
        Assert.Equal(HttpStatusCode.OK, data.StatusCode);
        Assert.Contains(factory.Logs.Messages, m => m == $"Roles dropped at sign-in of user {user.Id}: Auditor, System");
    }

    public static async Task Same_person_twice_is_one_user_with_the_new_roles(bool postgres)
    {
        using var factory = new OidcRuntimeFactory(postgres: postgres);
        using var client = factory.Plain();
        const string subject = "oidc:" + TestClaims.Iss + "|u-6";
        await factory.SignIn(client, TestClaims.For("u-6", "Una", roles: ["Manager", "Sales"]));
        var first = factory.Users.Find(subject)!;
        Assert.Equal(["Manager", "Sales"], factory.StoredRoles(subject).Order(StringComparer.Ordinal));
        factory.Clock.Advance(TimeSpan.FromMinutes(5));
        var (_, cookie) = await factory.SignIn(client, TestClaims.For("u-6", "Una", roles: ["Sales"]));
        var second = factory.Users.Find(subject)!;
        Assert.Equal((first.Id, first.FirstSeenAt), (second.Id, second.FirstSeenAt));
        Assert.Equal(["Sales"], factory.StoredRoles(subject));
        var session = await factory.Session(client, cookie);
        Assert.Equal(["Sales"], session.GetProperty("user").GetProperty("roles").EnumerateArray().Select(r => r.GetString()));
    }

    public static async Task Persistence_failure_issues_no_session_and_sends_the_browser_to_the_error_page(bool postgres)
    {
        using var factory = new OidcRuntimeFactory(postgres: postgres);
        using var client = factory.Plain();
        factory.BreakPersistence();
        var (response, cookie) = await factory.SignIn(client, TestClaims.For("u-8", "Una", roles: ["Sales"]));
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/?signInError=1", response.Headers.Location!.OriginalString);
        Assert.Null(cookie);
        Assert.False(response.Headers.Contains("Set-Cookie"));
        Assert.Null(factory.Users.Find("oidc:" + TestClaims.Iss + "|u-8"));
        Assert.Equal(System.Text.Json.JsonValueKind.Null, (await factory.Session(client, null)).GetProperty("user").ValueKind);
    }

    public static async Task No_role_signs_in_and_data_is_forbidden(bool postgres)
    {
        using var factory = new OidcRuntimeFactory(postgres: postgres);
        using var client = factory.Plain();
        var (response, cookie) = await factory.SignIn(client, TestClaims.For("u-4", "Nora"));
        Assert.NotNull(cookie);
        Assert.Equal("/", response.Headers.Location!.OriginalString);
        var session = await factory.Session(client, cookie);
        Assert.Equal("Nora", session.GetProperty("user").GetProperty("name").GetString());
        Assert.Empty(session.GetProperty("user").GetProperty("roles").EnumerateArray());
        using var data = await OidcRuntimeFactory.Send(client, HttpMethod.Get, OidcRuntimeFactory.Product, cookie);
        Assert.Equal(HttpStatusCode.Forbidden, data.StatusCode);
        Assert.Empty(factory.StoredRoles("oidc:" + TestClaims.Iss + "|u-4"));
    }

    public static async Task Session_shows_identity_name_and_roles_and_no_dev_users(bool postgres)
    {
        using var factory = new OidcRuntimeFactory(postgres: postgres);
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

    public static async Task Session_cookie_is_http_only_lax_and_holds_a_key_only(bool postgres)
    {
        using var factory = new OidcRuntimeFactory(postgres: postgres);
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
}
