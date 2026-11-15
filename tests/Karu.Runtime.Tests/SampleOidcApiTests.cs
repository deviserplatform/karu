using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Karu.Data.Approvals;
using Karu.Data.Platform;
using Karu.Data.Providers;
using Karu.Runtime.Identity;
using Microsoft.Extensions.DependencyInjection;

namespace Karu.Runtime.Tests;

/// <summary>add-oidc-sign-in group 11 over copies of the real sample (D13): approvals "Provider Manager approves" (test scheme, SQLite and
/// PostgreSQL), identity-provider "Default is the dev identity" and "Missing secret".</summary>
public sealed class SampleOidcApiTests
{
    private const string Data = "/api/data/catalogue";

    /// <summary>A path below tests/Karu.Runtime.Tests/fixtures that <see cref="TestSupport.CopyFixture"/> resolves to samples/backoffice, so
    /// <see cref="OidcRuntimeFactory"/> runs over a copy of the sample (it ships its migrations, so none are generated).</summary>
    public const string SampleFixture = "../../../samples/backoffice";

    internal static OidcRuntimeFactory Sample(bool postgres = false) =>
        new(postgres: postgres, fixture: SampleFixture, prepare: ExtensionFixture.SourcesBeforeBuild);

    [Fact] public Task Provider_Manager_approves_on_sqlite() => ProviderManagerApproves(false);

    [PostgresFact] public Task Provider_Manager_approves_on_postgresql() => ProviderManagerApproves(true);

    private static async Task<JsonElement> Body(HttpResponseMessage r, HttpStatusCode expected)
    {
        var text = await r.Content.ReadAsStringAsync();
        Assert.True(r.StatusCode == expected, $"{r.RequestMessage?.Method} {r.RequestMessage?.RequestUri}: {(int)r.StatusCode} {text}");
        return text.Length == 0 ? default : JsonDocument.Parse(text).RootElement.Clone();
    }

    private static async Task ProviderManagerApproves(bool postgres)
    {
        using var factory = Sample(postgres);
        using var client = factory.Plain();
        var manager = await OidcAntiforgeryTests.Open(factory, client, "manager-1", "Manager", "Sales");
        // the sample lets only Manager create a Product (the spec names a Sales user), so another provider user creates it
        var creator = await OidcAntiforgeryTests.Open(factory, client, "creator-1", "Manager", "Sales");
        var session = await factory.Session(client, manager.SessionCookie);
        Assert.Equal("oidc", session.GetProperty("identity").GetString());
        Assert.Equal(new[] { "Manager" , "Sales" }, factory.StoredRoles("oidc:" + TestClaims.Iss + "|manager-1"));

        Task<HttpResponseMessage> Post(OidcAntiforgeryTests.Browser who, string path, object body) =>
            OidcAntiforgeryTests.Call(client, HttpMethod.Post, path, who.Cookie, who.Token, body);

        var brand = (await Body(await Post(manager, $"{Data}/Brand", new { name = "Lumina" }), HttpStatusCode.Created)).GetProperty("id").GetInt64();
        var category = (await Body(await Post(manager, $"{Data}/Category", new { name = "Televisions" }), HttpStatusCode.Created)).GetProperty("id").GetInt64();
        var created = await Body(await Post(creator, $"{Data}/Product",
            new { sku = "OP-1", name = "Product OP-1", brand, category, price = "100.00", warrantyMonths = 12 }), HttpStatusCode.Created);
        var product = created.GetProperty("id").GetInt64();
        Assert.Equal("Draft", created.GetProperty("status").GetString());

        // the assignment is listed from the stored role
        var pending = await Body(await OidcAntiforgeryTests.Call(client, HttpMethod.Get, "/api/approvals/pending", manager.Cookie, null), HttpStatusCode.OK);
        var item = Assert.Single(pending.GetProperty("items").EnumerateArray());
        Assert.Equal("Catalogue.ProductApproval", item.GetProperty("definition").GetString());
        Assert.Equal(product, item.GetProperty("recordId").GetInt64());

        await Body(await Post(manager, $"/api/approvals/{item.GetProperty("assignmentId").GetInt64()}/decision",
            new { decision = "Approved", comment = "Looks good" }), HttpStatusCode.OK);

        var after = await Body(await OidcAntiforgeryTests.Call(client, HttpMethod.Get, $"{Data}/Product/{product}", manager.Cookie, null), HttpStatusCode.OK);
        Assert.Equal("Active", after.GetProperty("status").GetString()); // PublishProduct ran
        var managerUser = factory.Users.Find("oidc:" + TestClaims.Iss + "|manager-1")!;
        var provider = factory.Services.GetRequiredService<ActiveDataSource>().Provider;
        using var c = provider.Connections.Open();
        using var t = provider.BeginReadTransaction(c);
        var audit = new ApprovalAuditWriter(provider).ReadForRequest(c, t, item.GetProperty("requestId").GetInt64()).Select(a => a.Entry).ToArray();
        var decided = audit.Single(a => a.Action == "Decided");
        Assert.Equal(managerUser.Id, decided.ActorId);
        Assert.Equal("User", decided.ActorKind);
        Assert.Equal("Looks good", decided.Comment);
        Assert.Equal("System", audit.Single(a => a.Action == "CommandExecuted").ActorKind);
    }

