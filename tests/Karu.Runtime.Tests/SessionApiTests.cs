using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Karu.Runtime.Tests;

/// <summary>The development session and the 401 gate on fixtures/catalogue-access in Development (tasks 10.1, 10.2;
/// spec access-control "Session endpoints", "Callers without a user").</summary>
public class SessionApiTests(AccessRuntimeFactory factory) : IClassFixture<AccessRuntimeFactory>
{
    private HttpClient NoCookies() => factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });

    private static async Task<JsonElement> Json(HttpResponseMessage r) =>
        JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement;

    private static string SetCookie(HttpResponseMessage r) =>
        Assert.Single(r.Headers.GetValues("Set-Cookie"), c => c.StartsWith(DevIdentity.CookieName + "=", StringComparison.Ordinal));

    private static HttpRequestMessage WithCookie(HttpMethod method, string url, string user)
    {
        var m = new HttpRequestMessage(method, url);
        m.Headers.Add("Cookie", $"{DevIdentity.CookieName}={user}");
        return m;
    }

    [Fact]
    public async Task Sign_in_sets_an_http_only_strict_cookie_and_the_session_returns_the_user()
    {
        var client = NoCookies();
        var r = await client.PostAsJsonAsync("/api/session", new { user = "manager.dev" });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var body = await Json(r);
        Assert.True(body.GetProperty("accessChecks").GetBoolean());
        Assert.Equal("""{"name":"manager.dev","roles":["Manager","Sales"]}""", body.GetProperty("user").GetRawText());
        Assert.Equal("dev", body.GetProperty("identity").GetString());
        Assert.Equal(6, body.GetProperty("devUsers").GetArrayLength());

        var cookie = SetCookie(r);
        var parts = cookie.Split(';', StringSplitOptions.TrimEntries);
        Assert.Equal($"{DevIdentity.CookieName}=manager.dev", parts[0]);
        Assert.Contains("httponly", parts, StringComparer.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", parts, StringComparer.OrdinalIgnoreCase);
        Assert.Contains("path=/", parts, StringComparer.OrdinalIgnoreCase);

        var again = await client.SendAsync(WithCookie(HttpMethod.Get, "/api/session", "manager.dev"));
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.Equal(body.GetRawText(), (await Json(again)).GetRawText());
    }

    [Fact]
    public async Task Session_without_cookie_lists_the_dev_users_in_file_order()
    {
        var r = await NoCookies().GetAsync("/api/session");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var body = await Json(r);
        Assert.True(body.GetProperty("accessChecks").GetBoolean());
        Assert.Equal("dev", body.GetProperty("identity").GetString());
        Assert.Equal(JsonValueKind.Null, body.GetProperty("user").ValueKind);
        Assert.Equal(["sales.dev", "warehouse.dev", "support.dev", "manager.dev", "finance.dev", "admin.dev"],
            body.GetProperty("devUsers").EnumerateArray().Select(u => u.GetProperty("name").GetString()!).ToArray());
        Assert.Equal("""{"name":"admin.dev","roles":["Admin","Manager"]}""", body.GetProperty("devUsers")[5].GetRawText());
    }

    [Fact]
    public async Task Unknown_dev_user_is_422_unknownUser_on_user_and_sets_no_cookie()
    {
        var r = await NoCookies().PostAsJsonAsync("/api/session", new { user = "boss.dev" });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, r.StatusCode);
        var e = Assert.Single((await Json(r)).GetProperty("errors").EnumerateArray());
        Assert.Equal("user", e.GetProperty("field").GetString());
        Assert.Equal("unknownUser", e.GetProperty("code").GetString());
        Assert.Contains("boss.dev", e.GetProperty("message").GetString());
        Assert.False(r.Headers.Contains("Set-Cookie"));
    }

    [Fact]
    public async Task Missing_user_is_422_required_and_malformed_body_is_400()
    {
        var missing = await NoCookies().PostAsJsonAsync("/api/session", new { name = "manager.dev" });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, missing.StatusCode);
        var e = Assert.Single((await Json(missing)).GetProperty("errors").EnumerateArray());
        Assert.Equal("user", e.GetProperty("field").GetString());
        Assert.Equal("required", e.GetProperty("code").GetString());

        var bad = await NoCookies().PostAsync("/api/session", new StringContent("{nope", null, "application/json"));
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        Assert.Equal("malformedJson", (await Json(bad)).GetProperty("errors")[0].GetProperty("code").GetString());
    }

    [Fact]
    public async Task Sign_out_is_204_and_clears_the_user()
    {
        var client = factory.CreateClient(); // keeps cookies
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/session", new { user = "sales.dev" })).StatusCode);
        Assert.Equal("sales.dev", (await Json(await client.GetAsync("/api/session"))).GetProperty("user").GetProperty("name").GetString());
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/data/catalogue/Product")).StatusCode);

        var r = await client.DeleteAsync("/api/session");
        Assert.Equal(HttpStatusCode.NoContent, r.StatusCode);
        Assert.Contains("expires=", SetCookie(r), StringComparison.OrdinalIgnoreCase);

        Assert.Equal(JsonValueKind.Null, (await Json(await client.GetAsync("/api/session"))).GetProperty("user").ValueKind);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/data/catalogue/Product")).StatusCode);
    }

    [Theory]
    [InlineData("/api/data/catalogue/Product")]
    [InlineData("/api/data/catalogue/Product/1")]
    [InlineData("/api/list/catalogue/ProductList")]
    [InlineData("/api/query/catalogue/AllProducts")]
    [InlineData("/api/lookup/catalogue/Brand")]
    [InlineData("/api/metadata")]
    [InlineData("/api/nope")]
    public async Task No_session_is_401_unauthenticated(string url)
    {
        var r = await NoCookies().GetAsync(url);
        Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
        Assert.True(r.Headers.Contains("X-Karu-Model-Commit"));
        var e = Assert.Single((await Json(r)).GetProperty("errors").EnumerateArray());
        Assert.Equal(JsonValueKind.Null, e.GetProperty("field").ValueKind);
        Assert.Equal("unauthenticated", e.GetProperty("code").GetString());
        Assert.Equal("Sign in to use this application.", e.GetProperty("message").GetString());
    }

    [Fact]
    public async Task No_session_cannot_create()
    {
        var r = await NoCookies().PostAsJsonAsync("/api/data/catalogue/Brand", new { name = "Lumina" });
        Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
    }

    [Fact]
    public async Task Cookie_naming_no_dev_user_is_no_session()
    {
        var r = await NoCookies().SendAsync(WithCookie(HttpMethod.Get, "/api/data/catalogue/Product", "boss.dev"));
        Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
        var s = await NoCookies().SendAsync(WithCookie(HttpMethod.Get, "/api/session", "boss.dev"));
        Assert.Equal(JsonValueKind.Null, (await Json(s)).GetProperty("user").ValueKind);
    }

    [Theory]
    [InlineData("/api/data/catalogue/Product")]
    [InlineData("/api/list/catalogue/ProductList")]
    [InlineData("/api/metadata")]
    public async Task Signed_in_user_passes_the_gate(string url)
    {
        var r = await NoCookies().SendAsync(WithCookie(HttpMethod.Get, url, "manager.dev"));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
    }

    [Fact]
    public async Task Session_endpoints_stay_open_without_a_session()
    {
        var client = NoCookies();
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/session")).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await client.PostAsJsonAsync("/api/session", new { user = "nobody" })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync("/api/session")).StatusCode);
    }

    [Fact]
    public void Model_with_roles_does_not_log_the_access_checks_off_warning() =>
        Assert.DoesNotContain(factory.Logs.Messages, m => m.Contains(RuntimeHost.NoRolesWarning));
}

