using System.Reflection;
using Karu.Extensions.Sdk;
using Karu.Metamodel;
using Karu.Metamodel.Infra;

namespace Karu.Extensions.Tests;

public sealed record AddressIn(string? Street, string? City);
public sealed record VerifyIn(string? TaxNumber, string? Country, int? Attempt, decimal? Limit, bool? Strict, DateOnly? Since,
    DateTime? AsOf, AddressIn? BillTo);
public sealed record VerifyOut(bool? Valid, string? TaxNumber, DateTime? CheckedAt);
public sealed record VerifyOutExtra(bool? Valid, string? TaxNumber, DateTime? CheckedAt, string? Surprise);
public sealed record QuoteIn(AddressIn? ShipTo);
public sealed record QuoteOut(decimal? Price);
public sealed record EmptyIn;
public sealed record EmptyOut;

/// <summary>The adapter of the tests: its behaviour is chosen by the tax number it receives.</summary>
[PortSetting("apiKey")]
[PortSetting("baseUrl")]
public sealed class FakeTaxRegistry : PortAdapter
{
    public int Calls;
    public VerifyIn? LastInput;
    public HttpClient? LastHttp;
    public PortCallContext? LastContext;
    public readonly TaskCompletionSource<bool> Cancelled = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public readonly TaskCompletionSource<bool> LateDone = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public static readonly string Secret = "k-7f3c9a";

    public Task<VerifyOut> Verify(VerifyIn input, PortCallContext context)
    {
        Interlocked.Increment(ref Calls);
        LastInput = input;
        LastHttp = context.Http;
        LastContext = context;
        switch (input.TaxNumber)
        {
            case "slow":
                return Slow(context.CancellationToken);
            case "late":
                return Late();
            case "late-throws":
                return LateThrows();
            case "blocking":
                Thread.Sleep(2000);
                return Task.FromResult(new VerifyOut(true, null, null));
            case "throws":
                throw new InvalidOperationException($"the key {Secret} was refused");
            case "throws-async":
                return ThrowsAsync();
            case "long":
                throw new InvalidOperationException(new string('x', 5000));
            case "null-task":
                return null!;
            case "settings":
                return Task.FromResult(new VerifyOut(true, $"{string.Join(",", context.Settings.Keys)}|{context.Settings["apiKey"]}", null));
            case "key":
                return Task.FromResult(new VerifyOut(true, context.IdempotencyKey, null));
            case "local-time":
                return Task.FromResult(new VerifyOut(true, null, new DateTime(2026, 5, 1, 12, 0, 0, DateTimeKind.Local)));
            case "unspecified-time":
                return Task.FromResult(new VerifyOut(true, null, new DateTime(2026, 5, 1, 12, 0, 0, DateTimeKind.Unspecified)));
            case "utc-time":
                return Task.FromResult(new VerifyOut(true, null, new DateTime(2026, 5, 1, 12, 0, 0, DateTimeKind.Utc)));
            case "nulls":
                return Task.FromResult(new VerifyOut(null, null, null));
            default:
                return Task.FromResult(new VerifyOut(true, input.TaxNumber?.ToUpperInvariant(), null));
        }
    }

    public Task<VerifyOutExtra> VerifyExtra(VerifyIn input, PortCallContext context) =>
        Task.FromResult(new VerifyOutExtra(true, "A", null, "unexpected"));

    public Task<EmptyOut> Ping(EmptyIn input, PortCallContext context) => Task.FromResult(new EmptyOut());

    async Task<VerifyOut> Slow(CancellationToken token)
    {
        try { await Task.Delay(Timeout.Infinite, token); }
        catch (OperationCanceledException)
        {
            Cancelled.TrySetResult(true);
            throw;
        }
        return new VerifyOut(true, "never", null);
    }

    async Task<VerifyOut> Late()
    {
        await Task.Delay(700); // ignores the token
        LateDone.TrySetResult(true);
        return new VerifyOut(true, "too late", null);
    }

    async Task<VerifyOut> LateThrows()
    {
        await Task.Delay(700);
        LateDone.TrySetResult(true);
        throw new InvalidOperationException("late failure nobody observes");
    }

