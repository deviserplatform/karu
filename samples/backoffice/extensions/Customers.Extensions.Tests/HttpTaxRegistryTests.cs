using System.Text.Json;
using Karu.Extensions.Sdk;
using Karu.Extensions.Testing;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Customers.Extensions.Tests;

/// <summary>HttpTaxRegistry against a Kestrel stub on 127.0.0.1 (random port); the key is a made-up test value.</summary>
public sealed class HttpTaxRegistryTests : IAsyncLifetime
{
    const string Port = "Customers.TaxRegistry";
    const string Key = "k-7f3c9a";
    static readonly ExtensionTestHost Host = ExtensionTestHost.Load(FindModelFolder(), typeof(HttpTaxRegistry).Assembly);

    WebApplication _app = null!;
    string _baseUrl = "";
    Func<HttpContext, Task> _handle = _ => Task.CompletedTask;
    readonly List<(string Method, string Path, Dictionary<string, string> Headers, string Body)> _requests = [];

    static string FindModelFolder()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "Karu.slnx"))) return Path.Combine(dir.FullName, "samples", "backoffice");
        throw new InvalidOperationException($"No Karu.slnx above {AppContext.BaseDirectory}");
    }

    public async Task InitializeAsync()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        _app = builder.Build();
        _app.Run(async context =>
        {
            using var reader = new StreamReader(context.Request.Body);
            var body = await reader.ReadToEndAsync();
            lock (_requests) _requests.Add((context.Request.Method, context.Request.Path, context.Request.Headers.ToDictionary(h => h.Key, h => h.Value.ToString(), StringComparer.OrdinalIgnoreCase), body));
            await _handle(context);
        });
        await _app.StartAsync();
        _baseUrl = _app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
    }

    public Task DisposeAsync() => _app.DisposeAsync().AsTask();

    AdapterPortClient Client(TimeSpan? timeout = null) => Host.Adapter(Port, new HttpTaxRegistry(),
        new() { ["baseUrl"] = _baseUrl + "/", ["apiKey"] = Key }, timeout ?? TimeSpan.FromSeconds(2), requestId: "r-42");

    static Dictionary<string, object?> Query => new() { ["taxNumber"] = "de 123 456 789", ["country"] = "DE" };

    [Fact]
    public void Posts_the_input_with_the_bearer_key_and_the_ids_and_returns_the_answer()
    {
        _handle = context =>
        {
            context.Response.ContentType = "application/json";
            return context.Response.WriteAsync("""{"valid":true,"taxNumber":"DE123456789"}""");
        };
        using var client = Client();
        var answer = client.Call("Verify", Query);

        Assert.True(answer.Get<bool>("valid"));
        Assert.Equal("DE123456789", answer.Get<string>("taxNumber"));
        var request = Assert.Single(_requests);
        Assert.Equal("POST", request.Method);
        Assert.Equal("/verify", request.Path);
        Assert.Equal($"Bearer {Key}", request.Headers["Authorization"]);
        Assert.Equal("r-42-1-1", request.Headers["Idempotency-Key"]);
        Assert.Equal("r-42", request.Headers["X-Request-Id"]);
        using var body = JsonDocument.Parse(request.Body);
        Assert.Equal("de 123 456 789", body.RootElement.GetProperty("taxNumber").GetString());
        Assert.Equal("DE", body.RootElement.GetProperty("country").GetString());
    }

    [Fact]
    public void A_500_fails_the_call_without_the_response_body_in_the_error()
    {
        _handle = context =>
        {
            context.Response.StatusCode = 500;
            return context.Response.WriteAsync("secret-stack-trace-7d2e");
        };
        using var client = Client();
        var e = Assert.Throws<PortException>(() => client.Call("Verify", Query));

        Assert.Equal(PortFailureKind.AdapterFailed, e.Kind);
        Assert.DoesNotContain("secret-stack-trace-7d2e", e.Message + e.Detail);
        Assert.DoesNotContain(Key, e.Message + e.Detail);
        Assert.Contains("500", e.Detail);
    }

    [Fact]
    public void A_stub_slower_than_the_timeout_fails_as_timed_out()
    {
        _handle = async context =>
        {
            await Task.Delay(TimeSpan.FromSeconds(10), context.RequestAborted).ContinueWith(_ => { });
        };
        using var client = Client(TimeSpan.FromMilliseconds(300));
        var e = Assert.Throws<PortException>(() => client.Call("Verify", Query));

        Assert.Equal(PortFailureKind.TimedOut, e.Kind);
        Assert.Equal(Port + ".Verify", e.Port + "." + e.Operation);
    }
}
