using System.Text.Json;
using Karu.Extensions.Sdk;
using Karu.Metamodel;
using ContractKind = Karu.Extensions.Sdk.ContractKind;

namespace Karu.Extensions.Tests;

/// <summary>A command handler whose body is given by the test; it overrides the context form only.</summary>
public sealed class ContextHandler(Func<EntityRecord, EntityRecord, HandlerContext, HandlerResult> body) : CommandHandler
{
    public override HandlerResult Handle(EntityRecord record, EntityRecord input, HandlerContext context) => body(record, input, context);
}

/// <summary>The invoker with ports (add-connector-ports design D9), on a code-built model.</summary>
public sealed class PortInvokerTests
{
    const string Contract = "Customers.CheckTaxNumber";
    const string Command = "Customers.VerifyTaxNumber";

    static readonly AppModel Model = PortTestModel.Model();
    static readonly ContractSchema Schema = SchemaMap.Contract(Model.FindContract(Contract)!, Model);
    static readonly EntitySchema Customer = SchemaMap.Entity(Model.FindEntity("Customers.Customer")!);
    static readonly EntitySchema CommandInput = SchemaMap.CommandInput(Model.Commands.Single(c => c.QualifiedName == Command));

    static JsonElement Call(string taxNumber = "de123", string? requestId = "req-9", int? invocation = 1, string? subscriber = null) =>
        new HandlerInput(Command,
            EntityRecord.Create(Customer, new Dictionary<string, object?> { ["id"] = 1L, ["taxNumber"] = taxNumber }),
            EntityRecord.Create(CommandInput, new Dictionary<string, object?> { ["taxNumber"] = taxNumber }),
            requestId, invocation, subscriber).ToJson();

    static InProcessInvoker Invoker(Func<EntityRecord, EntityRecord, HandlerContext, HandlerResult> body, PortGateway? gateway) =>
        new([new BoundContract(Schema, new ContextHandler(body))], gateway);

    /// <summary>Verifies the input's tax number at the port and stores the normalised form.</summary>
    static HandlerResult Normalise(string name, EntityRecord record, EntityRecord input, HandlerContext context)
    {
        var answer = context.Port(name).Call("Verify", new Dictionary<string, object?> { ["taxNumber"] = input.Get<string>("taxNumber") });
        return HandlerResult.Ok.Set("taxNumber", answer.Get<string>("taxNumber"));
    }

    static string? Changed(InvocationResult result) =>
        result.Changes.Where(c => c.Key == "taxNumber").Select(c => c.Value.GetString()).SingleOrDefault();

    [Fact]
    public async Task A_handler_calls_its_port_and_uses_the_answer()
    {
        var adapter = new FakeTaxRegistry();
        using var gateway = PortTestModel.Gateway(adapter);
        var invoker = Invoker((r, i, c) => Normalise("TaxRegistry", r, i, c), gateway);

        var result = await invoker.InvokeAsync(Contract, Call("de123"));

        Assert.Null(result.Failure);
        Assert.True(result.Valid);
        Assert.Equal("DE123", Changed(result));
        Assert.Equal(1, adapter.Calls);
        Assert.Equal("req-9-1-1", adapter.LastContext!.IdempotencyKey);
        Assert.Equal("req-9", adapter.LastContext.RequestId);
    }

    [Theory]
    [InlineData("TaxRegistry")]
    [InlineData("Customers.TaxRegistry")]
    public async Task A_port_may_be_named_unqualified_or_qualified(string name)
    {
        var adapter = new FakeTaxRegistry();
        using var gateway = PortTestModel.Gateway(adapter);
        var result = await Invoker((r, i, c) => Normalise(name, r, i, c), gateway).InvokeAsync(Contract, Call("x1"));
        Assert.Null(result.Failure);
        Assert.Equal("X1", Changed(result));
    }