    static async Task<VerifyOut> ThrowsAsync()
    {
        await Task.Yield();
        throw new InvalidOperationException($"async {FakeTaxRegistry.Secret} failure");
    }
}

public sealed class FakeShipping : PortAdapter
{
    public HttpClient? LastHttp;

    public Task<QuoteOut> Quote(QuoteIn input, PortCallContext context)
    {
        LastHttp = context.Http;
        return Task.FromResult(new QuoteOut(input.ShipTo?.City is null ? 0m : 9.50m));
    }
}

/// <summary>A code-built model with the ports and contracts of the tests, and helpers to bind adapters directly.</summary>
public static class PortTestModel
{
    static FieldDef Field(string name, FieldType type) => new(name, type, name.ToLowerInvariant(), new Label($"customers.{name}", name));

    public static readonly PortDef TaxRegistry = new("TaxRegistry", "customers",
    [
        new PortOperationDef("Verify",
            [
                new PortFieldDef("taxNumber", FieldType.String), new PortFieldDef("country", FieldType.String),
                new PortFieldDef("attempt", FieldType.Int), new PortFieldDef("limit", FieldType.Decimal),
                new PortFieldDef("strict", FieldType.Bool), new PortFieldDef("since", FieldType.Date),
                new PortFieldDef("asOf", FieldType.DateTime),
                new PortFieldDef("billTo", FieldType.Value, "Customers.Address", [Field("street", FieldType.String), Field("city", FieldType.String)]),
            ],
            [new PortFieldDef("valid", FieldType.Bool), new PortFieldDef("taxNumber", FieldType.String), new PortFieldDef("checkedAt", FieldType.DateTime)]),
        new PortOperationDef("Ping", [], []),
    ]);

    public static readonly PortDef Shipping = new("Shipping", "customers",
    [
        new PortOperationDef("Quote",
            [new PortFieldDef("shipTo", FieldType.Value, "Customers.Address", [Field("street", FieldType.String), Field("city", FieldType.String)])],
            [new PortFieldDef("price", FieldType.Decimal)]),
    ]);

    public static AppModel Model()
    {
        var customer = new EntityDef("customers", "Customer", [Field("taxNumber", FieldType.String)]);
        var command = new CommandDef("VerifyTaxNumber", "customers", "Customers.Customer", CommandKind.Custom, null, null,
            [Field("taxNumber", FieldType.String)], [], [], handler: "Customers.CheckTaxNumber");
        var feature = new FeatureDef("customers", "Customers", [customer])
        {
            Commands = [command],
            Ports = [TaxRegistry, Shipping],
            Contracts = [new ContractDef("CheckTaxNumber", "customers", Karu.Metamodel.ContractKind.CommandHandler, "Customers.Customer", null, [],
                uses: ["Customers.TaxRegistry"])],
        };
        return new AppModel("shop", "Shop", [feature], new DataSourceDef("default", "sqlite", "data/app.db", null));
    }

    public static BoundAdapter Bind(PortDef port, PortAdapter adapter, params (string Operation, string Method, Type Input, Type Output)[] operations) =>
        new(port.QualifiedName, adapter,
            adapter.GetType().GetCustomAttributes<PortSettingAttribute>().Select(a => a.Key).ToArray(),
            operations.ToDictionary(o => o.Operation, o => new AdapterOperation(adapter.GetType().GetMethod(o.Method)!, o.Input, o.Output)));

    public static BoundAdapter BindRegistry(FakeTaxRegistry adapter) => Bind(TaxRegistry, adapter,
        ("Verify", nameof(FakeTaxRegistry.Verify), typeof(VerifyIn), typeof(VerifyOut)),
        ("Ping", nameof(FakeTaxRegistry.Ping), typeof(EmptyIn), typeof(EmptyOut)));

    public static PortSettings Settings(params (string, string)[] values) =>
        new(values.ToDictionary(v => v.Item1, v => v.Item2));

    public static PortSettings DefaultSettings => Settings(("apiKey", FakeTaxRegistry.Secret), ("baseUrl", "https://registry.test"), ("extra", "not-declared"));

    public static string Redact(string text) => text.Replace(FakeTaxRegistry.Secret, "***");

