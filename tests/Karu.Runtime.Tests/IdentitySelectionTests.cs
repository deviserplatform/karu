using Microsoft.Extensions.Logging;
using Microsoft.AspNetCore.Builder;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Karu.Metamodel.Infra;
using Karu.Runtime.Identity;

namespace Karu.Runtime.Tests;

/// <summary>Which identity runs (add-oidc-sign-in group 8.1; spec identity-provider "Which identity runs in Development" and
/// "Only the provider outside Development").</summary>
public class IdentitySelectionTests
{
    private static string Dev => DevIdentity.RefusedMessage;

    private static IdentityDef Declared(bool dev, bool provider) => new(
        dev ? [new DevUserDef("a.dev", ["Sales"])] : [],
        provider ? new IdentityProviderDef(new("authority", SettingSource.Setting, "A:B"), new("clientId", SettingSource.Setting, "A:C"),
            new("clientSecret", SettingSource.Secret, "S"), IdentityProviderDef.DefaultScopes, "roles", "name", null) : null);

    [Theory]
    [InlineData(true, true, null, true, IdentityMode.Dev)]
    [InlineData(true, false, null, true, IdentityMode.Dev)]
    [InlineData(false, true, null, true, IdentityMode.Oidc)]
    [InlineData(true, true, "oidc", true, IdentityMode.Oidc)]
    [InlineData(true, true, "dev", true, IdentityMode.Dev)]
    [InlineData(false, true, "oidc", false, IdentityMode.Oidc)]
    [InlineData(false, true, null, false, IdentityMode.Oidc)]
    public void Select_picks_the_declared_identity(bool dev, bool provider, string? choice, bool development, IdentityMode expected) =>
        Assert.Equal(expected, IdentityStartup.Select(Declared(dev, provider), choice, development));

    [Fact]
    public void Select_without_identity_is_none_unless_roles_need_a_provider_in_production()
    {
        Assert.Equal(IdentityMode.None, IdentityStartup.Select(null, null, true, accessChecks: false));
        Assert.Equal(IdentityMode.None, IdentityStartup.Select(null, null, false, accessChecks: false));
        Assert.Equal(IdentityMode.None, IdentityStartup.Select(null, null, true));
        var ex = Assert.Throws<RuntimeStartupException>(() => IdentityStartup.Select(null, null, false));
        Assert.Equal((2, IdentityStartup.ProviderRequiredMessage), (ex.ExitCode, Assert.Single(ex.Messages)));
    }

    [Theory]
    [InlineData(true, false, "oidc", true, "--identity oidc needs a provider in infra/identity.yaml.")]
    [InlineData(false, true, "dev", true, "--identity dev needs devIdentity in infra/identity.yaml.")]
    [InlineData(true, true, "saml", true, "--identity takes dev or oidc, not 'saml'.")]
    [InlineData(true, true, "OIDC", true, "--identity takes dev or oidc, not 'OIDC'.")]
    [InlineData(false, true, "dev", false, "--identity dev runs in Development only.")]
    [InlineData(true, true, "dev", false, "--identity dev runs in Development only.")]
    public void Select_refuses_with_the_spec_message_and_exit_2(bool dev, bool provider, string choice, bool development, string message)
    {
        var ex = Assert.Throws<RuntimeStartupException>(() => IdentityStartup.Select(Declared(dev, provider), choice, development));
        Assert.Equal(2, ex.ExitCode);
        Assert.Equal(message, Assert.Single(ex.Messages));
    }

    [Fact]
    public void Options_read_the_argument_before_the_environment()
    {
        string? Env(string n) => n switch { "KARU_MODEL" => "m", "KARU_IDENTITY" => "oidc", _ => null };
        Assert.Equal("oidc", RuntimeOptions.Parse([], Env).Identity);
        Assert.Equal("dev", RuntimeOptions.Parse(["--identity", "dev"], Env).Identity);
        Assert.Equal("dev", RuntimeOptions.Parse(["--identity=dev"], Env).Identity);
        Assert.Null(RuntimeOptions.Parse([], n => n == "KARU_MODEL" ? "m" : null).Identity);
        Assert.Equal(2, Assert.Throws<RuntimeStartupException>(() => RuntimeOptions.Parse(["--identity"], Env)).ExitCode);
    }

    [Fact]
    public async Task Default_is_the_dev_identity_with_the_provider_declared_and_unset()
    {
        var model = IdentityTestSupport.Model("oidc-and-dev");
        using var env = IdentityTestSupport.Env();
        var (app, client) = await IdentityTestSupport.Start(model, "Development");
        await using var _ = app; using var __ = client;
        var session = await IdentityTestSupport.Session(client);
        Assert.Equal("dev", session.GetProperty("identity").GetString());
        Assert.Equal(6, session.GetProperty("devUsers").GetArrayLength());
        using var signIn = await client.GetAsync("/auth/sign-in");
        Assert.Equal(HttpStatusCode.NotFound, signIn.StatusCode);
        using var post = await client.PostAsJsonAsync("/api/session", new { user = "manager.dev" });
        Assert.Equal(HttpStatusCode.OK, post.StatusCode);
    }

