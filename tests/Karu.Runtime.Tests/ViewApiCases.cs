namespace Karu.Runtime.Tests;

/// <summary>
/// Task 6.3: the <c>view</c> parameter of the list pages over fixtures/catalogue-views, run on SQLite (<c>false</c>) or
/// PostgreSQL (<c>true</c>). The PostgreSQL tests compare both runs.
/// </summary>
internal static class ViewApiCases
{
    internal sealed record Exchange(string Request, int Status, string Body);

    private static async Task<List<Exchange>> Scenario(CommandsApi api)
    {
        var log = new List<Exchange>();
        async Task Get(string path, string user = CommandsApi.Manager)
        {
            var r = await api.Get(path, user);
            Assert.Equal(RuntimeFactory.Commit, r.Commit);
            log.Add(new($"GET {path} as {user}", (int)r.Status, r.Text));
        }

        var brand = await api.Create("Brand", new { name = "Lumina" });
        var category = await api.Create("Category", new { name = "Televisions" });
        await api.Create("Product", CatalogueApi.Product("TV-55-OLED", "OLED 55", brand, category, "1299.00", "Active"));
        await api.Create("Product", CatalogueApi.Product("TV-65-OLED", "OLED 65", brand, category, "1999.00", "Draft"));
        await api.Create("Product", CatalogueApi.Product("SB-200", "Soundbar 200", brand, category, "299.00", "Draft"));
        var deleted = await api.Create("Product", CatalogueApi.Product("TV-75-OLED", "OLED 75", brand, category, "2999.00", "Draft"));
        Assert.Equal(204, (int)(await api.Delete("Product", deleted, CommandsApi.Admin)).Status);
        await api.Create("Brand", new { name = "Ålesund" });
        await api.Create("Brand", new { name = "alesund" });
        await api.Create("Brand", new { name = "'; DROP TABLE x; --" });

        const string list = "/api/list/catalogue/ProductList";
        await Get(list + "?view=DraftProducts");                                         // 0
        await Get(list + "?view=DraftProducts&f=sku:startsWith:tv");                      // 1
        await Get(list + "?view=DraftProducts&f=status:eq:Active");                       // 2
        await Get(list + "?view=DraftProducts&sort=name&dir=desc&size=1");                // 3
        await Get(list + "?view=Drafts");                                                 // 4
        await Get(list + "?view=DraftProducts&view=ActiveProducts");                      // 5
        await Get(list + "?view=ActiveProducts", CommandsApi.Warehouse);                  // 6
        await Get("/api/list/catalogue/BrandSearch?view=Ale");                            // 7
        await Get("/api/list/catalogue/BrandSearch?view=Quoted");                         // 8
        await Get("/api/list/catalogue/BrandList?view=Ale");                              // 9
        return log;
    }

    private static List<string> Values(Exchange e, string key) =>
        System.Text.Json.JsonDocument.Parse(e.Body).RootElement.GetProperty("items").EnumerateArray()
            .Select(i => i.GetProperty(key).GetString()!).ToList();

    private static string Code(Exchange e) =>
        System.Text.Json.JsonDocument.Parse(e.Body).RootElement.GetProperty("errors")[0].GetProperty("code").GetString()!;


    /// <summary>Runs the scenario on a fresh runtime of the chosen database.</summary>
    internal static async Task<List<Exchange>> Run(bool postgres)
    {
        if (postgres)
        {
            using var f = new PgViewsRuntimeFactory();
            return await Scenario(CommandsApi.For(f));
        }
        else
        {
            using var f = new ViewsRuntimeFactory();
            return await Scenario(CommandsApi.For(f));
        }
    }

    /// <summary>Runs the scenario on a fresh runtime over SQL Server (a login, user and schema of its own).</summary>
    internal static async Task<List<Exchange>> RunSqlServer()
    {
        using var f = new SqlServerViewsRuntimeFactory();
        return await Scenario(CommandsApi.For(f));
    }

    /// <summary>Runs the scenario on one database and checks what it claims to exercise.</summary>
    internal static async Task ViewsAnswerAsExpected(bool postgres) => AssertSpotChecks(await Run(postgres));

    internal static void AssertSpotChecks(List<Exchange> postgres)
    {
        // The scenario exercised what it claims (same expectations as ViewApiTests).
        Assert.Equal(["TV-65-OLED", "SB-200"], Values(postgres[0], "sku"));          // Draft products
        Assert.Contains("\"total\":2", postgres[0].Body);
        Assert.Equal(["TV-65-OLED"], Values(postgres[1], "sku"));
        Assert.Empty(Values(postgres[2], "sku"));
        Assert.Equal(["SB-200"], Values(postgres[3], "sku"));
        Assert.Equal((400, "unknownView"), (postgres[4].Status, Code(postgres[4])));  // one error
        Assert.Equal((400, "viewRepeated"), (postgres[5].Status, Code(postgres[5])));
        Assert.Equal(["TV-55-OLED"], Values(postgres[6], "sku"));
        Assert.Equal(["alesund"], Values(postgres[7], "name"));                      // Non-ASCII text in a view
        Assert.Equal(["'; DROP TABLE x; --"], Values(postgres[8], "name"));
        Assert.Equal((400, "unknownView"), (postgres[9].Status, Code(postgres[9])));
    }
}