    public static PortGateway Gateway(FakeTaxRegistry adapter, TimeSpan? timeout = null, Action<PortCallLog>? log = null, HttpClient? http = null) =>
        PortGateway.ForAdapter(TaxRegistry, BindRegistry(adapter), DefaultSettings, timeout ?? TimeSpan.FromSeconds(5), http, Redact, log);

    public static PortCallRequest Request(string operation, IReadOnlyDictionary<string, object?> input, int invocation = 1, int call = 1,
        string port = "Customers.TaxRegistry") => new(port, operation, input, "req-1", invocation, call);

    public static PortCallRequest Verify(string? taxNumber, params (string, object?)[] more)
    {
        var values = new Dictionary<string, object?> { ["taxNumber"] = taxNumber };
        foreach (var (k, v) in more) values[k] = v;
        return Request("Verify", values);
    }
}

/// <summary>The port gateway (add-connector-ports design D8): conversion, timeouts, failures and the HTTP clients.</summary>
public sealed class PortGatewayTests
{
    static PortCallRequest Verify(string? taxNumber, params (string, object?)[] more) => PortTestModel.Verify(taxNumber, more);

    // ---- 6.1 conversion --------------------------------------------------------------------------------------------

    [Fact]
    public void Adapter_receives_its_typed_input_from_the_declared_fields_value_object_included()
    {
        var adapter = new FakeTaxRegistry();
        using var gateway = PortTestModel.Gateway(adapter);
        var asOf = new DateTime(2026, 3, 4, 10, 30, 0, DateTimeKind.Utc);
        var result = gateway.Call(Verify("de123", ("country", "DE"), ("attempt", 3), ("limit", 12.50m), ("strict", true),
            ("since", new DateOnly(2026, 1, 2)), ("asOf", asOf),
            ("billTo", new Dictionary<string, object?> { ["street"] = "Main 1", ["city"] = "Berlin" })));

        Assert.Equal(1, adapter.Calls);
        var got = adapter.LastInput!;
        Assert.Equal("de123", got.TaxNumber);
        Assert.Equal("DE", got.Country);
        Assert.Equal(3, got.Attempt);
        Assert.Equal(12.50m, got.Limit);
        Assert.True(got.Strict);
        Assert.Equal(new DateOnly(2026, 1, 2), got.Since);
        Assert.Equal(asOf, got.AsOf);
        Assert.Equal(DateTimeKind.Utc, got.AsOf!.Value.Kind);
        Assert.Equal(new AddressIn("Main 1", "Berlin"), got.BillTo);
        Assert.Equal("Customers.TaxRegistry", result.Port);
        Assert.Equal("Verify", result.Operation);
        Assert.True(result.Get<bool>("valid"));
        Assert.Equal("DE123", result.Get<string>("taxNumber"));
    }

    [Fact]
    public void A_value_record_is_accepted_for_a_value_field()
    {
        var adapter = new FakeTaxRegistry();
        using var gateway = PortTestModel.Gateway(adapter);
        var record = ValueRecord.Create(
            new FieldSchema("billTo", FieldKind.Value, false, "Customers.Address", [new FieldSchema("street", FieldKind.String), new FieldSchema("city", FieldKind.String)]),
            new Dictionary<string, object?> { ["street"] = "S", ["city"] = "C" });
        gateway.Call(Verify("a", ("billTo", record)));
        Assert.Equal(new AddressIn("S", "C"), adapter.LastInput!.BillTo);
    }

    [Fact]
    public void A_handler_passing_a_wrong_type_never_reaches_the_adapter()
    {
        var adapter = new FakeTaxRegistry();
        using var gateway = PortTestModel.Gateway(adapter);
        var e = Assert.Throws<PortUsageException>(() => gateway.Call(Verify("a", ("attempt", "three"))));
        Assert.Contains("Customers.TaxRegistry.Verify", e.Message);
        Assert.Contains("attempt", e.Message);
        Assert.Equal(0, adapter.Calls);
    }

    [Fact]
    public void An_unknown_input_field_is_a_usage_error_and_the_adapter_is_not_called()
    {
        var adapter = new FakeTaxRegistry();
        using var gateway = PortTestModel.Gateway(adapter);
        var e = Assert.Throws<PortUsageException>(() => gateway.Call(Verify("a", ("taxNumbr", "x"))));
        Assert.Contains("taxNumbr", e.Message);
        Assert.Equal(0, adapter.Calls);
    }

