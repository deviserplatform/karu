namespace Karu.Runtime.Tests;

/// <summary>
/// add-sql-queries task 10.2 on the real sample (a temp copy of samples/backoffice, SQLite and PostgreSQL): the sql report
/// <c>BrandSummary</c> on the page <c>BrandSummaryReport</c> and the optional <c>maxPrice</c> of <c>AllProducts</c> on the
/// Products list. Every case starts its own runtime, so the fixed names below never meet another test's data; the harness
/// deletes its model copy and drops its PostgreSQL schema. Starting the runtime already runs the KARU713 column check of
/// <c>BrandSummary</c> against the active dialect, so a case that gets this far proves it passes.
/// Seed: Lumina has 100.00, 200.02 and a deleted 20.00 product; Sonora 300.00 and 250.00; Tiny 50.00.
/// </summary>
internal static class SampleReportCases
{
    private const string Report = "/api/list/catalogue/BrandSummaryReport";
    private const string Query = "/api/query/catalogue/BrandSummary";
    private const string ProductList = "/api/list/catalogue/ProductList";

    /// <summary>Creates the seed as manager.dev and soft-deletes Lumina's 20.00 product as admin.dev.</summary>
    private static async Task Seed(SampleCustomerHarness h, HttpClient manager)
    {
        var category = (await SampleApi.Send(manager, "POST", "/api/data/catalogue/Category", new { name = "Televisions" })).Id;
        async Task<long> Brand(string name) => (await SampleApi.Send(manager, "POST", "/api/data/catalogue/Brand", new { name })).Id;
        var (lumina, sonora, tiny) = (await Brand("Lumina"), await Brand("Sonora"), await Brand("Tiny"));
        async Task<long> Product(long brand, string sku, string price) =>
            await SampleApi.CreateProduct(manager, (brand, category), sku, "Product " + sku, price);
        await Product(lumina, "LUM-1", "100.00");
        await Product(lumina, "LUM-2", "200.02");
        var gone = await Product(lumina, "LUM-3", "20.00");
        await Product(sonora, "SON-1", "300.00");
        await Product(sonora, "SON-2", "250.00");
        await Product(tiny, "TIN-1", "50.00");

        var admin = await h.Client("admin.dev");
        Assert.Equal(204, (await SampleApi.Send(admin, "DELETE", $"{SampleApi.Products}/{gone}")).Status);
    }

    private static string[] Rows(SampleReply reply)
    {
        Assert.Equal(200, reply.Status);
        Assert.Equal(["items", "truncated"], reply.Props);
        Assert.False(reply.Json.GetProperty("truncated").GetBoolean());
        return [.. reply.Json.GetProperty("items").EnumerateArray().Select(i => i.GetRawText())];
    }

    private const string Lumina = """{"brand":"Lumina","products":2,"averagePrice":"150.01"}""";
    private const string Sonora = """{"brand":"Sonora","products":2,"averagePrice":"275.00"}""";
    private const string Tiny = """{"brand":"Tiny","products":1,"averagePrice":"50.00"}""";

    /// <summary>data-api "Report rows", sql-queries "Average price" and "Sample excludes deleted rows".</summary>
    public static Task RowsOf(bool postgres) => SampleApi.Run(postgres, async h =>
    {
        var manager = await h.Client(TestSupport.Manager);
        await Seed(h, manager);

        // brands in name order, exactly the declared keys (no id, no _actions), through the page and the query endpoint
        foreach (var path in new[] { Report, Query })
        {
            Assert.Equal([Lumina, Sonora, Tiny], Rows(await SampleApi.Send(manager, "GET", $"{path}?p.minPrice=0")));
            Assert.Equal([Lumina, Sonora], Rows(await SampleApi.Send(manager, "GET", $"{path}?p.minPrice=100")));
            Assert.Equal([Sonora], Rows(await SampleApi.Send(manager, "GET", $"{path}?p.minPrice=250")));
            Assert.Empty(Rows(await SampleApi.Send(manager, "GET", $"{path}?p.minPrice=301")));
        }
    });

