using System.Net;
using System.Security.Claims;
using Karu.Runtime.Identity;

namespace Karu.Runtime.Tests;

/// <summary>add-oidc-sign-in 9.2: roles from the ID token's claims (spec identity-provider "Roles from claims", "Provider user
/// persisted at sign-in"), through the test provider scheme on SQLite.</summary>
public class OidcRolesTests
{
    private static readonly string[] Declared = ["Sales", "Warehouse", "Support", "Manager", "Finance", "Admin"];

    [Fact]
    public void FilterRoles_keeps_declared_roles_in_declaration_order_without_duplicates()
    {
        var kept = SignInCompletion.FilterRoles(["Manager", "Sales", "Manager", "Auditor", "manager", "System", "Auditor"], Declared, out var dropped);
        Assert.Equal(["Sales", "Manager"], kept);
        Assert.Equal(["Auditor", "manager", "System"], dropped);
    }

    [Fact]
    public void FilterRoles_never_keeps_System_even_when_declared()
    {
        var kept = SignInCompletion.FilterRoles(["System", "Sales"], ["System", "Sales"], out var dropped);
        Assert.Equal(["Sales"], kept);
        Assert.Equal(["System"], dropped);
    }

    [Fact]
    public async Task Undeclared_role_dropped_and_logged_without_token_values()
    {
        using var factory = new OidcRuntimeFactory();
        using var client = factory.Plain();
        var claims = TestClaims.For("u-1", "Una", roles: ["Manager", "Auditor", "manager", "System"]);
        var (_, cookie) = await factory.SignIn(client, claims with { Extra = [.. claims.Extra!, new("access_token", "fake.token.value")] });
        var session = await factory.Session(client, cookie);
        Assert.Equal(["Manager"], session.GetProperty("user").GetProperty("roles").EnumerateArray().Select(r => r.GetString()));
        Assert.Equal(["Manager"], factory.StoredRoles("oidc:" + TestClaims.Iss + "|u-1"));
        var user = factory.Users.Find("oidc:" + TestClaims.Iss + "|u-1")!;
        var warning = Assert.Single(factory.Logs.Messages, m => m.Contains("Roles dropped"));
        Assert.Equal($"Roles dropped at sign-in of user {user.Id}: Auditor, manager, System", warning);
        Assert.DoesNotContain(factory.Logs.Messages, m => m.Contains("fake.token.value"));
    }

    [Fact]
    public async Task The_session_keeps_declaration_order_not_token_order()
    {
        using var factory = new OidcRuntimeFactory();
        using var client = factory.Plain();
        var (_, cookie) = await factory.SignIn(client, TestClaims.For("u-2", roles: ["Manager", "Sales", "Manager"]));
        var session = await factory.Session(client, cookie);
        Assert.Equal(["Sales", "Manager"], session.GetProperty("user").GetProperty("roles").EnumerateArray().Select(r => r.GetString()));
        Assert.Equal(["Manager", "Sales"], factory.StoredRoles("oidc:" + TestClaims.Iss + "|u-2").Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task Other_roles_claim_is_the_one_configured()
    {
        using var factory = new OidcRuntimeFactory(prepare: model =>
        {
            var file = Path.Combine(model, "infra", "identity.yaml");
            File.WriteAllText(file, File.ReadAllText(file).TrimEnd() + "\n  rolesClaim: groups\n");
        });
        using var client = factory.Plain();
        var claims = TestClaims.For("u-3", roles: ["Sales"], rolesClaim: "groups");
        var (_, cookie) = await factory.SignIn(client, claims with { Extra = [.. claims.Extra!, new("roles", "Manager")] });
        var session = await factory.Session(client, cookie);
        Assert.Equal(["Sales"], session.GetProperty("user").GetProperty("roles").EnumerateArray().Select(r => r.GetString()));
    }

    [Fact]
    public async Task No_role_signs_in_and_data_is_forbidden()
    {
        using var factory = new OidcRuntimeFactory();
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

    [Fact]
    public async Task Display_name_falls_back_to_sub_and_email_is_stored()
    {
        using var factory = new OidcRuntimeFactory();
        using var client = factory.Plain();
        var (_, cookie) = await factory.SignIn(client, TestClaims.For("u-5", email: "u5@example.test"));
        var session = await factory.Session(client, cookie);
        Assert.Equal("u-5", session.GetProperty("user").GetProperty("name").GetString());
        var user = factory.Users.Find("oidc:" + TestClaims.Iss + "|u-5")!;
        Assert.Equal(("u-5", "u5@example.test"), (user.DisplayName, user.Email));
    }

    [Fact]
    public async Task Same_person_twice_is_one_user_with_the_new_roles()
    {
        using var factory = new OidcRuntimeFactory();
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

    [Fact]
    public async Task The_principal_holds_only_Karu_claims()
    {
        using var factory = new OidcRuntimeFactory();
        using var client = factory.Plain();
        var claims = TestClaims.For("u-7", "Una", "u7@example.test", ["Sales", "Manager"]);
        await factory.SignIn(client, claims with { Extra = [.. claims.Extra!, new("access_token", "fake.token.value"), new("groups", "g-1"), new("nonce", "n")] });
        var principal = factory.Provider.LastPrincipal!;
        const string subject = "oidc:" + TestClaims.Iss + "|u-7";
        Assert.Equal("KaruSession", principal.Identity!.AuthenticationType);
        Assert.Equal(
            [
                (ClaimTypes.NameIdentifier, subject), ("karu:subject", subject),
                (ClaimTypes.Name, "Una"), (ClaimTypes.Role, "Sales"), (ClaimTypes.Role, "Manager"),
            ],
            principal.Claims.Select(c => (c.Type, c.Value)));
    }

    [Fact]
    public async Task Persistence_failure_issues_no_session_and_sends_the_browser_to_the_error_page()
    {
        using var factory = new OidcRuntimeFactory();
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
}
