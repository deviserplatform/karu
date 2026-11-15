using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Web;
using Karu.Data.Migrations;
using Karu.Data.Sqlite;
using Karu.Runtime.Identity;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Karu.DevIdentityServer.Tests;

/// <summary>Spec dev-identity-server "Runtime signs in through the server" (add-oidc-sign-in group 12): the runtime over a copy of
/// samples/backoffice with <c>--identity oidc</c> (KARU_IDENTITY) and the development server on a loopback port; the browser legs
/// are followed by hand, carrying cookies in the Cookie header. The runtime's backchannel handler records the token request.</summary>
public sealed class RuntimeFullFlowTests : IAsyncLifetime
{
    private const string Secret = ServerFixture.Secret;
    private static readonly object EnvLock = new();
    private static readonly Regex Jwt = new(@"eyJ[A-Za-z0-9_-]+\.[A-Za-z0-9_-]+\.[A-Za-z0-9_-]*", RegexOptions.Compiled);
    private static readonly Regex ThreeSegments = new(@"^[A-Za-z0-9_-]+\.[A-Za-z0-9_-]+\.[A-Za-z0-9_-]*$", RegexOptions.Compiled);

    private Microsoft.AspNetCore.Builder.WebApplication _server = null!;
    private HttpClient _provider = null!;
    private Factory _runtime = null!;
    private string _temp = "";
    private readonly RecordingHandler _backchannel = new();