    /// <summary>sql-queries "Average price": Lumina's 100.00 and 200.02 average to 150.01 on both providers.</summary>
    public static Task Average(bool postgres) => SampleApi.Run(postgres, async h =>
    {
        var manager = await h.Client(TestSupport.Manager);
        var refs = await SampleApi.Refs(manager); // Lumina and Televisions
        await SampleApi.CreateProduct(manager, refs, "AVG-1", "Average one", "100.00");
        await SampleApi.CreateProduct(manager, refs, "AVG-2", "Average two", "200.02");
        var rows = Rows(await SampleApi.Send(manager, "GET", $"{Report}?p.minPrice=0"));
        Assert.Equal([Lumina], rows);
    });

    /// <summary>sql-queries "Sample excludes deleted rows": the deleted 20.00 product is neither counted nor averaged.</summary>
    public static Task ExcludesDeleted(bool postgres) => SampleApi.Run(postgres, async h =>
    {
        var manager = await h.Client(TestSupport.Manager);
        await Seed(h, manager);
        Assert.Equal(1, h.Count("SELECT count(*) FROM catalogue_product WHERE deleted_at IS NOT NULL"));
        Assert.Equal(6, h.Count("SELECT count(*) FROM catalogue_product"));
        // had the file not excluded it, Lumina would show 3 products averaging 106.67
        Assert.Equal([Lumina, Sonora, Tiny], Rows(await SampleApi.Send(manager, "GET", $"{Report}?p.minPrice=0")));
        Assert.DoesNotContain("106.67", (await SampleApi.Send(manager, "GET", $"{Query}?p.minPrice=0")).Body);
    });

    /// <summary>sql-queries "Sales refused", plus the required parameter of the report.</summary>
    public static Task SalesRefused(bool postgres) => SampleApi.Run(postgres, async h =>
    {
        var manager = await h.Client(TestSupport.Manager);
        await Seed(h, manager);
        var sales = await h.Client("sales.dev");
        foreach (var path in new[] { Query, Report })
        {
            var refused = await SampleApi.Send(sales, "GET", $"{path}?p.minPrice=0");
            Assert.Equal(403, refused.Status);
            Assert.Equal("""{"errors":[{"field":null,"code":"forbidden","message":"Your roles do not allow running Brand summary."}]}""", refused.Body);
            Assert.Equal(200, (await SampleApi.Send(manager, "GET", $"{path}?p.minPrice=0")).Status);
        }
        var missing = await SampleApi.Send(manager, "GET", Report);
        Assert.Equal(422, missing.Status);
        Assert.Equal(["p.minPrice:paramRequired"], missing.Errors);
    });

    /// <summary>named-queries "Parameter narrows the list".</summary>
    public static Task Narrows(bool postgres) => SampleApi.Run(postgres, async h =>
    {
        var manager = await h.Client(TestSupport.Manager);
        await Seed(h, manager);
        var narrowed = await SampleApi.Send(manager, "GET", $"{ProductList}?p.maxPrice=250&size=50");
        Assert.Equal(200, narrowed.Status);
        // 250.00 is included (le); 300.00 is not; the deleted 20.00 product is not listed
        Assert.Equal(["LUM-1", "LUM-2", "SON-2", "TIN-1"], narrowed.Skus.Order(StringComparer.Ordinal));
        Assert.Equal(4, narrowed.Total);
        var query = await SampleApi.Send(manager, "GET", "/api/query/catalogue/AllProducts?p.maxPrice=100&size=50");
        Assert.Equal(["LUM-1", "TIN-1"], query.Skus.Order(StringComparer.Ordinal));
        Assert.Equal(0, (await SampleApi.Send(manager, "GET", $"{ProductList}?p.maxPrice=10")).Total);

        var invalid = await SampleApi.Send(manager, "GET", $"{ProductList}?p.maxPrice=cheap");
        Assert.Equal(422, invalid.Status);
        Assert.Equal(["p.maxPrice:paramInvalid"], invalid.Errors);
    });