    [Fact]
    public void An_unknown_port_or_operation_is_a_usage_error()
    {
        using var gateway = PortTestModel.Gateway(new FakeTaxRegistry());
        var port = Assert.Throws<PortUsageException>(() => gateway.Call(PortTestModel.Request("Verify", new Dictionary<string, object?>(), port: "Customers.Missing")));
        Assert.Equal("Port 'Customers.Missing' is not bound to an adapter. Bound ports: Customers.TaxRegistry.", port.Message);
        var op = Assert.Throws<PortUsageException>(() => gateway.Call(PortTestModel.Request("Verfiy", new Dictionary<string, object?>())));
        Assert.Equal("Port Customers.TaxRegistry has no operation 'Verfiy'. Operations: Ping, Verify.", op.Message);
    }

    [Fact]
    public void Adapter_output_in_UTC_comes_back_as_UTC()
    {
        using var gateway = PortTestModel.Gateway(new FakeTaxRegistry());
        var result = gateway.Call(Verify("utc-time"));
        var at = result.Get<DateTime>("checkedAt");
        Assert.Equal(DateTimeKind.Utc, at.Kind);
        Assert.Equal(new DateTime(2026, 5, 1, 12, 0, 0, DateTimeKind.Utc), at);
    }

    [Theory]
    [InlineData("local-time")]
    [InlineData("unspecified-time")]
    public void Adapter_output_that_is_not_UTC_is_a_usage_error_naming_the_field(string behaviour)
    {
        using var gateway = PortTestModel.Gateway(new FakeTaxRegistry());
        var e = Assert.Throws<PortUsageException>(() => gateway.Call(Verify(behaviour)));
        Assert.Contains("Customers.TaxRegistry.Verify", e.Message);
        Assert.Contains("checkedAt", e.Message);
    }