    [Fact]
    public async Task A_port_the_contract_does_not_use_is_an_extension_failure_naming_the_declared_ports()
    {
        var adapter = new FakeTaxRegistry();
        using var gateway = PortTestModel.Gateway(adapter);
        var result = await Invoker((r, i, c) => Normalise("Shipping", r, i, c), gateway).InvokeAsync(Contract, Call());
        Assert.Equal("Contract 'Customers.CheckTaxNumber' failed: Port 'Shipping' is not in the uses of Customers.CheckTaxNumber. Declared ports: Customers.TaxRegistry.",
            result.Failure);
        Assert.Null(result.Port);
        Assert.Equal(0, adapter.Calls);
    }

    [Fact]
    public async Task Two_calls_in_one_request_get_keys_ending_1_and_2()
    {
        var keys = new List<string>();
        var adapter = new FakeTaxRegistry();
        using var gateway = PortTestModel.Gateway(adapter);
        var invoker = Invoker((r, i, c) =>
        {
            foreach (var _ in new[] { 1, 2 })
                keys.Add(c.Port("TaxRegistry").Call("Verify", new Dictionary<string, object?> { ["taxNumber"] = "key" }).Get<string>("taxNumber"));
            return HandlerResult.Ok;
        }, gateway);

        var result = await invoker.InvokeAsync(Contract, Call(requestId: "abc", invocation: 4));

        Assert.Null(result.Failure);
        Assert.Equal(["abc-4-1", "abc-4-2"], keys);
        // the counter restarts with the next handler run
        keys.Clear();
        await invoker.InvokeAsync(Contract, Call(requestId: "abc", invocation: 5));
        Assert.Equal(["abc-5-1", "abc-5-2"], keys);
    }

    [Fact]
    public async Task A_handler_without_a_request_id_still_gets_a_unique_key()
    {
        var adapter = new FakeTaxRegistry();
        using var gateway = PortTestModel.Gateway(adapter);
        var invoker = Invoker((r, i, c) => Normalise("TaxRegistry", r, i, c), gateway);
        Assert.Null((await invoker.InvokeAsync(Contract, Call(requestId: null, invocation: null))).Failure);
        var first = adapter.LastContext!.IdempotencyKey;
        await invoker.InvokeAsync(Contract, Call(requestId: null, invocation: null));
        Assert.NotEqual(first, adapter.LastContext.IdempotencyKey);
        Assert.EndsWith("-1-1", first);
    }

    [Fact]
    public async Task A_subscriber_run_command_that_calls_a_port_fails_at_the_client_and_the_adapter_is_not_called()
    {
        var adapter = new FakeTaxRegistry();
        using var gateway = PortTestModel.Gateway(adapter);
        var result = await Invoker((r, i, c) => Normalise("TaxRegistry", r, i, c), gateway)
            .InvokeAsync(Contract, Call(subscriber: "Customers.OnCustomerSaved"));
        Assert.Equal("Contract 'Customers.CheckTaxNumber' failed: Port calls are not allowed in a write made by event subscriber Customers.OnCustomerSaved (ADR-0028).",
            result.Failure);
        Assert.Null(result.Port);
        Assert.Equal(0, adapter.Calls);
    }

    [Fact]
    public async Task An_uncaught_PortException_becomes_a_port_failure_with_the_port()
    {
        var adapter = new FakeTaxRegistry();
        using var gateway = PortTestModel.Gateway(adapter);
        var result = await Invoker((r, i, c) => Normalise("TaxRegistry", r, i, c), gateway).InvokeAsync(Contract, Call("throws"));

        Assert.Equal("Customers.TaxRegistry", result.Port);
        Assert.Equal(ContractKind.CommandHandler, result.Kind);
        Assert.Equal("Contract 'Customers.CheckTaxNumber' failed: Customers.TaxRegistry.Verify failed. InvalidOperationException: the key *** was refused",
            result.Failure);
        Assert.Equal(
            "{\"contract\":\"Customers.CheckTaxNumber\",\"kind\":\"commandHandler\",\"failure\":\"Contract 'Customers.CheckTaxNumber' failed: Customers.TaxRegistry.Verify failed. InvalidOperationException: the key *** was refused\",\"port\":\"Customers.TaxRegistry\"}",
            result.ToJson());
        Assert.Equal("Customers.TaxRegistry", InvocationResult.FromJson(result.ToJson()).Port);
    }

