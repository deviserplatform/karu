using System.Text.Json;
using Karu.Runtime;
using Karu.Sdk;
using Xunit;
using Record = Karu.Sdk.Record; // xunit also has a type named Record

namespace Karu.Extensions.Tests;

/// <summary>Questions 1, 2, 5, 6: both implementations pass the same tests through the same invoker.</summary>
public sealed class InvokerTests : IDisposable
{
    readonly Dictionary<string, ExtensionSet> _sets = new();

    IExtensionInvoker InProcess(string project)
    {
        if (!_sets.TryGetValue(project, out var set))
            _sets[project] = set = ExtensionLoader.Load(Spike.Model, Spike.ExtensionDll(project));
        return new InProcessInvoker(Spike.Model, set);
    }

    public void Dispose()
    {
        foreach (var s in _sets.Values) s.Unload();
    }

    public static TheoryData<string> Projects => new() { "Orders.Untyped", "Orders.Typed" };

    [Theory, MemberData(nameof(Projects))]
    public async Task OrderTotal_sums_quantity_times_unit_price_exactly(string project)
    {
        var result = await InProcess(project).InvokeAsync("OrderTotal", Spike.Json(Spike.OrderWithTwoLines));

        Assert.Equal("calculation", result.Kind);
        Assert.Equal(Spike.OrderWithTwoLinesTotal, result.ValueAs<decimal>());
        Assert.Equal("3703703670370390.32", result.Value!.Value.GetRawText()); // no double on the way out
    }

    [Theory, MemberData(nameof(Projects))]
    public async Task OrderTotal_of_an_order_without_lines_is_zero(string project)
    {
        var result = await InProcess(project).InvokeAsync("OrderTotal", Spike.Json(Spike.OrderWithoutLines));
        Assert.Equal(0m, result.ValueAs<decimal>());
    }

    [Theory, MemberData(nameof(Projects))]
    public async Task HasAtLeastOneLine_passes_with_lines(string project)
    {
        var result = await InProcess(project).InvokeAsync("HasAtLeastOneLine", Spike.Json(Spike.OrderWithTwoLines));

        Assert.Equal("rule", result.Kind);
        Assert.True(result.Valid);
        Assert.Empty(result.Errors);
    }

    [Theory, MemberData(nameof(Projects))]
    public async Task HasAtLeastOneLine_failure_maps_to_a_field_error_on_lines(string project)
    {
        var result = await InProcess(project).InvokeAsync("HasAtLeastOneLine", Spike.Json(Spike.OrderWithoutLines));

        Assert.False(result.Valid);
        var error = Assert.Single(result.Errors);
        Assert.Equal(new FieldError("lines", "An order needs at least one line."), error);
    }

    [Theory, MemberData(nameof(Projects))]
    public async Task Every_input_and_output_round_trips_through_System_Text_Json(string project)
    {
        var invoker = InProcess(project);
        foreach (var (contract, input) in new[]
                 {
                     ("OrderTotal", Spike.OrderWithTwoLines), ("OrderTotal", Spike.OrderWithoutLines),
                     ("HasAtLeastOneLine", Spike.OrderWithTwoLines), ("HasAtLeastOneLine", Spike.OrderWithoutLines),
                 })
        {
            // Input: JSON -> Record -> JSON -> Record gives the same result.
            var record = Record.FromJson(Spike.Json(input), Spike.Model.Entity("Order"), Spike.Model.Entity);
            var reserialised = Spike.Json(record.ToJson().ToJsonString());
            var first = await invoker.InvokeAsync(contract, Spike.Json(input));
            var second = await invoker.InvokeAsync(contract, reserialised);

            // Output: InvocationResult -> JSON -> InvocationResult is lossless.
            var wire = JsonSerializer.Serialize(first, Json.Options);
            var back = JsonSerializer.Deserialize<InvocationResult>(wire, Json.Options)!;
            Assert.Equal(wire, JsonSerializer.Serialize(back, Json.Options));
            Assert.Equal(wire, JsonSerializer.Serialize(second, Json.Options));
            Assert.Equal(first.Errors, back.Errors);
        }
    }

    [Theory, MemberData(nameof(Projects))]
    public async Task Unknown_input_field_is_rejected_before_extension_code_runs(string project)
    {
        var ex = await Assert.ThrowsAsync<JsonException>(() =>
            InProcess(project).InvokeAsync("OrderTotal", Spike.Json("""{ "number": "SO-1", "lines": [], "colour": "red" }""")));
        Assert.Contains("Entity 'Order' has no field 'colour'", ex.Message);
    }
}

/// <summary>Question 6 exit path: the same DLLs, unchanged, behind a child process speaking JSON lines.</summary>
public sealed class OutOfProcessTests
{
    [Theory]
    [InlineData("Orders.Untyped")]
    [InlineData("Orders.Typed")]
    public async Task Same_results_out_of_process(string project)
    {
        await using var oop = await OutOfProcessInvoker.StartAsync(Spike.HostDll, Spike.ModelRoot, Spike.ExtensionDll(project));
        var set = ExtensionLoader.Load(Spike.Model, Spike.ExtensionDll(project));
        var inproc = new InProcessInvoker(Spike.Model, set);
        try
        {
            foreach (var (contract, input) in new[]
                     {
                         ("OrderTotal", Spike.OrderWithTwoLines), ("HasAtLeastOneLine", Spike.OrderWithoutLines), ("HasAtLeastOneLine", Spike.OrderWithTwoLines),
                     })
            {
                var remote = await oop.InvokeAsync(contract, Spike.Json(input));
                var local = await inproc.InvokeAsync(contract, Spike.Json(input));
                Assert.Equal(JsonSerializer.Serialize(local, Json.Options), JsonSerializer.Serialize(remote, Json.Options));
            }

            var total = await oop.InvokeAsync("OrderTotal", Spike.Json(Spike.OrderWithTwoLines));
            Assert.Equal(Spike.OrderWithTwoLinesTotal, total.ValueAs<decimal>());
            var rule = await oop.InvokeAsync("HasAtLeastOneLine", Spike.Json(Spike.OrderWithoutLines));
            Assert.Equal(new FieldError("lines", "An order needs at least one line."), Assert.Single(rule.Errors));
        }
        finally { set.Unload(); }
    }

    [Fact]
    public async Task Load_failure_surfaces_out_of_process_too()
    {
        var dll = Spike.Compile("OnlyTotal", LoadFailureTests.Usings + """
            [KaruContract("OrderTotal")] public sealed class T : Calculation<decimal> { public override decimal Calculate(Record r) => 0m; }
            """);
        var ex = await Assert.ThrowsAsync<ExtensionLoadException>(() => OutOfProcessInvoker.StartAsync(Spike.HostDll, Spike.ModelRoot, dll));
        Assert.Contains("Contract 'HasAtLeastOneLine' (rule) has no implementation", Assert.Single(ex.Errors));
    }
}
