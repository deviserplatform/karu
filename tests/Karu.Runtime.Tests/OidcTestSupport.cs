using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;
using Karu.Data.Platform;
using Karu.Data.Providers;
using Microsoft.AspNetCore.DataProtection;
using Karu.Runtime.Identity;
using Karu.Tests;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;

namespace Karu.Runtime.Tests;

/// <summary>One ID-token claim set for the <see cref="TestProvider"/> scheme: what the OpenID Connect handler would hand to
/// <see cref="SignInCompletion.Complete"/> after it validated a token.</summary>
public sealed record TestClaims(string Issuer, string Subject, string? Name = null, string? Email = null,
    IReadOnlyList<Claim>? Extra = null)
{
    public const string Iss = "http://localhost:5190";

    public static TestClaims For(string subject, string? name = null, string? email = null, string[]? roles = null, string rolesClaim = "roles") =>
        new(Iss, subject, name, email, [.. (roles ?? []).Select(r => new Claim(rolesClaim, r))]);

    public ClaimsPrincipal ToPrincipal()
    {
        var claims = new List<Claim> { new("iss", Issuer), new("sub", Subject) };
        if (Name is not null) claims.Add(new Claim("name", Name));
        if (Email is not null) claims.Add(new Claim("email", Email));
        if (Extra is not null) claims.AddRange(Extra);
        return new ClaimsPrincipal(new ClaimsIdentity(claims, "oidc-test"));
    }
}

/// <summary>The queue behind scheme <see cref="Scheme"/>: each <c>GET /auth/sign-in</c> takes the next claim set, completes the
/// sign-in like the OIDC event and signs <c>KaruSession</c> in. A challenge with an empty queue is a test bug (500).</summary>
public sealed class TestProvider
{
    public const string Scheme = "TestProvider";
    private readonly Queue<TestClaims> _queue = new();

    public void Enqueue(TestClaims claims) { lock (_queue) _queue.Enqueue(claims); }

    internal TestClaims Next() { lock (_queue) return _queue.Count > 0 ? _queue.Dequeue() : throw new InvalidOperationException("No test sign-in is queued."); }

    /// <summary>The principal of the last completed sign-in (what went into the session).</summary>
    public ClaimsPrincipal? LastPrincipal { get; internal set; }
}

public sealed class TestProviderHandler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder, TestProvider provider)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    protected override Task<AuthenticateResult> HandleAuthenticateAsync() => Task.FromResult(AuthenticateResult.NoResult());

    protected override async Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        try
        {
            var principal = SignInCompletion.Complete(Context, provider.Next().ToPrincipal());
            await Context.SignInAsync(OidcSession.CookieScheme, principal, new AuthenticationProperties());
            provider.LastPrincipal = principal;
            Response.Redirect(ReturnUrl.Local(properties.RedirectUri));
        }
        catch (SignInFailedException)
        {
            Response.Redirect(OidcSession.FailureRedirect);
        }
    }
}

/// <summary>The runtime over a migrated copy of fixtures/oidc (provider only, six roles) with the test clock, the test provider
/// scheme as the challenge scheme (or the real handler over a static configuration with <paramref name="testScheme"/> false),
/// captured logs, and data protection keys that two factories can share (a restart).</summary>
public sealed class OidcRuntimeFactory : WebApplicationFactory<Program>
{
    public const string Fixture = "oidc";
    /// <summary>Outside Development the handler demands an https authority (RequireHttpsMetadata).</summary>
    public const string ProductionAuthority = "https://idp.example.test";
    public const string Product = "/api/data/catalogue/Product";

    private readonly string _environment;
    private readonly bool _testScheme;
    private readonly PgSchema? _schema;
    private readonly bool _ownsModel;

    public string ModelFolder { get; }
    public string KeysFolder { get; }
    public TestClock Clock { get; } = new(new DateTime(2026, 11, 15, 9, 0, 0, DateTimeKind.Utc));
    public CapturingLoggerProvider Logs { get; } = new();
    public TestProvider Provider { get; } = new();

    /// <param name="existing">The model folder (and keys folder) of a factory that was disposed: a restart over the same data.</param>
    public OidcRuntimeFactory(string environment = "Development", bool testScheme = true, bool postgres = false, Action<string>? prepare = null,
        OidcRuntimeFactory? existing = null, string? fixture = null)
    {
        _environment = environment;
        _testScheme = testScheme;
        string? variable = null;
        if (existing is not null)
        {
            ModelFolder = existing.ModelFolder;
            KeysFolder = existing.KeysFolder;
            _schema = existing._schema;
            variable = existing._variable;
        }
        else
        {
            KeysFolder = TestSupport.NewTempDir();
            if (postgres)
            {
                variable = "KARU_POSTGRES_CONNECTION"; // the fixture's own postgres data source
                ModelFolder = TestSupport.CopyFixture(fixture ?? Fixture, prepare);
                _schema = new PgSchema();
                TestSupport.MigratePostgres(ModelFolder, _schema.ConnectionString);
            }
            else
            {
                ModelFolder = TestSupport.CopyFixture(fixture ?? Fixture, prepare);
                TestSupport.Migrate(ModelFolder);
            }
            _ownsModel = true;
        }
        _variable = variable;
        using (TestSupport.SetEnv(
            ("KARU_MODEL", ModelFolder), ("KARU_DATABASE", null), ("KARU_WEB_ROOT", null), ("KARU_DATASOURCE", null),
            ("KARU_MODEL_COMMIT", RuntimeFactory.Commit), ("KARU_IDENTITY", "oidc"), ("ASPNETCORE_ENVIRONMENT", null), ("DOTNET_ENVIRONMENT", null),
            ("Identity__Authority", _environment == "Development" ? IdentityTestSupport.Authority : ProductionAuthority), ("Identity__ClientId", IdentityTestSupport.ClientId),
            ("KARU_OIDC_CLIENT_SECRET", IdentityTestSupport.Secret),
            (variable ?? "KARU_TEST_UNUSED", _schema?.ConnectionString)))
        {
            _ = Server; // build now, while the environment is set
        }
    }

