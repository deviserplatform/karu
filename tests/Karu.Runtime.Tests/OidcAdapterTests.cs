using System.Text.Json;
using Karu.Runtime.Identity;

namespace Karu.Runtime.Tests;

/// <summary>add-oidc-sign-in 10.2: the identity adapter at sign-in (spec identity-provider "Identity adapter"), over the fixture
/// <c>oidc-adapter</c> whose extension project <c>OidcAdapter.Extensions</c> holds MapGroups, MapRoot and ThrowingMap; the copy's
/// <c>claimMapping</c> selects one.</summary>
public class OidcAdapterTests
{
    private const string Fixture = "oidc-adapter";

    internal static Action<string> Select(string adapter) => model =>
    {
        var file = Path.Combine(model, "infra", "identity.yaml");
        File.WriteAllText(file, File.ReadAllText(file).Replace("claimMapping: MapGroups", "claimMapping: " + adapter));
    };

    private static string[] Roles(JsonElement session) =>
        [.. session.GetProperty("user").GetProperty("roles").EnumerateArray().Select(r => r.GetString()!)];

    private static TestClaims Claims(string subject, string group, params string[] extra)
    {
        var claims = TestClaims.For(subject, "Una", "una@example.test", roles: ["Sales"]); // the roles claim is ignored with an adapter
        return claims with { Extra = [.. claims.Extra!, new("groups", group), .. extra.Select(e => new System.Security.Claims.Claim("mail", e))] };
    }

    [Fact]
    public async Task Adapter_maps_groups_to_roles_name_and_email()
    {
        using var factory = new OidcRuntimeFactory(fixture: Fixture);
        using var client = factory.Plain();
        var (_, cookie) = await factory.SignIn(client, Claims("u-1", "g-42", "mapped@example.test"));
        var session = await factory.Session(client, cookie);
        const string subject = "oidc:" + TestClaims.Iss + "|u-1";
        Assert.Equal(["Manager"], Roles(session));
        Assert.Equal(["Manager"], factory.StoredRoles(subject)); // not Sales: the roles claim is replaced
        Assert.Equal("Mapped Una", session.GetProperty("user").GetProperty("name").GetString());
        var user = factory.Users.Find(subject)!;
        Assert.Equal(("Mapped Una", "mapped@example.test"), (user.DisplayName, user.Email));
    }

    [Fact]
    public async Task Adapter_gets_issuer_subject_and_every_token_claim()
    {
        using var factory = new OidcRuntimeFactory(fixture: Fixture);
        using var client = factory.Plain();
        var (_, cookie) = await factory.SignIn(client, Claims("u-2", "g-42"));
        Assert.NotNull(cookie);
        // MapGroups reads "groups" and "name" from the claims it was handed and the display name proves "name" arrived.
        Assert.Equal("Mapped Una", (await factory.Session(client, cookie)).GetProperty("user").GetProperty("name").GetString());
        Assert.Equal(["Manager"], factory.StoredRoles("oidc:" + TestClaims.Iss + "|u-2"));
    }

    [Fact]
    public async Task A_group_the_adapter_does_not_know_gives_no_role()
    {
        using var factory = new OidcRuntimeFactory(fixture: Fixture);
        using var client = factory.Plain();
        var (_, cookie) = await factory.SignIn(client, Claims("u-3", "g-1"));
        Assert.Empty(Roles(await factory.Session(client, cookie)));
    }

    [Fact]
    public async Task Adapter_returning_an_undeclared_role_is_filtered_and_logged()
    {
        using var factory = new OidcRuntimeFactory(fixture: Fixture, prepare: Select("MapRoot"));
        using var client = factory.Plain();
        var (_, cookie) = await factory.SignIn(client, Claims("u-4", "g-42"));
        Assert.Equal(["Manager"], Roles(await factory.Session(client, cookie)));
        const string subject = "oidc:" + TestClaims.Iss + "|u-4";
        Assert.Equal(["Manager"], factory.StoredRoles(subject));
        var user = factory.Users.Find(subject)!;
        Assert.Equal($"Roles dropped at sign-in of user {user.Id}: Root", Assert.Single(factory.Logs.Messages, m => m.Contains("Roles dropped")));
    }

    [Fact]
    public async Task Adapter_that_throws_fails_the_sign_in_and_changes_nothing()
    {
        using var factory = new OidcRuntimeFactory(fixture: Fixture, prepare: Select("MapGroups"));
        using var client = factory.Plain();
        const string subject = "oidc:" + TestClaims.Iss + "|u-5";
        var (_, cookie) = await factory.SignIn(client, Claims("u-5", "g-42"));
        var before = factory.Users.Find(subject)!;
        Assert.Equal(["Manager"], factory.StoredRoles(subject));
        Assert.NotNull(cookie);

        // The same data under a runtime whose claimMapping is the throwing adapter (the model folder is shared).
        Select("ThrowingMap")(factory.ModelFolder);
        using var restarted = new OidcRuntimeFactory(fixture: Fixture, existing: factory);
        using var client2 = restarted.Plain();
        var (response, cookie2) = await restarted.SignIn(client2, Claims("u-5", "g-42secret", "other@example.test"));
        Assert.Equal(System.Net.HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/?signInError=1", response.Headers.Location!.OriginalString);
        Assert.Null(cookie2);
        Assert.False(response.Headers.Contains("Set-Cookie"));
        var after = restarted.Users.Find(subject)!;
        Assert.Equal((before.Id, before.DisplayName, before.Email, before.LastSeenAt), (after.Id, after.DisplayName, after.Email, after.LastSeenAt));
        Assert.Equal(["Manager"], restarted.StoredRoles(subject));
        var warning = Assert.Single(restarted.Logs.Messages, m => m.Contains("Identity adapter"));
        Assert.Contains("OidcAdapter.Extensions.ThrowingMap", warning);
        Assert.Contains("InvalidOperationException", warning);
        Assert.DoesNotContain(restarted.Logs.Messages, m => m.Contains("g-42secret") || m.Contains("other@example.test"));
    }

    [Fact]
    public async Task Adapter_that_throws_for_a_new_user_stores_no_user()
    {
        using var factory = new OidcRuntimeFactory(fixture: Fixture, prepare: Select("ThrowingMap"));
        using var client = factory.Plain();
        var (response, cookie) = await factory.SignIn(client, Claims("u-6", "g-secret-6"));
        Assert.Equal("/?signInError=1", response.Headers.Location!.OriginalString);
        Assert.Null(cookie);
        Assert.Null(factory.Users.Find("oidc:" + TestClaims.Iss + "|u-6"));
        Assert.Equal(JsonValueKind.Null, (await factory.Session(client, null)).GetProperty("user").ValueKind);
        Assert.DoesNotContain(factory.Logs.Messages, m => m.Contains("g-secret-6"));
    }
}