    [Fact]
    public async Task A_timeout_has_no_trailing_space_in_the_failure()
    {
        using var gateway = PortTestModel.Gateway(new FakeTaxRegistry(), TimeSpan.FromMilliseconds(300));
        var result = await Invoker((r, i, c) => Normalise("TaxRegistry", r, i, c), gateway).InvokeAsync(Contract, Call("slow"));
        Assert.Equal("Contract 'Customers.CheckTaxNumber' failed: Customers.TaxRegistry.Verify timed out after 0.3 s.", result.Failure);
        Assert.Equal("Customers.TaxRegistry", result.Port);
    }

    [Fact]
    public async Task A_handler_turns_a_failure_into_a_refusal()
    {
        using var gateway = PortTestModel.Gateway(new FakeTaxRegistry());
        var invoker = Invoker((r, i, c) =>
        {
            try { return Normalise("TaxRegistry", r, i, c); }
            catch (PortException)
            {
                return HandlerResult.Fail(new RuleError("taxNumber", "The tax registry is not available; try again later."));
            }
        }, gateway);

        var result = await invoker.InvokeAsync(Contract, Call("throws"));

        Assert.Null(result.Failure);
        Assert.Null(result.Port);
        Assert.False(result.Valid);
        var error = Assert.Single(result.Errors);
        Assert.Equal(("taxNumber", "The tax registry is not available; try again later."), (error.Field, error.Message));
    }

    [Fact]
    public async Task A_handler_with_uses_and_no_gateway_fails_with_the_D9_message()
    {
        var result = await Invoker((r, i, c) => Normalise("TaxRegistry", r, i, c), null).InvokeAsync(Contract, Call());
        Assert.Equal("Contract 'Customers.CheckTaxNumber' failed: No port gateway is configured; Customers.TaxRegistry cannot be called.", result.Failure);
        Assert.Null(result.Port);
    }

    [Fact]
    public async Task A_usage_error_from_the_gateway_is_an_extension_failure()
    {
        using var gateway = PortTestModel.Gateway(new FakeTaxRegistry());
        var invoker = Invoker((r, i, c) =>
            c.Port("TaxRegistry").Call("Verify", new Dictionary<string, object?> { ["taxNumbr"] = "x" }) is null ? HandlerResult.Ok : HandlerResult.Ok, gateway);
        var result = await invoker.InvokeAsync(Contract, Call());
        Assert.StartsWith("Contract 'Customers.CheckTaxNumber' failed: Customers.TaxRegistry.Verify: ", result.Failure);
        Assert.Null(result.Port);
    }

    [Fact]
    public async Task A_handler_without_uses_is_unchanged_and_the_two_argument_form_still_runs()
    {
        var plain = new ContractSchema(Contract, ContractKind.CommandHandler, Customer, null,
            new Dictionary<string, EntitySchema> { [Command] = CommandInput });
        var invoker = new InProcessInvoker([new BoundContract(plain, new TwoArgumentHandler())]);
        var result = await invoker.InvokeAsync(Contract, Call("abc"));
        Assert.Null(result.Failure);
        Assert.Equal("two-arg", Changed(result));

        // a handler with no uses that asks for a port gets the declared-ports message
        var asks = new InProcessInvoker([new BoundContract(plain, new ContextHandler((r, i, c) => Normalise("TaxRegistry", r, i, c)))]);
        Assert.Equal("Contract 'Customers.CheckTaxNumber' failed: Port 'TaxRegistry' is not in the uses of Customers.CheckTaxNumber. Declared ports: none.",
            (await asks.InvokeAsync(Contract, Call())).Failure);
    }

    sealed class TwoArgumentHandler : CommandHandler
    {
        public override HandlerResult Handle(EntityRecord record, EntityRecord input) => HandlerResult.Ok.Set("taxNumber", "two-arg");
    }
}
