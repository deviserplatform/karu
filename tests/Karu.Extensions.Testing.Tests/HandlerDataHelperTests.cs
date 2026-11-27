using Karu.Extensions.Sdk;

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
}
