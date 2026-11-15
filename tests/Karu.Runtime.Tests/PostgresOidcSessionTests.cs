using System.Net;
using System.Text.Json;

namespace Karu.Runtime.Tests;

/// <summary>add-oidc-sign-in 9.2 on PostgreSQL: sign-in persistence through the test provider scheme (stored roles replaced,
/// roles filtered, persistence failure issues no session) over a fresh schema.</summary>
public class PostgresOidcSessionTests
{
    private const string Subject = "oidc:" + TestClaims.Iss + "|pg-1";

    [PostgresFact]
    public async Task Postgres_sign_in_stores_the_user_and_the_filtered_roles()
    {
        using var factory = new OidcRuntimeFactory(postgres: true);
        using var client = factory.Plain();
        var (_, cookie) = await factory.SignIn(client, TestClaims.For("pg-1", "Pia", "pia@example.test", ["Manager", "Auditor", "Sales", "System"]));
        Assert.NotNull(cookie);
        Assert.Equal(["Manager", "Sales"], factory.StoredRoles(Subject).Order(StringComparer.Ordinal));
        var user = factory.Users.Find(Subject)!;
        Assert.Equal(("Pia", "pia@example.test"), (user.DisplayName, user.Email));
        var session = await factory.Session(client, cookie);
        Assert.Equal(["Sales", "Manager"], session.GetProperty("user").GetProperty("roles").EnumerateArray().Select(r => r.GetString()));
        using var data = await OidcRuntimeFactory.Send(client, HttpMethod.Get, OidcRuntimeFactory.Product, cookie);
        Assert.Equal(HttpStatusCode.OK, data.StatusCode);
        Assert.Contains(factory.Logs.Messages, m => m == $"Roles dropped at sign-in of user {user.Id}: Auditor, System");
    }

    [PostgresFact]
    public async Task Postgres_same_person_twice_is_one_user_with_the_new_roles()
    {
        using var factory = new OidcRuntimeFactory(postgres: true);
        using var client = factory.Plain();
        await factory.SignIn(client, TestClaims.For("pg-1", "Pia", roles: ["Manager", "Sales"]));
        var first = factory.Users.Find(Subject)!;
        await factory.SignIn(client, TestClaims.For("pg-1", "Pia", roles: ["Sales"]));
        var second = factory.Users.Find(Subject)!;
        Assert.Equal((first.Id, first.FirstSeenAt), (second.Id, second.FirstSeenAt));
        Assert.Equal(["Sales"], factory.StoredRoles(Subject));
    }

    [PostgresFact]
    public async Task Postgres_persistence_failure_issues_no_session()
    {
        using var factory = new OidcRuntimeFactory(postgres: true);
        using var client = factory.Plain();
        factory.BreakPersistence();
        var (response, cookie) = await factory.SignIn(client, TestClaims.For("pg-1", "Pia", roles: ["Sales"]));
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/?signInError=1", response.Headers.Location!.OriginalString);
        Assert.Null(cookie);
        Assert.Null(factory.Users.Find(Subject));
        Assert.Equal(JsonValueKind.Null, (await factory.Session(client, null)).GetProperty("user").ValueKind);
    }

    [PostgresFact]
    public async Task Postgres_no_role_signs_in_and_data_is_forbidden()
    {
        using var factory = new OidcRuntimeFactory(postgres: true);
        using var client = factory.Plain();
        var (_, cookie) = await factory.SignIn(client, TestClaims.For("pg-1", "Pia"));
        using var data = await OidcRuntimeFactory.Send(client, HttpMethod.Get, OidcRuntimeFactory.Product, cookie);
        Assert.Equal(HttpStatusCode.Forbidden, data.StatusCode);
        Assert.Empty(factory.StoredRoles(Subject));
    }
}
