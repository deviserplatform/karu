using Karu.Extensions.Sdk;
using Karu.Generated.Stock;

namespace Karu.Extensions.Testing.Tests;

/// <summary>Handler data helpers over the fixtures/handler-data model and <see cref="FakeHandlerData"/>
/// (add-typed-handler-data design D8).</summary>
public class HandlerDataHelperTests
{
    static readonly string Model = Path.Combine(FindRepoRoot(), "tests", "Karu.Extensions.Testing.Tests", "fixtures", "handler-data");

    static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "Karu.slnx"))) return dir.FullName;
        throw new InvalidOperationException($"No Karu.slnx above {AppContext.BaseDirectory}");
    }

    static ExtensionTestHost Host() => ExtensionTestHost.Load(Model, typeof(Karu.Metamodel.AppModel).Assembly);

    static IEnumerable<EntityRecord> Items(ExtensionTestHost host, int count) =>
        Enumerable.Range(1, count).Select(i => host.Record("Stock.Item", new() { ["id"] = (long)i, ["sku"] = "S-" + i })).ToArray();

    [Fact]
    public void QueryAll_reads_every_page_in_order()
    {
        var host = Host();
        var data = host.Data("Stock.Restock").OnQuery("Items", Items(host, 150));
        var parameters = new Dictionary<string, object?> { ["orderId"] = 4L };
        var rows = data.QueryAll("Items", parameters);
        Assert.Equal(Enumerable.Range(1, 150).Select(i => (long?)i), rows.Select(r => r.Id));
        Assert.Equal([("Stock.Items", 1, 100), ("Stock.Items", 2, 100)], data.QueryCalls.Select(c => (c.Query, c.Page, c.Size)));
        Assert.All(data.QueryCalls, c => Assert.Same(parameters, c.Parameters));
    }

    [Fact]
    public void QueryAll_of_an_empty_result_makes_one_call()
    {
        var data = Host().Data("Stock.Restock");
        Assert.Empty(data.QueryAll("Items"));
        Assert.Single(data.QueryCalls);
    }

    [Fact]
    public void QueryAll_stops_when_the_total_is_reached_on_a_page_boundary()
    {
        var host = Host();
        var data = host.Data("Stock.Restock").OnQuery("Items", Items(host, 200));
        Assert.Equal(200, data.QueryAll("Items").Count);
        Assert.Equal([1, 2], data.QueryCalls.Select(c => c.Page));
    }

    [Fact]
    public void QueryAll_keeps_the_grant_check()
    {
        var host = Host();
        var data = host.Data("Stock.Restock");
        var refused = Assert.Throws<HandlerDataException>(() => data.QueryAll("Others"));
        Assert.Equal("Undeclared data capability 'Stock.Others'.", refused.Message);
    }

    // ---- the generated typed calls (add-typed-handler-data design D1 to D6) against the fake

    [Fact]
    public void Typed_calls_reach_the_fake_as_string_calls()
    {
        var host = Host();
        var data = host.Data("Stock.Restock")
            .OnQuery("ItemsBySku", parameters => Items(host, 3).Where(r => r.Get<string>("sku") == (string?)parameters["sku"]))
            .OnCreate("Movement", _ => 77);
        var item = Assert.Single(data.ItemsBySku("S-2"));
        Assert.Equal(("S-2", 2L), (item.Sku, item.Id));
        data.Count(item.Id!.Value, new() { Quantity = 4 });
        var id = data.CreateMovement(new() { Item = item.Id.Value, Quantity = 4, Kind = MovementKind.Out, Place = new PlaceValue("A-1") });
        Assert.Equal(77, id);
        Assert.Equal(("Stock.ItemsBySku", 1, 100), (data.QueryCalls[0].Query, data.QueryCalls[0].Page, data.QueryCalls[0].Size));
        Assert.Equal(new Dictionary<string, object?> { ["sku"] = "S-2" }, data.QueryCalls[0].Parameters);
        Assert.Equal([("Stock.Count", 2L)], data.Calls.Select(c => (c.Command, c.Id)));
        Assert.Equal(new Dictionary<string, object?> { ["quantity"] = 4 }, data.Calls[0].Input);
        var (entity, values) = Assert.Single(data.Creates);
        Assert.Equal("Stock.Movement", entity);
        Assert.Equal(["item", "quantity", "kind", "place"], values.Keys);
        Assert.Equal((2L, 4, "Out"), (values["item"], values["quantity"], values["kind"]));
        Assert.Equal(new Dictionary<string, object?> { ["shelf"] = "A-1" }, (IReadOnlyDictionary<string, object?>)values["place"]!);
    }

    [Fact]
    public void A_typed_call_the_contract_does_not_declare_is_refused_like_the_string_call()
    {
        var host = Host();
        var typed = Assert.Throws<HandlerDataException>(() => host.Data("Stock.Peek").Count(7, new() { Quantity = 1 }));
        var untyped = Assert.Throws<HandlerDataException>(() => host.Data("Stock.Peek").Run("Count", 7, new Dictionary<string, object?> { ["quantity"] = 1 }));
        Assert.Equal(untyped.Message, typed.Message);
        Assert.Equal("Undeclared data capability 'Stock.Count'.", typed.Message);
    }
}
