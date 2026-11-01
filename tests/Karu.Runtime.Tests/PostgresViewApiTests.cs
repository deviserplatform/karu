using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Karu.Runtime.Tests;

/// <summary>
/// Runtime over a temp copy of fixtures/catalogue-views in Development whose <c>postgres</c> data source reads a per-test
/// connection variable, migrated into a fresh schema with the fixture's PostgreSQL scripts and started with
/// <c>--datasource postgres</c>. Disposing it stops the host and drops the schema.
/// </summary>
public sealed class PgViewsRuntimeFactory : WebApplicationFactory<Program>
{
    private readonly PgSchema _schema;

    public string ModelFolder { get; }

    public PgViewsRuntimeFactory()
    {
        var variable = TestSupport.NewConnectionVariable();
        ModelFolder = TestSupport.CopyFixture("catalogue-views", m =>
        {
            var file = Path.Combine(m, "infra", "datasources.yaml");
            var text = File.ReadAllText(file);
            Assert.Contains("KARU_POSTGRES_CONNECTION", text);
            File.WriteAllText(file, text.Replace("KARU_POSTGRES_CONNECTION", variable));
        });
        _schema = new PgSchema();
        try
        {
            TestSupport.MigratePostgres(ModelFolder, _schema.ConnectionString);
            using (TestSupport.SetEnv(
                ("KARU_MODEL", ModelFolder), ("KARU_DATABASE", null), ("KARU_WEB_ROOT", null), ("KARU_DATASOURCE", null),
                ("KARU_MODEL_COMMIT", RuntimeFactory.Commit), (variable, _schema.ConnectionString)))
            {
                _ = Server; // build now, while the environment is set
            }
        }
        catch
        {
            _schema.Dispose();
            throw;
        }
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development"); // the fixture's dev identity
        builder.UseSetting("datasource", "postgres");
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (!disposing) return;
        _schema.Dispose();
        try { Directory.Delete(Path.GetDirectoryName(ModelFolder)!, true); } catch (IOException) { }
    }
}

/// <summary>
/// Task 6.3: the <c>view</c> parameter gives the same statuses and bodies on SQLite and PostgreSQL (spec data-api "View
/// results on every provider"), over HTTP on fixtures/catalogue-views.
/// </summary>
public sealed class PostgresViewApiTests
{
    private sealed record Exchange(string Request, int Status, string Body);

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

    [PostgresFact]
    public async Task Postgresql_views_match_sqlite()
    {
        List<Exchange> sqlite, postgres;
        using (var f = new ViewsRuntimeFactory())
            sqlite = await Scenario(CommandsApi.For(f));
        using (var f = new PgViewsRuntimeFactory())
            postgres = await Scenario(CommandsApi.For(f));

        Assert.Equal(sqlite.Count, postgres.Count);
        for (var i = 0; i < sqlite.Count; i++) Assert.Equal(sqlite[i], postgres[i]);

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
