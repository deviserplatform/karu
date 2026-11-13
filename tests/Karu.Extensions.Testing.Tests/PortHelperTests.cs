using System.Text.Json;
using Karu.Extensions.Sdk;
using Karu.Extensions.Testing;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Ports.Extensions;

namespace Karu.Extensions.Testing.Tests;

/// <summary>Fake and real ports in handler tests over the fixtures/ports model and its extension project (add-connector-ports
/// design D13): fakes, the adapter client and a stub HTTP server.</summary>
public class PortHelperTests
{
    static readonly string Model = Path.Combine(FindRepoRoot(), "tests", "Karu.Extensions.Testing.Tests", "fixtures", "ports");
    const string Registry = "Customers.TaxRegistry";

    static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "Karu.slnx"))) return dir.FullName;
        throw new InvalidOperationException($"No Karu.slnx above {AppContext.BaseDirectory}");
    }

    static ExtensionTestHost Host() => ExtensionTestHost.Load(Model, typeof(CheckTaxNumber).Assembly);

    static Dictionary<string, IPortClient> Ports(IPortClient client) => new() { [Registry] = client };

    static HandlerOutcome Verify(ExtensionTestHost host, string command, string? taxNumber, IPortClient client) =>
        host.Handle($"Customers.{command}", host.Record("Customers.Customer", new() { ["name"] = "Acme", ["taxNumber"] = taxNumber }),
            host.Input($"Customers.{command}", new()), Ports(client));

    // 9.1 Fakes

    [Fact]
    public void Handler_test_with_a_fake_port()
    {
        var host = Host();
        var fake = host.Fake(Registry).On("Verify", _ => new() { ["valid"] = true, ["taxNumber"] = "DE123456789" });

        var outcome = Verify(host, "VerifyTaxNumber", "de 123 456 789", fake);

        Assert.True(outcome.Valid);
        var change = Assert.Single(outcome.Changes);
        Assert.Equal("taxNumber", change.Key);
        Assert.Equal("DE123456789", change.Value);
        var call = Assert.Single(fake.Calls);
        Assert.Equal("Verify", call.Operation);
        Assert.Equal("DE", call.Input.Get<string>("country"));
        Assert.Equal("DE123456789", call.Input.Get<string>("taxNumber"));
        Assert.Equal(Registry, call.Input.Port);
    }

    [Fact]
    public void Calls_are_recorded_in_order_and_the_answer_sees_the_input()
    {
        var host = Host();
        var fake = host.Fake(Registry).On("Verify", input => new() { ["valid"] = input.Get<string>("country") == "DE", ["taxNumber"] = input.Get<string>("taxNumber") });

        var first = Verify(host, "VerifyTaxNumber", "de 1", fake);
        var second = Verify(host, "VerifyTaxNumber", "fr 2", fake);

        Assert.True(first.Valid);
        Assert.False(second.Valid);
        Assert.Equal(["DE1", "FR2"], fake.Calls.Select(c => c.Input.Get<string>("taxNumber")));
        Assert.All(fake.Calls, c => Assert.Equal("Verify", c.Operation));
    }

    [Fact]
    public void Fake_answers_a_wrong_type_and_the_helper_fails_with_the_runtime_message()
    {
        var host = Host();
        var fake = host.Fake(Registry).On("Verify", _ => new() { ["valid"] = "yes", ["taxNumber"] = "DE1" });
        var output = SchemaMap.Port(host.Model.FindPort(Registry)!).Find("Verify")!.Output;
        var runtime = Assert.Throws<FieldTypeException>(() => PortValues.FromInput(output, new Dictionary<string, object?> { ["valid"] = "yes" }));

        var e = Assert.Throws<ExtensionTestException>(() => Verify(host, "VerifyTaxNumber", "de1", fake));

        Assert.Contains(runtime.Message, e.Message);
        Assert.StartsWith("Contract 'Customers.CheckTaxNumber' failed: ", e.Message);
        Assert.Contains("Customers.TaxRegistry.Verify.output", runtime.Message);
    }

    [Fact]
    public void Fake_answers_an_unknown_field_and_the_helper_suggests_the_name()
    {
        var host = Host();
        var fake = host.Fake(Registry).On("Verify", _ => new() { ["vaild"] = true });

        var e = Assert.Throws<ExtensionTestException>(() => Verify(host, "VerifyTaxNumber", "de1", fake));

        Assert.Contains("Did you mean 'valid'?", e.Message);
    }

    [Fact]
    public void A_fake_failure_the_handler_catches_is_a_result()
    {
        var host = Host();
        var timedOut = host.Fake(Registry).Fails("Verify", PortFailureKind.TimedOut);
        var failed = host.Fake(Registry).Fails("Verify", PortFailureKind.AdapterFailed, "InvalidOperationException: down");

        var slow = Verify(host, "TryVerifyTaxNumber", "DE1", timedOut);
        var down = Verify(host, "TryVerifyTaxNumber", "DE1", failed);

        Assert.False(slow.Valid);
        Assert.Equal("The registry is slow; try again later.", Assert.Single(slow.Errors).Message);
        Assert.Equal("The registry is unavailable.", Assert.Single(down.Errors).Message);
        Assert.Single(timedOut.Calls);
    }

    [Fact]
    public void A_fake_failure_the_handler_does_not_catch_throws_ExtensionTestException_with_the_failure_text()
    {
        var host = Host();
        var timedOut = host.Fake(Registry).Fails("Verify", PortFailureKind.TimedOut);
        var failed = host.Fake(Registry).Fails("Verify", PortFailureKind.AdapterFailed, "InvalidOperationException: down");

        var a = Assert.Throws<ExtensionTestException>(() => Verify(host, "VerifyTaxNumber", "DE1", timedOut));
        var b = Assert.Throws<ExtensionTestException>(() => Verify(host, "VerifyTaxNumber", "DE1", failed));

        Assert.Equal("Contract 'Customers.CheckTaxNumber' failed: Customers.TaxRegistry.Verify timed out after 5 s.", a.Message);
        Assert.Equal("Contract 'Customers.CheckTaxNumber' failed: Customers.TaxRegistry.Verify failed. InvalidOperationException: down", b.Message);
    }

    [Fact]
    public void A_fake_refuses_input_the_port_does_not_take_and_an_unknown_operation()
    {
        var host = Host();
        var fake = host.Fake(Registry);

        Assert.Throws<FieldTypeException>(() => fake.Call("Verify", new Dictionary<string, object?> { ["taxNumber"] = 5 }));
        Assert.Contains("Did you mean 'taxNumber'?", Assert.Throws<UnknownFieldException>(() => fake.Call("Verify", new Dictionary<string, object?> { ["taxNumbr"] = "x" })).Message);
        Assert.Contains("has no operation 'Verfy'", Assert.Throws<ExtensionTestException>(() => fake.On("Verfy", _ => new())).Message);
        Assert.Contains("has no answer for 'Verify'", Assert.Throws<ExtensionTestException>(() => fake.Call("Verify", new Dictionary<string, object?>())).Message);
        Assert.Contains("Did you mean 'Customers.TaxRegistry'?", Assert.Throws<ExtensionTestException>(() => host.Fake("Customers.TaxRegistri")).Message);
    }

    [Fact]
    public void Ports_the_handler_may_not_use_or_that_were_not_given_fail_the_call()
    {
        var host = Host();
        var fake = host.Fake(Registry);
        var customer = host.Record("Customers.Customer", new() { ["name"] = "Acme", ["taxNumber"] = "DE1" });

        var notGiven = Assert.Throws<ExtensionTestException>(() =>
            host.Handle("Customers.VerifyTaxNumber", customer, host.Input("Customers.VerifyTaxNumber", new()), new Dictionary<string, IPortClient>()));
        var withoutPorts = Assert.Throws<ExtensionTestException>(() =>
            host.Handle("Customers.VerifyTaxNumber", customer, host.Input("Customers.VerifyTaxNumber", new())));
        var unknown = Assert.Throws<ExtensionTestException>(() =>
            host.Handle("Customers.VerifyTaxNumber", customer, host.Input("Customers.VerifyTaxNumber", new()), new Dictionary<string, IPortClient> { ["TaxRegistry"] = fake }));

        Assert.Contains("No fake or adapter was given for port Customers.TaxRegistry", notGiven.Message);
        Assert.Equal("Contract 'Customers.CheckTaxNumber' failed: No port gateway is configured; Customers.TaxRegistry cannot be called.", withoutPorts.Message);
        Assert.Contains("The model declares no port 'TaxRegistry'", unknown.Message);
    }

    [Fact]
    public void A_handler_without_ports_runs_the_same_with_or_without_the_ports_overload()
    {
        var host = Host();
        var customer = host.Record("Customers.Customer", new() { ["name"] = "Acme" });
        var input = host.Input("Customers.MarkCustomer", new());

        var plain = host.Handle("Customers.MarkCustomer", customer, input);
        var withPorts = host.Handle("Customers.MarkCustomer", customer, input, Ports(host.Fake(Registry)));

        Assert.Equal(plain.Changes.Select(c => (c.Key, c.Value)), withPorts.Changes.Select(c => (c.Key, c.Value)));
        var change = Assert.Single(plain.Changes);
        Assert.Equal("taxVerified", change.Key);
        Assert.Equal(false, change.Value);
    }

    // 9.2 Real adapters

    [Fact]
    public void Adapter_client_passes_settings_timeout_request_id_and_idempotency_key()
    {
        var host = Host();
        using var client = host.Adapter(Registry, new EchoTaxRegistry(),
            new() { ["region"] = "eu", ["ignored"] = "x" }, TimeSpan.FromSeconds(3), requestId: "req-9");

        var first = client.Call("Verify", new Dictionary<string, object?> { ["taxNumber"] = "DE1", ["country"] = "DE" });
        var second = client.Call("Verify", new Dictionary<string, object?> { ["taxNumber"] = "DE1", ["country"] = "DE" });

        Assert.Equal("Customers.TaxRegistry|Verify|req-9|req-9-1-1|eu|3", first.Get<string>("taxNumber"));
        Assert.Equal("Customers.TaxRegistry|Verify|req-9|req-9-1-2|eu|3", second.Get<string>("taxNumber"));
        Assert.True(first.Get<bool>("valid"));
        Assert.Equal(Registry, client.Port);
    }

    [Fact]
    public void Adapter_client_runs_a_handler()
    {
        var host = Host();
        using var client = host.Adapter(Registry, new LocalTaxRegistry());

        var outcome = Verify(host, "VerifyTaxNumber", "de 123 456 789", client);

        Assert.Equal("DE123456789", Assert.Single(outcome.Changes).Value);
    }

    [Fact]
    public void Adapter_client_times_out_with_the_runtime_failure()
    {
        var host = Host();
        using var client = host.Adapter(Registry, new SlowTaxRegistry(), timeout: TimeSpan.FromSeconds(1));

        var e = Assert.Throws<PortException>(() => client.Call("Verify", new Dictionary<string, object?>()));

        Assert.Equal(PortFailureKind.TimedOut, e.Kind);
        Assert.Equal("Customers.TaxRegistry.Verify timed out after 1 s.", e.Message);
        var uncaught = Assert.Throws<ExtensionTestException>(() => Verify(host, "VerifyTaxNumber", "DE1", client));
        Assert.Equal("Contract 'Customers.CheckTaxNumber' failed: Customers.TaxRegistry.Verify timed out after 1 s.", uncaught.Message);
    }

    [Fact]
    public void An_adapter_type_mismatch_throws_with_the_KARU932_text()
    {
        var host = Host();

        var e = Assert.Throws<ExtensionTestException>(() => host.Adapter(Registry, new ScoringTaxRegistry()));

        var d = Assert.Single(e.Diagnostics);
        Assert.Equal("KARU932", d.Code);
        Assert.Equal("ScoringTaxRegistry.Verify: TaxNumberCheckWithScore.Score is not an output field; the output fields are valid, taxNumber.", d.Message);
        Assert.StartsWith("Adapter ScoringTaxRegistry does not match port Customers.TaxRegistry:", e.Message);
        Assert.Contains("KARU932", e.Message);
    }

    [Fact]
    public void An_adapter_missing_a_setting_throws_with_the_KARU931_text_and_an_unknown_port_is_refused()
    {
        var host = Host();

        var e = Assert.Throws<ExtensionTestException>(() => host.Adapter(Registry, new EchoTaxRegistry()));
        var port = Assert.Throws<ExtensionTestException>(() => host.Adapter("Customers.Nope", new LocalTaxRegistry()));

        Assert.Equal("KARU931", Assert.Single(e.Diagnostics).Code);
        Assert.Equal("EchoTaxRegistry needs the setting 'region'; add it under settings of Customers.TaxRegistry.", Assert.Single(e.Diagnostics).Message);
        Assert.Contains("The model declares no port 'Customers.Nope'", port.Message);
    }

    // Real adapter against a stub server

    sealed record Seen(string Method, string Path, string? Authorization, string? IdempotencyKey, string Body);

    sealed class Stub : IAsyncDisposable
    {
        readonly WebApplication _app;
        public string Url { get; }

        Stub(WebApplication app, string url) { _app = app; Url = url; }

        public static async Task<Stub> Start(Func<string, (int Status, string Body)> answer)
        {
            var builder = WebApplication.CreateSlimBuilder();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            var app = builder.Build();
            var requests = new List<Seen>();
            app.Map("/{**path}", async (HttpContext context) =>
            {
                using var reader = new StreamReader(context.Request.Body);
                var body = await reader.ReadToEndAsync();
                lock (requests)
                    requests.Add(new Seen(context.Request.Method, context.Request.Path, context.Request.Headers.Authorization, context.Request.Headers["Idempotency-Key"], body));
                var (status, text) = answer(body);
                context.Response.StatusCode = status;
                context.Response.ContentType = "application/json";
                await context.Response.WriteAsync(text);
            });
            await app.StartAsync();
            var url = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
            var stub = new Stub(app, url.TrimEnd('/'));
            stub._requests = requests;
            return stub;
        }

        List<Seen> _requests = [];
        public IReadOnlyList<Seen> Received { get { lock (_requests) return [.. _requests]; } }

        public async ValueTask DisposeAsync() => await _app.DisposeAsync();
    }

    [Fact]
    public async Task Real_adapter_against_a_stub_server()
    {
        await using var stub = await Stub.Start(_ => (200, """{"valid":true,"taxNumber":"DE123456789"}"""));
        var host = Host();
        using var client = host.Adapter(Registry, new HttpTaxRegistry(),
            new() { ["baseUrl"] = stub.Url, ["apiKey"] = "test-key" }, TimeSpan.FromSeconds(2));

        var answer = client.Call("Verify", new Dictionary<string, object?> { ["taxNumber"] = "DE123456789", ["country"] = "DE" });

        var request = Assert.Single(stub.Received);
        Assert.Equal("POST", request.Method);
        Assert.Equal("/verify", request.Path);
        Assert.Equal("Bearer test-key", request.Authorization);
        Assert.Equal("test-1-1", request.IdempotencyKey);
        using var body = JsonDocument.Parse(request.Body);
        Assert.Equal("DE123456789", body.RootElement.GetProperty("taxNumber").GetString());
        Assert.Equal("DE", body.RootElement.GetProperty("country").GetString());
        Assert.True(answer.Get<bool>("valid"));
        Assert.Equal("DE123456789", answer.Get<string>("taxNumber"));
    }

    [Fact]
    public async Task Stub_server_failure_is_an_adapter_failure_without_the_key()
    {
        await using var stub = await Stub.Start(_ => (500, "{}"));
        var host = Host();
        using var client = host.Adapter(Registry, new HttpTaxRegistry(), new() { ["baseUrl"] = stub.Url, ["apiKey"] = "k-7f3c9a" });

        var e = Assert.Throws<PortException>(() => client.Call("Verify", new Dictionary<string, object?> { ["taxNumber"] = "DE1", ["country"] = "DE" }));

        Assert.Equal(PortFailureKind.AdapterFailed, e.Kind);
        Assert.Contains("500", e.Detail);
        Assert.DoesNotContain("k-7f3c9a", e.Message + e.Detail);
    }

    [Fact]
    public async Task Adapter_client_runs_a_handler_against_the_stub()
    {
        await using var stub = await Stub.Start(_ => (200, """{"valid":true,"taxNumber":"DE123456789"}"""));
        var host = Host();
        using var client = host.Adapter(Registry, new HttpTaxRegistry(), new() { ["baseUrl"] = stub.Url, ["apiKey"] = "test-key" });

        var outcome = Verify(host, "VerifyTaxNumber", "de 123 456 789", client);

        Assert.Equal("DE123456789", Assert.Single(outcome.Changes).Value);
        Assert.Equal("test-1-1", Assert.Single(stub.Received).IdempotencyKey);
    }

    // 9.3 The example of the SDK README ("Testing a handler that calls a port")

    [Fact]
    public void Readme_example_compiles_and_passes()
    {
        var host = ExtensionTestHost.Load(Model, typeof(CheckTaxNumber).Assembly);
        var customer = host.Record("Customers.Customer", new() { ["name"] = "Acme", ["taxNumber"] = "de 123 456 789" });
        var command = host.Input("Customers.VerifyTaxNumber", new());
        var registry = host.Fake("Customers.TaxRegistry")
            .On("Verify", input => new() { ["valid"] = true, ["taxNumber"] = "DE123456789" });

        var outcome = host.Handle("Customers.VerifyTaxNumber", customer, command,
            new Dictionary<string, IPortClient> { ["Customers.TaxRegistry"] = registry });

        Assert.Equal("DE123456789", Assert.Single(outcome.Changes).Value);
        Assert.Equal("DE", Assert.Single(registry.Calls).Input.Get<string>("country"));

        // A real adapter instead of a fake: settings, timeout and a stub or test HttpClient are optional.
        using var adapter = host.Adapter("Customers.TaxRegistry", new LocalTaxRegistry(), timeout: TimeSpan.FromSeconds(2));
        var checkedNumber = adapter.Call("Verify", new Dictionary<string, object?> { ["taxNumber"] = "DE123456789", ["country"] = "DE" });
        Assert.True(checkedNumber.Get<bool>("valid"));
    }
}