    /// <summary>named-queries "Sample list without the parameter": every live product, the same answer as before the parameter.</summary>
    public static Task WithoutParameter(bool postgres) => SampleApi.Run(postgres, async h =>
    {
        var manager = await h.Client(TestSupport.Manager);
        await Seed(h, manager);
        string[] live = ["LUM-1", "LUM-2", "SON-1", "SON-2", "TIN-1"];
        foreach (var path in new[] { ProductList, "/api/query/catalogue/AllProducts" })
        {
            var all = await SampleApi.Send(manager, "GET", path + "?size=50");
            Assert.Equal(200, all.Status);
            Assert.Equal(live, all.Skus.Order(StringComparer.Ordinal));
            Assert.Equal(5, all.Total);
        }
        // an empty value is the same as leaving it out
        Assert.Equal(5, (await SampleApi.Send(manager, "GET", $"{ProductList}?p.maxPrice=")).Total);
    });

    /// <summary>Every report answer of the seed, as status and body text, to compare the two providers byte for byte.</summary>
    public static async Task<List<string>> Capture(bool postgres)
    {
        var captured = new List<string>();
        await SampleApi.Run(postgres, async h =>
        {
            var manager = await h.Client(TestSupport.Manager);
            await Seed(h, manager);
            var sales = await h.Client("sales.dev");
            foreach (var (client, path) in new[]
            {
                (manager, $"{Report}?p.minPrice=0"), (manager, $"{Query}?p.minPrice=100.5"), (manager, $"{Query}?p.minPrice=250"),
                (manager, Report), (manager, $"{Report}?p.minPrice=x"), (manager, $"{Report}?p.other=1&p.minPrice=1"), (sales, $"{Query}?p.minPrice=0"),
            })
            {
                var reply = await SampleApi.Send(client, "GET", path);
                captured.Add($"{path} {reply.Status} {reply.Body}");
            }
        });
        return captured;
    }
}

public sealed class SampleReportApiTests
{
    [Fact] public Task Report_rows() => SampleReportCases.RowsOf(false);
    [Fact] public Task Average_price() => SampleReportCases.Average(false);
    [Fact] public Task Sample_excludes_deleted_rows() => SampleReportCases.ExcludesDeleted(false);
    [Fact] public Task Sales_refused() => SampleReportCases.SalesRefused(false);
    [Fact] public Task Parameter_narrows_the_list() => SampleReportCases.Narrows(false);
    [Fact] public Task Sample_list_without_the_parameter() => SampleReportCases.WithoutParameter(false);
}

public sealed class PostgresSampleReportApiTests
{
    [PostgresFact] public Task Report_rows() => SampleReportCases.RowsOf(true);
    [PostgresFact] public Task Average_price() => SampleReportCases.Average(true);
    [PostgresFact] public Task Sample_excludes_deleted_rows() => SampleReportCases.ExcludesDeleted(true);
    [PostgresFact] public Task Sales_refused() => SampleReportCases.SalesRefused(true);
    [PostgresFact] public Task Parameter_narrows_the_list() => SampleReportCases.Narrows(true);
    [PostgresFact] public Task Sample_list_without_the_parameter() => SampleReportCases.WithoutParameter(true);

    [PostgresFact]
    public async Task Both_providers_answer_the_same_scenario_with_the_same_bodies()
    {
        var sqlite = await SampleReportCases.Capture(false);
        var postgres = await SampleReportCases.Capture(true);
        Assert.Equal(sqlite, postgres);
        Assert.Contains(sqlite, l => l.Contains("\"averagePrice\":\"150.01\""));
    }
}