/// <summary>A model without roles (fixtures/catalogue-ui): access checks off (spec access-control "No roles",
/// "Access checks off").</summary>
public class NoRolesSessionTests(NoRolesRuntimeFactory factory) : IClassFixture<NoRolesRuntimeFactory>
{
    [Fact]
    public async Task Access_checks_off_session_is_empty()
    {
        var r = await factory.CreateClient().GetAsync("/api/session");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal("""{"accessChecks":false,"identity":null,"user":null,"devUsers":[]}""", await r.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Sign_in_without_dev_identity_is_404()
    {
        var r = await factory.CreateClient().PostAsJsonAsync("/api/session", new { user = "manager.dev" });
        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
        Assert.Equal("notFound", JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.GetProperty("errors")[0].GetProperty("code").GetString());
        Assert.Equal(HttpStatusCode.NoContent, (await factory.CreateClient().DeleteAsync("/api/session")).StatusCode);
    }

    [Fact]
    public async Task No_roles_logs_the_warning_and_a_client_without_session_lists_and_creates()
    {
        Assert.Single(factory.Logs.Messages, m => m == RuntimeHost.NoRolesWarning);
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/metadata")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/data/catalogue/Product")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/list/catalogue/ProductList")).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync("/api/data/catalogue/Brand", new { name = "NoRoles brand" })).StatusCode);
    }
}
