using System.Net;
using Karu.Runtime.Identity;

namespace Karu.Runtime.Tests;

/// <summary>add-oidc-sign-in 10.3: spec identity-provider "Values never printed" (design D10): the client secret and a token string
/// appear in no log line, response body or header across startup, a sign-in, a failed sign-in, a refused call and a 500.</summary>
public class OidcLeakTests
{
    private const string FakeToken = "eyJhbGciOiJSUzI1NiJ9.fake-payload.fake-signature";

    [Fact]
    public async Task Secret_and_token_appear_in_no_log_body_or_header()
    {
        using var factory = new OidcRuntimeFactory(); // startup is logged by the capturing provider from here on
        using var client = factory.Plain();
        var seen = new List<string>();

        async Task Record(HttpResponseMessage response)
        {
            seen.Add(response.ToString()); // status line and every header of the response
            seen.Add(await response.Content.ReadAsStringAsync());
        }

        // a sign-in carrying a token-looking claim, then a call as that session
        var claims = TestClaims.For("u-1", "Una", "una@example.test", ["Manager"]);
        var (signedIn, cookie) = await factory.SignIn(client, claims with
        {
            Extra = [.. claims.Extra!, new("id_token", FakeToken), new("access_token", FakeToken)],
        });
        await Record(signedIn);
        Assert.NotNull(cookie);
        using (var ok = await OidcRuntimeFactory.Send(client, HttpMethod.Get, OidcRuntimeFactory.Product, cookie)) { Assert.Equal(HttpStatusCode.OK, ok.StatusCode); await Record(ok); }
        var session = await OidcRuntimeFactory.Send(client, HttpMethod.Get, "/api/session", cookie);
        await Record(session);

        // a failed sign-in (no subject) whose claims carry the token
        var (failed, failedCookie) = await factory.SignIn(client, claims with { Subject = "", Extra = [.. claims.Extra!, new("id_token", FakeToken)] });
        Assert.Null(failedCookie);
        Assert.Equal("/?signInError=1", failed.Headers.Location!.OriginalString);
        await Record(failed);

        // refused calls: no session (401) and no antiforgery token (400)
        using (var refused = await client.GetAsync(OidcRuntimeFactory.Product)) { Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode); await Record(refused); }
        var token = OidcRuntimeFactory.CookieOf(session, Antiforgery.CookieName);
        using (var noToken = await OidcRuntimeFactory.Send(client, HttpMethod.Post, "/api/data/catalogue/Brand", cookie + "; " + token, new { name = "Acme" }))
        { Assert.Equal(HttpStatusCode.BadRequest, noToken.StatusCode); await Record(noToken); }

        // a 500: the product table is gone
        TestSupport.Sql(factory.ModelFolder, "DROP TABLE catalogue_product");
        using (var broken = await OidcRuntimeFactory.Send(client, HttpMethod.Get, OidcRuntimeFactory.Product, cookie))
        { Assert.Equal(HttpStatusCode.InternalServerError, broken.StatusCode); await Record(broken); }

        var logs = factory.Logs.Messages;
        Assert.NotEmpty(logs);
        Assert.Contains(logs, m => m.Contains("signed in")); // the sign-in was logged, without values
        foreach (var value in new[] { IdentityTestSupport.Secret, FakeToken, "fake-payload", "fake-signature" })
        {
            Assert.DoesNotContain(logs, m => m.Contains(value));
            Assert.DoesNotContain(seen, s => s.Contains(value));
        }
    }
}