    [Fact]
    public async Task Default_is_the_dev_identity_and_needs_no_provider_values()
    {
        var model = TestSupport.CopyBackoffice();
        ExtensionFixture.SourcesBeforeBuild(model);
        TestSupport.Migrate(model);
        using var secrets = EmptyHome();
        using var env = IdentityTestSupport.Env(settings: false);
        var logs = new CapturingLoggerProvider();
        var (app, client) = await IdentityTestSupport.Start(model, "Development", null, logs);
        await using var _ = app;
        using var __ = client;
        var session = await IdentityTestSupport.Session(client);
        Assert.Equal("dev", session.GetProperty("identity").GetString());
        Assert.Equal(7, session.GetProperty("devUsers").GetArrayLength());
        using var signIn = await client.GetAsync("/auth/sign-in");
        Assert.Equal(HttpStatusCode.NotFound, signIn.StatusCode); // not mapped without the provider identity
        using var post = await client.PostAsJsonAsync("/api/session", new { user = "manager.dev" });
        Assert.Equal(HttpStatusCode.OK, post.StatusCode);
        Assert.DoesNotContain(logs.Messages, m => m.Contains("KARU709"));
    }

    [Fact]
    public void Missing_secret_stops_the_sample_with_KARU709_at_clientSecret()
    {
        var model = TestSupport.CopyBackoffice(); // not migrated: the settings check comes first
        using var secrets = EmptyHome();
        using var env = IdentityTestSupport.Env(settings: true, secret: false);
        var ex = IdentityTestSupport.Refused(model, "Development", "oidc");
        Assert.Equal(2, ex.Messages.Count);
        Assert.StartsWith("infra/identity.yaml:18:", ex.Messages[0]);
        Assert.EndsWith(": error KARU709: provider needs 'clientSecret' from the environment variable KARU_OIDC_CLIENT_SECRET, which is not set; "
            + "set it in the environment, or in Development run dotnet user-secrets set KARU_OIDC_CLIENT_SECRET <value> --id karu-backoffice.", ex.Messages[0]);
        Assert.DoesNotContain(ex.Messages, m => m.Contains(IdentityTestSupport.Authority) || m.Contains(IdentityTestSupport.ClientId));
    }

    /// <summary>A temp HOME without a user secrets store, so the developer's own secrets never leak into the run.</summary>
    internal static IDisposable EmptyHome()
    {
        var home = TestSupport.NewTempDir();
        return TestSupport.SetEnv(("HOME", home), ("APPDATA", home), ("USERPROFILE", home), ("DOTNET_USER_SECRETS_FALLBACK_DIR", null));
    }
}
