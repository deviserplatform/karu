using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Karu.DevIdentityServer;

namespace Karu.DevIdentityServer.Tests;

/// <summary>A PKCE pair computed in the test (RFC 7636, method S256).</summary>
public sealed record TestPkce(string Verifier, string Challenge)
{
    public static TestPkce Create(string? verifier = null)
    {
        verifier ??= Base64Url(RandomNumberGenerator.GetBytes(32));
        return new TestPkce(verifier, Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier))));
    }

    public static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}

/// <summary>Reads a compact JWS by hand: base64url parts, signature checked with System.Security.Cryptography against a JWKS key.</summary>
public sealed class TestJwt
{
    private TestJwt(JsonElement header, JsonElement payload, string signedPart, byte[] signature)
    {
        Header = header; Payload = payload; SignedPart = signedPart; Signature = signature;
    }

    public JsonElement Header { get; }
    public JsonElement Payload { get; }
    public string SignedPart { get; }
    public byte[] Signature { get; }

    public static TestJwt Read(string token)
    {
        var parts = token.Split('.');
        Assert.Equal(3, parts.Length);
        return new TestJwt(JsonDocument.Parse(Decode(parts[0])).RootElement.Clone(), JsonDocument.Parse(Decode(parts[1])).RootElement.Clone(),
            parts[0] + "." + parts[1], Decode(parts[2]));
    }

    public static byte[] Decode(string s)
    {
        s = s.Replace('-', '+').Replace('_', '/');
        s = s.PadRight(s.Length + (4 - s.Length % 4) % 4, '=');
        return Convert.FromBase64String(s);
    }

    public string[] Strings(string claim) => Payload.GetProperty(claim).ValueKind == JsonValueKind.Array
        ? Payload.GetProperty(claim).EnumerateArray().Select(e => e.GetString()!).ToArray()
        : [Payload.GetProperty(claim).GetString()!];

    /// <summary>True when the RS256 signature verifies against the JWKS key whose kid the header names.</summary>
    public bool VerifiesWith(JsonElement jwks)
    {
        Assert.Equal("RS256", Header.GetProperty("alg").GetString());
        var kid = Header.GetProperty("kid").GetString();
        var key = jwks.GetProperty("keys").EnumerateArray().Single(k => k.GetProperty("kid").GetString() == kid);
        using var rsa = RSA.Create();
        rsa.ImportParameters(new RSAParameters { Modulus = Decode(key.GetProperty("n").GetString()!), Exponent = Decode(key.GetProperty("e").GetString()!) });
        return rsa.VerifyData(Encoding.ASCII.GetBytes(SignedPart), Signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
    }
}

/// <summary>The server over a model folder on a free loopback port, started once per test class.</summary>
public sealed class ServerFixture : IAsyncLifetime
{
    public const string Secret = "sk-test-123";
    public static string Samples => Path.Combine(RepoRoot(), "samples", "backoffice");

    private Microsoft.AspNetCore.Builder.WebApplication? _app;

    public string ModelFolder { get; init; } = Samples;
    public DevServerOptions Options => new(ModelFolder, Secret);
    public string BaseUrl { get; private set; } = "";
    public HttpClient Http { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        _app = DevServerHost.Build(Options, ["--environment", "Development", "--urls", "http://127.0.0.1:0"]);
        await _app.StartAsync();
        BaseUrl = _app.Urls.First().TrimEnd('/');
        Http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { BaseAddress = new Uri(BaseUrl) };
    }

    public async Task DisposeAsync()
    {
        Http?.Dispose();
        if (_app is not null) { await _app.StopAsync(); await _app.DisposeAsync(); }
    }

    public async Task<JsonElement> JsonAsync(string path)
    {
        using var response = await Http.GetAsync(path);
        response.EnsureSuccessStatusCode();
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.Clone();
    }

    public static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Karu.slnx"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Karu.slnx not found above " + AppContext.BaseDirectory);
    }

    public static string Fixture(string name) => Path.Combine(RepoRoot(), "tests", "Karu.DevIdentityServer.Tests", "fixtures", name);

    /// <summary>The authorization request of the configured client; <paramref name="overrides"/> replace or (null value) remove parameters.</summary>
    public Dictionary<string, string> AuthorizationRequest(TestPkce? pkce = null, params (string Key, string? Value)[] overrides)
    {
        pkce ??= TestPkce.Create();
        var p = new Dictionary<string, string>
        {
            ["client_id"] = Options.ClientId, ["redirect_uri"] = Options.RedirectUri, ["response_type"] = "code",
            ["scope"] = "openid profile", ["state"] = "st-1", ["nonce"] = "n-1",
            ["code_challenge"] = pkce.Challenge, ["code_challenge_method"] = "S256",
        };
        foreach (var (key, value) in overrides)
        {
            if (value is null) p.Remove(key); else p[key] = value;
        }
        return p;
    }

    public static string Query(IEnumerable<KeyValuePair<string, string>> p) =>
        string.Join("&", p.Select(kv => Uri.EscapeDataString(kv.Key) + "=" + Uri.EscapeDataString(kv.Value)));

    public Task<HttpResponseMessage> Authorize(Dictionary<string, string> p) => Http.GetAsync("/connect/authorize?" + Query(p));

    public Task<HttpResponseMessage> PostAuthorize(Dictionary<string, string> p, string user) =>
        Http.PostAsync("/connect/authorize", new FormUrlEncodedContent(p.Append(new("karu_user", user))));

    /// <summary>Signs <paramref name="user"/> in and returns the authorization code of the redirect.</summary>
    public async Task<string> CodeFor(string user, TestPkce pkce)
    {
        using var response = await PostAuthorize(AuthorizationRequest(pkce), user);
        Assert.Equal(System.Net.HttpStatusCode.Redirect, response.StatusCode);
        var location = response.Headers.Location!;
        Assert.StartsWith(Options.RedirectUri, location.ToString());
        return System.Web.HttpUtility.ParseQueryString(location.Query)["code"]!;
    }

    public Task<HttpResponseMessage> Token(string code, string verifier, string clientId = "karu-dev", string secret = Secret, string? redirectUri = null) =>
        Http.PostAsync("/connect/token", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code", ["code"] = code, ["code_verifier"] = verifier, ["client_id"] = clientId,
            ["client_secret"] = secret, ["redirect_uri"] = redirectUri ?? Options.RedirectUri,
        }));
}