    [Fact]
    public async Task Provider_selected_has_no_dev_users_and_no_dev_sign_in()
    {
        var model = IdentityTestSupport.Model("oidc-and-dev");
        using var env = IdentityTestSupport.Env(settings: true);
        var (app, client) = await IdentityTestSupport.Start(model, "Development", "oidc");
        await using var _ = app; using var __ = client;
        var session = await IdentityTestSupport.Session(client);
        Assert.Equal("""{"accessChecks":true,"identity":"oidc","user":null,"devUsers":[]}""", session.GetRawText());
        using var post = await client.PostAsJsonAsync("/api/session", new { user = "manager.dev" });
        Assert.Equal(HttpStatusCode.NotFound, post.StatusCode);
        Assert.False(post.Headers.Contains("Set-Cookie"));
        Assert.Equal("notFound", JsonDocument.Parse(await post.Content.ReadAsStringAsync()).RootElement.GetProperty("errors")[0].GetProperty("code").GetString());
        // Until group 9 registers the provider's scheme nobody has a session: every /api call is 401.
        using var data = await client.GetAsync("/api/metadata");
        Assert.Equal(HttpStatusCode.Unauthorized, data.StatusCode);
        // The dev cookie is not honoured: the dev scheme does not exist in this mode.
        using var cookie = new HttpRequestMessage(HttpMethod.Get, "/api/data/catalogue/Product");
        cookie.Headers.Add("Cookie", "karu_dev_user=manager.dev");
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(cookie)).StatusCode);
    }

    [Fact]
    public void Undeclared_choice_is_refused_with_the_spec_text()
    {
        var model = IdentityTestSupport.Model("catalogue-access");
        using var env = IdentityTestSupport.Env(identity: "oidc");
        Assert.Equal("--identity oidc needs a provider in infra/identity.yaml.", Assert.Single(IdentityTestSupport.Refused(model, "Development").Messages));
    }

    [Fact]
    public void Unknown_value_is_refused()
    {
        var model = IdentityTestSupport.Model("oidc-and-dev");
        using var env = IdentityTestSupport.Env();
        Assert.Equal("--identity takes dev or oidc, not 'saml'.", Assert.Single(IdentityTestSupport.Refused(model, "Development", "saml").Messages));
    }

    [Fact]
    public async Task The_argument_wins_over_the_environment_variable()
    {
        var model = IdentityTestSupport.Model("oidc-and-dev");
        using var env = IdentityTestSupport.Env(identity: "oidc"); // would need the provider values, which are unset
        var options = RuntimeOptions.Parse(["--identity", "dev", "--model", model], Environment.GetEnvironmentVariable);
        Assert.Equal("dev", options.Identity);
        await using var app = RuntimeHost.Build(options, ["--environment", "Development", "--urls", "http://127.0.0.1:0"], b => b.ClearProviders());
        await app.StartAsync();
        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
        Assert.Equal("dev", (await IdentityTestSupport.Session(client)).GetProperty("identity").GetString());
        // and without the argument the variable is taken: the provider runs and needs its values
        var fromEnv = RuntimeOptions.Parse(["--model", model], Environment.GetEnvironmentVariable);
        Assert.Equal("oidc", fromEnv.Identity);
        var ex = Assert.Throws<RuntimeStartupException>(() => RuntimeHost.Build(fromEnv, ["--environment", "Development"], b => b.ClearProviders()));
        Assert.Contains(ex.Messages, m => m.Contains("KARU709"));
    }

    [Theory]
    [InlineData("catalogue-access", null)]       // roles, devIdentity only
    [InlineData("oidc-and-dev", "oidc")]         // both declared, provider asked for
    [InlineData("oidc-and-dev", null)]
    public void Dev_identity_declared_in_production_is_refused_before_anything_else(string fixture, string? choice)
    {
        var model = IdentityTestSupport.Model(fixture);
        using var env = IdentityTestSupport.Env(settings: true);
        Assert.Equal(DevIdentity.RefusedMessage, Assert.Single(IdentityTestSupport.Refused(model, "Production", choice).Messages));
    }

    [Fact]
    public async Task Provider_only_model_starts_in_production_as_oidc()
    {
        var model = IdentityTestSupport.Model("oidc");
        using var env = IdentityTestSupport.Env(settings: true);
        // Outside Development the handler requires an https authority (add-oidc-sign-in D9, RequireHttpsMetadata).
        using var https = TestSupport.SetEnv(("Identity__Authority", "https://idp.example.test"));
        var (app, client) = await IdentityTestSupport.Start(model, "Production");
        await using var _ = app; using var __ = client;
        Assert.Equal("""{"accessChecks":true,"identity":"oidc","user":null,"devUsers":[]}""", (await IdentityTestSupport.Session(client)).GetRawText());
        using var post = await client.PostAsJsonAsync("/api/session", new { user = "manager.dev" });
        Assert.Equal(HttpStatusCode.NotFound, post.StatusCode);
    }

    [Fact]
    public void Dev_identity_asked_for_in_production_is_refused()
    {
        var model = IdentityTestSupport.Model("oidc");
        using var env = IdentityTestSupport.Env(settings: true);
        Assert.Equal("--identity dev runs in Development only.", Assert.Single(IdentityTestSupport.Refused(model, "Production", "dev").Messages));
    }

    [Fact]
    public void Model_without_roles_starts_without_an_identity_in_production()
    {
        var model = IdentityTestSupport.Model("catalogue-ui");
        using var env = IdentityTestSupport.Env();
        using var app = IdentityTestSupport.Build(model, "Production");
        Assert.NotNull(app);
    }
}