    [Fact]
    public void An_unknown_output_property_is_a_usage_error_naming_the_property()
    {
        var adapter = new FakeTaxRegistry();
        var bound = PortTestModel.Bind(PortTestModel.TaxRegistry, adapter,
            ("Verify", nameof(FakeTaxRegistry.VerifyExtra), typeof(VerifyIn), typeof(VerifyOutExtra)));
        using var gateway = PortGateway.ForAdapter(PortTestModel.TaxRegistry, bound, PortTestModel.DefaultSettings, TimeSpan.FromSeconds(5));
        var e = Assert.Throws<PortUsageException>(() => gateway.Call(Verify("a")));
        Assert.Contains("surprise", e.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Nulls_travel_in_both_directions()
    {
        var adapter = new FakeTaxRegistry();
        using var gateway = PortTestModel.Gateway(adapter);
        var result = gateway.Call(Verify("nulls"));
        Assert.Equal(new VerifyIn("nulls", null, null, null, null, null, null, null), adapter.LastInput);
        Assert.True(result.IsNull("valid"));
        Assert.True(result.IsNull("taxNumber"));
        Assert.True(result.IsNull("checkedAt"));
        Assert.Equal(["valid", "taxNumber", "checkedAt"], result.Names);
    }

    [Fact]
    public void An_adapter_sees_only_the_settings_it_declared()
    {
        using var gateway = PortTestModel.Gateway(new FakeTaxRegistry());
        var result = gateway.Call(Verify("settings"));
        Assert.Equal("apiKey,baseUrl|k-7f3c9a", result.Get<string>("taxNumber"));
    }

    [Fact]
    public void The_idempotency_key_joins_request_invocation_and_call()
    {
        using var gateway = PortTestModel.Gateway(new FakeTaxRegistry());
        var request = PortTestModel.Request("Verify", new Dictionary<string, object?> { ["taxNumber"] = "key" }, invocation: 3, call: 2);
        Assert.Equal("req-1-3-2", gateway.Call(request).Get<string>("taxNumber"));
    }

    // ---- 6.2 timeouts and failures ---------------------------------------------------------------------------------

    [Fact]
    public async Task A_slow_adapter_fails_within_the_timeout_plus_a_small_margin_and_its_token_is_cancelled()
    {
        var adapter = new FakeTaxRegistry();
        var timeout = TimeSpan.FromMilliseconds(400);
        var logs = new List<PortCallLog>();
        using var gateway = PortTestModel.Gateway(adapter, timeout, logs.Add);

        var watch = System.Diagnostics.Stopwatch.StartNew();
        var e = Assert.Throws<PortException>(() => gateway.Call(Verify("slow")));
        watch.Stop();

        Assert.Equal(PortFailureKind.TimedOut, e.Kind);
        Assert.Equal("Customers.TaxRegistry.Verify timed out after 0.4 s.", e.Message);
        Assert.Equal("", e.Detail);
        Assert.True(watch.Elapsed >= timeout - TimeSpan.FromMilliseconds(50), $"answered early: {watch.Elapsed}");
        Assert.True(watch.Elapsed < timeout + TimeSpan.FromMilliseconds(600), $"answered late: {watch.Elapsed}");
        Assert.True(await adapter.Cancelled.Task.WaitAsync(TimeSpan.FromSeconds(5)));
        var log = Assert.Single(logs);
        Assert.Equal(("Customers.TaxRegistry", "Verify", "req-1", PortCallOutcome.TimedOut), (log.Port, log.Operation, log.RequestId, log.Outcome));
    }

    [Fact]
    public void An_adapter_that_blocks_before_its_first_await_still_times_out()
    {
        using var gateway = PortTestModel.Gateway(new FakeTaxRegistry(), TimeSpan.FromMilliseconds(300));
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var e = Assert.Throws<PortException>(() => gateway.Call(Verify("blocking")));
        Assert.Equal(PortFailureKind.TimedOut, e.Kind);
        Assert.True(watch.Elapsed < TimeSpan.FromMilliseconds(300 + 600), $"answered late: {watch.Elapsed}");
    }

    [Fact]
    public async Task The_late_result_of_a_timed_out_call_is_ignored_and_a_late_failure_is_observed()
    {
        var adapter = new FakeTaxRegistry();
        var unobserved = new List<Exception>();
        void Handler(object? s, UnobservedTaskExceptionEventArgs a) => unobserved.AddRange(a.Exception.InnerExceptions);
        TaskScheduler.UnobservedTaskException += Handler;
        try
        {
            using var gateway = PortTestModel.Gateway(adapter, TimeSpan.FromMilliseconds(200));
            Assert.Equal(PortFailureKind.TimedOut, Assert.Throws<PortException>(() => gateway.Call(Verify("late"))).Kind);
            Assert.Equal(PortFailureKind.TimedOut, Assert.Throws<PortException>(() => gateway.Call(Verify("late-throws"))).Kind);
            await adapter.LateDone.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await Task.Delay(300);
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            Assert.DoesNotContain(unobserved, x => x.Message.Contains("late failure nobody observes"));
        }
        finally { TaskScheduler.UnobservedTaskException -= Handler; }
    }

    [Fact]
    public void A_throwing_adapter_is_AdapterFailed_with_type_and_message_redacted()
    {
        var logs = new List<PortCallLog>();
        using var gateway = PortTestModel.Gateway(new FakeTaxRegistry(), log: logs.Add);
        var e = Assert.Throws<PortException>(() => gateway.Call(Verify("throws")));
        Assert.Equal(PortFailureKind.AdapterFailed, e.Kind);
        Assert.Equal("Customers.TaxRegistry.Verify failed.", e.Message);
        Assert.Equal("InvalidOperationException: the key *** was refused", e.Detail);
        Assert.DoesNotContain(FakeTaxRegistry.Secret, e.Detail);
        Assert.Equal(PortCallOutcome.AdapterFailed, Assert.Single(logs).Outcome);
    }

    [Fact]
    public void A_failure_raised_after_an_await_is_redacted_too()
    {
        using var gateway = PortTestModel.Gateway(new FakeTaxRegistry());
        var e = Assert.Throws<PortException>(() => gateway.Call(Verify("throws-async")));
        Assert.Equal("InvalidOperationException: async *** failure", e.Detail);
    }

    [Fact]
    public void The_failure_detail_is_cut_to_1000_characters()
    {
        using var gateway = PortTestModel.Gateway(new FakeTaxRegistry());
        var e = Assert.Throws<PortException>(() => gateway.Call(Verify("long")));
        Assert.Equal(1000, e.Detail.Length);
        Assert.StartsWith("InvalidOperationException: xxx", e.Detail);
    }

    [Fact]
    public void A_null_task_is_AdapterFailed()
    {
        using var gateway = PortTestModel.Gateway(new FakeTaxRegistry());
        var e = Assert.Throws<PortException>(() => gateway.Call(Verify("null-task")));
        Assert.Equal(PortFailureKind.AdapterFailed, e.Kind);
        Assert.Equal("The adapter returned no task.", e.Detail);
    }

    [Fact]
    public void A_successful_call_is_logged_without_values()
    {
        var logs = new List<PortCallLog>();
        using var gateway = PortTestModel.Gateway(new FakeTaxRegistry(), log: logs.Add);
        gateway.Call(Verify("secret-looking-value"));
        var log = Assert.Single(logs);
        Assert.Equal(PortCallOutcome.Succeeded, log.Outcome);
        Assert.DoesNotContain("secret-looking-value", log.ToString());
    }

    [Fact]
    public void A_misuse_is_logged_as_misuse_and_a_failing_log_callback_does_not_fail_the_call()
    {
        var logs = new List<PortCallLog>();
        using (var gateway = PortTestModel.Gateway(new FakeTaxRegistry(), log: logs.Add))
            Assert.Throws<PortUsageException>(() => gateway.Call(Verify("a", ("attempt", "x"))));
        Assert.Equal(PortCallOutcome.Misuse, Assert.Single(logs).Outcome);

        using var noisy = PortTestModel.Gateway(new FakeTaxRegistry(), log: _ => throw new InvalidOperationException("log sink down"));
        Assert.Equal("A", noisy.Call(Verify("a")).Get<string>("taxNumber"));
    }

    [Fact]
    public async Task One_HttpClient_per_binding_carries_the_bindings_timeout_and_is_disposed_with_the_gateway()
    {
        var registry = new FakeTaxRegistry();
        var shipping = new FakeShipping();
        var model = PortTestModel.Model();
        var adapters = new Dictionary<string, BoundAdapter>
        {
            ["Customers.TaxRegistry"] = PortTestModel.BindRegistry(registry),
            ["Customers.Shipping"] = PortTestModel.Bind(PortTestModel.Shipping, shipping, ("Quote", nameof(FakeShipping.Quote), typeof(QuoteIn), typeof(QuoteOut))),
        };
        var connectors = new ConnectorBindingDef([new PortBindingDef("Customers.TaxRegistry", "FakeTaxRegistry", [], TimeSpan.FromSeconds(2.5))]);
        var gateway = new PortGateway(model, adapters, connectors, new Dictionary<string, PortSettings> { ["Customers.TaxRegistry"] = PortTestModel.DefaultSettings },
            PortTestModel.Redact);
        Assert.Equal(["Customers.Shipping", "Customers.TaxRegistry"], gateway.Ports.Order());

        gateway.Call(Verify("a"));
        var quote = gateway.Call(PortTestModel.Request("Quote",
            new Dictionary<string, object?> { ["shipTo"] = new Dictionary<string, object?> { ["street"] = "S", ["city"] = "Oslo" } }, port: "Customers.Shipping"));
        Assert.Equal(9.50m, quote.Get<decimal>("price"));

        var first = registry.LastHttp!;
        gateway.Call(Verify("b"));
        Assert.Same(first, registry.LastHttp);
        Assert.Equal(TimeSpan.FromSeconds(2.5), first.Timeout);
        Assert.NotSame(first, shipping.LastHttp);
        Assert.Equal(PortBindingDef.DefaultTimeout, shipping.LastHttp!.Timeout); // no binding entry: the default

        gateway.Dispose();
        await Assert.ThrowsAsync<ObjectDisposedException>(() => first.GetAsync("http://127.0.0.1:1/"));
        await Assert.ThrowsAsync<ObjectDisposedException>(() => shipping.LastHttp.GetAsync("http://127.0.0.1:1/"));
        Assert.Throws<ObjectDisposedException>(() => gateway.Call(Verify("c")));
        gateway.Dispose(); // twice is fine
    }

    [Fact]
    public async Task An_external_HttpClient_is_used_and_left_alone()
    {
        var adapter = new FakeTaxRegistry();
        using var external = new HttpClient { Timeout = TimeSpan.FromSeconds(77) };
        var gateway = PortTestModel.Gateway(adapter, http: external);
        gateway.Call(Verify("a"));
        Assert.Same(external, adapter.LastHttp);
        gateway.Dispose();
        Assert.Equal(TimeSpan.FromSeconds(77), external.Timeout);
        await Assert.ThrowsAnyAsync<HttpRequestException>(() => external.GetAsync("http://127.0.0.1:1/")); // not disposed
    }

    [Fact]
    public void A_port_without_settings_gets_none()
    {
        var adapter = new FakeTaxRegistry();
        using var gateway = new PortGateway(PortTestModel.Model(), new Dictionary<string, BoundAdapter> { ["Customers.TaxRegistry"] = PortTestModel.BindRegistry(adapter) },
            ConnectorBindingDef.Empty, new Dictionary<string, PortSettings>(), PortTestModel.Redact);
        gateway.Call(Verify("a"));
        Assert.Empty(adapter.LastContext!.Settings.Keys);
        Assert.Throws<KeyNotFoundException>(() => adapter.LastContext.Settings["apiKey"]);
    }

    [Fact]
    public void A_bound_port_the_model_does_not_declare_is_refused()
    {
        var e = Assert.Throws<ArgumentException>(() => new PortGateway(PortTestModel.Model(),
            new Dictionary<string, BoundAdapter> { ["Customers.Missing"] = PortTestModel.BindRegistry(new FakeTaxRegistry()) },
            ConnectorBindingDef.Empty, new Dictionary<string, PortSettings>(), PortTestModel.Redact));
        Assert.Contains("Customers.Missing", e.Message);
    }

    [Fact]
    public void SchemaMap_Port_names_operations_and_value_fields()
    {
        var schema = SchemaMap.Port(PortTestModel.TaxRegistry);
        Assert.Equal("Customers.TaxRegistry", schema.QualifiedName);
        Assert.Equal(["Verify", "Ping"], schema.Operations.Select(o => o.Name));
        var verify = schema.Find("Verify")!;
        Assert.Equal("Customers.TaxRegistry.Verify.input", verify.Input.QualifiedName);
        Assert.Equal("Customers.TaxRegistry.Verify.output", verify.Output.QualifiedName);
        Assert.Equal(["taxNumber", "country", "attempt", "limit", "strict", "since", "asOf", "billTo"], verify.Input.Fields.Select(f => f.Name));
        Assert.Equal([FieldKind.String, FieldKind.String, FieldKind.Int, FieldKind.Decimal, FieldKind.Bool, FieldKind.Date, FieldKind.DateTime, FieldKind.Value],
            verify.Input.Fields.Select(f => f.Kind));
        var billTo = verify.Input.Find("billTo")!;
        Assert.Equal("Customers.Address", billTo.ValueObject);
        Assert.Equal(["street", "city"], billTo.Parts!.Select(p => p.Name));
        Assert.Null(verify.Input.IdField);
        Assert.Empty(schema.Find("Ping")!.Input.Fields);
    }

    [Fact]
    public void SchemaMap_Contract_sets_Uses_for_a_command_handler_only()
    {
        var model = PortTestModel.Model();
        var schema = SchemaMap.Contract(model.FindContract("Customers.CheckTaxNumber")!, model);
        Assert.Equal(["Customers.TaxRegistry"], schema.Uses);
        var plain = new ContractSchema("Customers.X", Karu.Extensions.Sdk.ContractKind.CommandHandler, schema.Input, null);
        Assert.Empty(plain.Uses);
        Assert.Equal(plain, new ContractSchema("Customers.X", Karu.Extensions.Sdk.ContractKind.CommandHandler, schema.Input, null));
        Assert.Throws<ArgumentException>(() => new ContractSchema("Customers.R", Karu.Extensions.Sdk.ContractKind.Rule, schema.Input, null, uses: ["Customers.TaxRegistry"]));
    }
}

/// <summary>Saturates the process-wide thread pool, so it runs alone, after the parallel test classes.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class ThreadPoolSaturationCollection
{
    public const string Name = "thread pool saturation";
}

[Collection(ThreadPoolSaturationCollection.Name)]
public sealed class PortGatewayStarvationTests
{
    [Fact]
    public void A_slow_adapter_times_out_on_time_while_the_thread_pool_is_saturated_and_other_timers_are_due()
    {
        var adapter = new FakeTaxRegistry();
        var timeout = TimeSpan.FromMilliseconds(400);
        using var gateway = PortTestModel.Gateway(adapter, timeout);
        // Not disposed: queued items that start after the test has finished still wait on it, and return at once.
        var release = new ManualResetEventSlim();
        var stop = false;
        ThreadPool.GetMinThreads(out var workers, out _);
        // Far more blocking items than threads: work queued to the pool now waits behind them.
        // More blocking items than the pool has threads, idle ones included, plus a deep backlog.
        var blockers = ThreadPool.ThreadCount + Math.Max(64, workers * 4);
        for (var i = 0; i < blockers; i++) ThreadPool.UnsafeQueueUserWorkItem(_ => release.Wait(TimeSpan.FromSeconds(10)), null);
        // Other timers expiring all the time, as in a busy runtime: the timer thread runs one expired timer per pass itself
        // and queues the rest to the (saturated) pool.
        var timers = new Thread(() => { while (!Volatile.Read(ref stop)) { _ = Task.Delay(1); Thread.Sleep(0); } }) { IsBackground = true };
        try
        {
            var saturated = System.Diagnostics.Stopwatch.StartNew();
            while (ThreadPool.PendingWorkItemCount == 0 && saturated.Elapsed < TimeSpan.FromSeconds(2)) Thread.Sleep(10);
            Assert.True(ThreadPool.PendingWorkItemCount > 0, "the thread pool did not saturate");
            timers.Start();
            Thread.Sleep(50);

            var watch = System.Diagnostics.Stopwatch.StartNew();
            var e = Assert.Throws<PortException>(() => gateway.Call(PortTestModel.Verify("slow")));
            watch.Stop();

            Assert.Equal(PortFailureKind.TimedOut, e.Kind);
            Assert.True(watch.Elapsed < timeout + TimeSpan.FromMilliseconds(600), $"answered late: {watch.Elapsed}");
        }
        finally
        {
            Volatile.Write(ref stop, true);
            if (timers.IsAlive) timers.Join();
            release.Set();
        }
    }

    [Fact]
    public async Task An_adapter_that_starts_only_after_the_timeout_still_gets_a_cancelled_token()
    {
        var adapter = new FakeTaxRegistry();
        var timeout = TimeSpan.FromMilliseconds(200);
        using var gateway = PortTestModel.Gateway(adapter, timeout);
        // Not disposed: queued items that start after the test has finished still wait on it, and return at once.
        var release = new ManualResetEventSlim();
        ThreadPool.GetMinThreads(out var workers, out _);
        // More blocking items than the pool has threads, idle ones included, plus a deep backlog.
        var blockers = ThreadPool.ThreadCount + Math.Max(64, workers * 4);
        for (var i = 0; i < blockers; i++) ThreadPool.UnsafeQueueUserWorkItem(_ => release.Wait(TimeSpan.FromSeconds(10)), null);
        try
        {
            var saturated = System.Diagnostics.Stopwatch.StartNew();
            while (ThreadPool.PendingWorkItemCount == 0 && saturated.Elapsed < TimeSpan.FromSeconds(2)) Thread.Sleep(10);
            Assert.True(ThreadPool.PendingWorkItemCount > 0, "the thread pool did not saturate");

            // Called from a thread outside the pool, so the adapter's work item joins the global queue behind the blocking
            // items, and the call times out before the adapter starts.
            Exception? e = null;
            var caller = new Thread(() => e = Record.Exception(() => gateway.Call(PortTestModel.Verify("slow"))));
            caller.Start();
            Assert.True(caller.Join(TimeSpan.FromSeconds(5)));
            Assert.Equal(PortFailureKind.TimedOut, Assert.IsType<PortException>(e).Kind);
            Assert.Equal(0, Volatile.Read(ref adapter.Calls));
        }
        finally
        {
            release.Set();
        }

        Assert.True(await adapter.Cancelled.Task.WaitAsync(TimeSpan.FromSeconds(5)));
    }
}