    public async Task InitializeAsync()
    {
        _temp = Path.Combine(Path.GetTempPath(), "karu-flow-" + Guid.NewGuid().ToString("N"));
        var model = Path.Combine(_temp, "backoffice");
        Copy(ServerFixture.Samples, model);
        var db = new SqliteProvider(Path.Combine(model, "data", "backoffice.db"));
        Directory.CreateDirectory(Path.Combine(model, "data"));
        Assert.True(new MigrationRunner(db).Migrate(Path.Combine(model, "migrations", "sqlite")).Succeeded);

        _server = DevServerHost.Build(new DevServerOptions(model, Secret, RedirectUri: "http://localhost/signin-oidc"),
            ["--environment", "Development", "--urls", "http://127.0.0.1:0"]);
        await _server.StartAsync();
        var authority = _server.Urls.First().TrimEnd('/');
        _provider = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }) { BaseAddress = new Uri(authority) };

        lock (EnvLock)
        {
            var saved = new Dictionary<string, string?>();
            foreach (var (k, v) in new (string, string?)[]
            {
                ("KARU_MODEL", model), ("KARU_DATABASE", null), ("KARU_WEB_ROOT", null), ("KARU_DATASOURCE", null), ("KARU_MODEL_COMMIT", "test"),
                ("KARU_IDENTITY", "oidc"), ("ASPNETCORE_ENVIRONMENT", null), ("DOTNET_ENVIRONMENT", null), ("Identity__Authority", authority),
                ("Identity__ClientId", "karu-dev"), ("KARU_OIDC_CLIENT_SECRET", Secret),
            })
            {
                saved[k] = Environment.GetEnvironmentVariable(k);
                Environment.SetEnvironmentVariable(k, v);
            }
            try
            {
                _runtime = new Factory(_backchannel);
                _ = _runtime.Server;
            }
            finally
            {
                foreach (var (k, v) in saved) Environment.SetEnvironmentVariable(k, v);
            }
        }
    }

    public async Task DisposeAsync()
    {
        _provider?.Dispose();
        _runtime?.Dispose();
        if (_server is not null) { await _server.StopAsync(); await _server.DisposeAsync(); }
        try { Directory.Delete(_temp, true); } catch (IOException) { }
    }

    /// <summary>The runtime's host: Karu.Runtime's global <c>Program</c> through WebApplicationFactory, the backchannel recording.</summary>
    private sealed class Factory(RecordingHandler backchannel) : WebApplicationFactory<global::Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Development");
            builder.ConfigureServices(services =>
                services.Configure<OpenIdConnectOptions>(OidcSession.OidcScheme, o => o.BackchannelHttpHandler = backchannel));
        }
    }

    private sealed record Recorded(Uri Uri, string Body, string? Authorization);

    private sealed class RecordingHandler() : DelegatingHandler(new HttpClientHandler())
    {
        public List<Recorded> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
            lock (Requests) Requests.Add(new Recorded(request.RequestUri!, body, request.Headers.Authorization?.ToString()));
            return await base.SendAsync(request, cancellationToken);
        }
    }

    private static void Copy(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var f in Directory.GetFiles(from)) File.Copy(f, Path.Combine(to, Path.GetFileName(f)));
        foreach (var d in Directory.GetDirectories(from))
            if (Path.GetFileName(d) != "data") Copy(d, Path.Combine(to, Path.GetFileName(d)));
    }

    /// <summary>Name=value pairs of the Set-Cookie headers, merged into a Cookie header value.</summary>
    private static string Merge(string? jar, HttpResponseMessage response)
    {
        var cookies = (jar ?? "").Split("; ", StringSplitOptions.RemoveEmptyEntries).Select(c => c.Split('=', 2)).ToDictionary(p => p[0], p => p[1]);
        if (response.Headers.TryGetValues("Set-Cookie", out var lines))
            foreach (var line in lines)
            {
                var pair = line.Split(';')[0].Split('=', 2);
                if (pair[1].Length == 0) cookies.Remove(pair[0]); else cookies[pair[0]] = pair[1];
            }
        return string.Join("; ", cookies.Select(c => c.Key + "=" + c.Value));
    }

    private static async Task<HttpResponseMessage> Get(HttpClient client, string path, string? cookie)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        if (!string.IsNullOrEmpty(cookie)) request.Headers.Add("Cookie", cookie);
        return await client.SendAsync(request);
    }

    private sealed record Browser(string Session, string Jar, List<string> Setters, List<string> Bodies, List<string> Locations);

    /// <summary>Follows the browser legs by hand: authorize redirect, the server's page, the posted user, the callback.</summary>
    private async Task<Browser> SignIn(string user)
    {
        var runtime = _runtime.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = false });
        List<string> setters = [], bodies = [], locations = [];
        string jar = "";
        void Seen(HttpResponseMessage r)
        {
            if (r.Headers.TryGetValues("Set-Cookie", out var s)) setters.AddRange(s);
            if (r.Headers.Location is { } l) locations.Add(l.ToString());
        }

        // 1. the app starts the sign-in: a redirect to the provider's authorize endpoint, with correlation and nonce cookies
        using var start = await Get(runtime, "/auth/sign-in?returnUrl=%2F", null);
        Seen(start);
        Assert.Equal(HttpStatusCode.Redirect, start.StatusCode);
        jar = Merge(jar, start);
        Assert.Contains(".AspNetCore.Correlation.", jar);
        var authorize = start.Headers.Location!;
        Assert.StartsWith(_provider.BaseAddress!.ToString().TrimEnd('/') + "/connect/authorize", authorize.ToString());
        var query = HttpUtility.ParseQueryString(authorize.Query);
        Assert.Equal("code", query["response_type"]);
        Assert.Equal("S256", query["code_challenge_method"]);
        Assert.Equal("http://localhost/signin-oidc", query["redirect_uri"]);

        // 2. the provider shows the sign-in page
        using var page = await Get(_provider, authorize.PathAndQuery, null);
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        Assert.Contains($"value=\"{user}\"", await page.Content.ReadAsStringAsync());

        // 3. the user is picked: a redirect to the app's callback with code and state
        var form = query.AllKeys.Where(k => k is not null).Select(k => new KeyValuePair<string, string>(k!, query[k]!)).Append(new("karu_user", user));
        using var picked = await _provider.PostAsync("/connect/authorize", new FormUrlEncodedContent(form));
        Assert.Equal(HttpStatusCode.Redirect, picked.StatusCode);
        var callback = picked.Headers.Location!;
        Assert.StartsWith("http://localhost/signin-oidc?", callback.ToString());
        var back = HttpUtility.ParseQueryString(callback.Query);
        Assert.False(string.IsNullOrEmpty(back["code"]));
        Assert.Equal(query["state"], back["state"]);

        // 4. the callback carries the correlation and nonce cookies; the runtime redeems the code and starts the session
        using var done = await Get(runtime, callback.PathAndQuery, jar);
        Seen(done);
        Assert.Equal(HttpStatusCode.Redirect, done.StatusCode);
        Assert.Equal("/", done.Headers.Location!.ToString());
        jar = Merge(jar, done);
        var session = jar.Split("; ").Single(c => c.StartsWith("karu_session=", StringComparison.Ordinal));
        bodies.Add(await done.Content.ReadAsStringAsync());
        return new Browser(session, jar, setters, bodies, locations);
    }

    [Fact]
    public async Task Manager_signs_in_through_the_server_and_the_session_names_the_user_and_roles()
    {
        var browser = await SignIn("manager.dev");
        var runtime = _runtime.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = false });

        using var session = await Get(runtime, "/api/session", browser.Session);
        var json = JsonDocument.Parse(await session.Content.ReadAsStringAsync()).RootElement;
        Assert.Equal("oidc", json.GetProperty("identity").GetString());
        Assert.Equal("manager.dev", json.GetProperty("user").GetProperty("name").GetString());
        // Kept roles follow the declaration order of app.yaml (Sales before Manager), not the token's order.
        Assert.Equal(["Sales", "Manager"], json.GetProperty("user").GetProperty("roles").EnumerateArray().Select(e => e.GetString()!).ToArray());
        Assert.Equal(0, json.GetProperty("devUsers").GetArrayLength()); // no dev user list in provider mode

        using var anonymous = await Get(runtime, "/api/data/catalogue/Product", null);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        using var signedIn = await Get(runtime, "/api/data/catalogue/Product", browser.Session);
        Assert.Equal(HttpStatusCode.OK, signedIn.StatusCode);

        // sign out: the session ends, the data is 401 again (the antiforgery token is read after sign-in, as the web app does)
        var token = browser.Session; // the session cookie alone is not enough for an unsafe call
        using var read = await Get(runtime, "/api/session", token);
        var xsrf = read.Headers.GetValues("Set-Cookie").Select(c => c.Split(';')[0]).Where(c => c.StartsWith("XSRF-TOKEN=", StringComparison.Ordinal)
            || c.StartsWith("karu_antiforgery=", StringComparison.Ordinal)).ToList();
        var cookie = string.Join("; ", [token, .. xsrf]);
        var header = xsrf.Single(c => c.StartsWith("XSRF-TOKEN=", StringComparison.Ordinal))["XSRF-TOKEN=".Length..];
        using var delete = new HttpRequestMessage(HttpMethod.Delete, "/api/session");
        delete.Headers.Add("Cookie", cookie);
        delete.Headers.Add("X-XSRF-TOKEN", Uri.UnescapeDataString(header));
        using var out_ = await runtime.SendAsync(delete);
        Assert.Equal(HttpStatusCode.NoContent, out_.StatusCode);
        using var after = await Get(runtime, "/api/data/catalogue/Product", browser.Session);
        Assert.Equal(HttpStatusCode.Unauthorized, after.StatusCode);
    }

    [Fact]
    public async Task The_code_is_redeemed_with_the_code_verifier_and_the_client_secret()
    {
        var browser = await SignIn("manager.dev");
        var token = Assert.Single(_backchannel.Requests, r => r.Uri.AbsolutePath == "/connect/token");
        var form = HttpUtility.ParseQueryString(token.Body);
        Assert.Equal("authorization_code", form["grant_type"]);
        Assert.False(string.IsNullOrEmpty(form["code"]));
        Assert.Equal("karu-dev", form["client_id"]);
        Assert.Equal("http://localhost/signin-oidc", form["redirect_uri"]);
        // PKCE: a 43-character verifier whose S256 hash is the challenge the authorize request carried
        var verifier = form["code_verifier"];
        Assert.False(string.IsNullOrEmpty(verifier));
        var authorize = browser.Locations.First();
        var challenge = HttpUtility.ParseQueryString(new Uri(authorize).Query)["code_challenge"];
        Assert.Equal(challenge, TestPkce.Create(verifier).Challenge);
        // the secret travels in the body (client_secret_post) or as HTTP Basic, never both missing
        var basic = token.Authorization is { } a && a.StartsWith("Basic ", StringComparison.Ordinal)
            ? System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(a["Basic ".Length..])) : "";
        Assert.True(form["client_secret"] == Secret || basic.EndsWith(":" + Secret, StringComparison.Ordinal),
            "the token request carries the client secret");
        // and the secret never reaches the browser
        Assert.DoesNotContain(Secret, string.Join('\n', browser.Locations.Concat(browser.Setters).Concat(browser.Bodies)));
    }

    [Fact]
    public async Task Nothing_token_like_reaches_the_browser()
    {
        var browser = await SignIn("manager.dev");
        var runtime = _runtime.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = false });

        var setter = browser.Setters.Single(l => l.StartsWith("karu_session=", StringComparison.Ordinal));
        Assert.Contains("httponly", setter, StringComparison.OrdinalIgnoreCase);

        List<string> seen = [.. browser.Setters, .. browser.Locations, .. browser.Bodies, browser.Jar];
        foreach (var path in new[] { "/api/session", "/api/data/catalogue/Product", "/" })
        {
            using var response = await Get(runtime, path, browser.Jar);
            if (response.Headers.TryGetValues("Set-Cookie", out var lines)) seen.AddRange(lines);
            if (response.Headers.Location is { } l) seen.Add(l.ToString());
            seen.Add(await response.Content.ReadAsStringAsync());
        }

        foreach (var text in seen) Assert.DoesNotMatch(Jwt, text);
        foreach (var cookie in browser.Jar.Split("; ", StringSplitOptions.RemoveEmptyEntries))
        {
            var value = Uri.UnescapeDataString(cookie.Split('=', 2)[1]);
            Assert.False(ThreeSegments.IsMatch(value), $"cookie {cookie.Split('=')[0]} holds a three-segment token");
        }
        // the id token and the access token were exchanged on the backchannel, which the browser never sees
        Assert.Contains(_backchannel.Requests, r => r.Uri.AbsolutePath == "/connect/token");
    }
}
