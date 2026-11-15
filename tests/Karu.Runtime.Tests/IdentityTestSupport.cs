using Microsoft.AspNetCore.Builder;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace Karu.Runtime.Tests;

/// <summary>Starts the runtime over a fixture copy in a chosen environment and identity for the identity tests (the
/// provider settings go in through the process environment, as an operator sets them).</summary>
internal static class IdentityTestSupport
{
    public const string Authority = "http://localhost:5190";
    public const string ClientId = "karu-dev";
    public const string Secret = "sk-test-123";

    /// <summary>The environment of a clean start; <paramref name="settings"/> sets the three provider values.</summary>
    public static IDisposable Env(bool settings = false, bool authority = true, bool clientId = true, bool secret = true, string? identity = null) =>
        TestSupport.SetEnv(
            ("KARU_MODEL_COMMIT", "test"), ("ASPNETCORE_ENVIRONMENT", null), ("DOTNET_ENVIRONMENT", null),
            ("KARU_IDENTITY", identity),
            ("Identity__Authority", settings && authority ? Authority : null),
            ("Identity__ClientId", settings && clientId ? ClientId : null),
            ("KARU_OIDC_CLIENT_SECRET", settings && secret ? Secret : null));

    /// <summary>A migrated temp copy of a fixture.</summary>
    public static string Model(string fixture, Action<string>? prepare = null)
    {
        var model = TestSupport.CopyFixture(fixture, prepare);
        TestSupport.Migrate(model);
        return model;
    }

    public static WebApplication Build(string model, string environment, string? identityArg = null,
        CapturingLoggerProvider? logs = null)
    {
        var args = new List<string> { "--environment", environment, "--urls", "http://127.0.0.1:0" };
        return RuntimeHost.Build(
            RuntimeOptions.Parse(identityArg is null ? ["--model", model] : ["--model", model, "--identity", identityArg], Environment.GetEnvironmentVariable),
            [.. args], b => { b.ClearProviders(); if (logs is not null) b.AddProvider(logs); });
    }

    public static RuntimeStartupException Refused(string model, string environment, string? identityArg = null, int exit = 2)
    {
        var ex = Assert.Throws<RuntimeStartupException>(() => ((IDisposable)Build(model, environment, identityArg)).Dispose());
        Assert.Equal(exit, ex.ExitCode);
        return ex;
    }

    public static async Task<(WebApplication App, HttpClient Client)> Start(string model, string environment, string? identityArg = null,
        CapturingLoggerProvider? logs = null)
    {
        var app = Build(model, environment, identityArg, logs);
        await app.StartAsync();
        return (app, new HttpClient(new HttpClientHandler { UseCookies = false }) { BaseAddress = new Uri(app.Urls.Single()) });
    }

    public static async Task<JsonElement> Session(HttpClient client)
    {
        using var r = await client.GetAsync("/api/session");
        return JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.Clone();
    }
}