    private readonly string? _variable;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(_environment);
        if (_schema is not null) builder.UseSetting("datasource", "postgres");
        builder.ConfigureLogging(l => l.AddProvider(Logs));
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(Clock);
            services.AddSingleton(Provider);
            services.AddDataProtection().SetApplicationName("karu-oidc-tests").PersistKeysToFileSystem(new DirectoryInfo(KeysFolder));
            if (_testScheme)
            {
                services.AddAuthentication().AddScheme<AuthenticationSchemeOptions, TestProviderHandler>(TestProvider.Scheme, null);
                services.PostConfigure<AuthenticationOptions>(o => o.DefaultChallengeScheme = TestProvider.Scheme);
            }
            else
            {
                // No network: the discovery document is a static configuration.
                var configuration = new OpenIdConnectConfiguration
                {
                    Issuer = TestClaims.Iss,
                    AuthorizationEndpoint = TestClaims.Iss + "/connect/authorize",
                    TokenEndpoint = TestClaims.Iss + "/connect/token",
                };
                services.PostConfigure<OpenIdConnectOptions>(OidcSession.OidcScheme, o =>
                {
                    o.Configuration = configuration;
                    o.ConfigurationManager = new StaticConfigurationManager<OpenIdConnectConfiguration>(configuration);
                });
            }
        });
    }

    /// <summary>A client with no cookie container and no redirect following: the tests carry cookies by hand.</summary>
    public HttpClient Plain() => CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = false });

    public static string? CookieOf(HttpResponseMessage response, string name)
    {
        if (!response.Headers.TryGetValues("Set-Cookie", out var all)) return null;
        var line = all.FirstOrDefault(c => c.StartsWith(name + "=", StringComparison.Ordinal));
        return line?.Split(';')[0];
    }

    public static string SetCookieLine(HttpResponseMessage response, string name) =>
        response.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith(name + "=", StringComparison.Ordinal));

    /// <summary>Queues <paramref name="claims"/>, runs <c>GET /auth/sign-in</c> and returns the response plus the session cookie
    /// (<c>karu_session=...</c>, null when none was issued).</summary>
    public async Task<(HttpResponseMessage Response, string? Cookie)> SignIn(HttpClient client, TestClaims claims, string? returnUrl = null)
    {
        Provider.Enqueue(claims);
        var response = await client.GetAsync("/auth/sign-in" + (returnUrl is null ? "" : "?returnUrl=" + Uri.EscapeDataString(returnUrl)));
        return (response, CookieOf(response, OidcSession.CookieName));
    }

    public static async Task<HttpResponseMessage> Send(HttpClient client, HttpMethod method, string path, string? cookie, object? body = null)
    {
        using var request = new HttpRequestMessage(method, path);
        if (cookie is not null) request.Headers.Add("Cookie", cookie);
        if (body is not null) request.Content = JsonContent.Create(body);
        return await client.SendAsync(request);
    }

    public static async Task<JsonElement> Json(HttpResponseMessage response) =>
        JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.Clone();

    public async Task<JsonElement> Session(HttpClient client, string? cookie)
    {
        using var r = await Send(client, HttpMethod.Get, "/api/session", cookie);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return await Json(r);
    }

    public PlatformUserStore Users => Services.GetRequiredService<PlatformUserStore>();

    public string[] StoredRoles(string subject)
    {
        var user = Users.Find(subject);
        if (user is null) return [];
        using var db = Services.GetRequiredService<ActiveDataSource>().Provider.Connections.Open();
        return [.. Users.RolesOf(user.Id, db)];
    }

    /// <summary>Drops <c>karu_user_role</c> so that the next sign-in cannot commit (spec "Persistence fails").</summary>
    public void BreakPersistence()
    {
        if (_schema is not null) _schema.Sql("DROP TABLE karu_user_role");
        else TestSupport.Sql(ModelFolder, "DROP TABLE karu_user_role");
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (!disposing || !_ownsModel) return;
        _schema?.Dispose();
        try { Directory.Delete(Path.GetDirectoryName(ModelFolder)!, true); } catch (IOException) { }
    }
}
