using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Logging;

namespace Karu.Runtime.Tests;

/// <summary>
/// Runtime over a temp copy of fixtures/catalogue-refs with a <c>postgres</c> data source, migrated into a fresh schema
/// and started with <c>--datasource postgres</c>. Disposing it stops the host (closing the provider's pool) and drops the schema.
/// </summary>
public sealed class PgRefsRuntimeFactory : WebApplicationFactory<Program>
{
    private readonly PgSchema _schema;

    public string ModelFolder { get; }
    public CapturingLoggerProvider Logs { get; } = new();

    public PgRefsRuntimeFactory()
    {
        var variable = TestSupport.NewConnectionVariable();
        ModelFolder = TestSupport.CopyFixture("catalogue-refs", m => TestSupport.AddPostgresDataSource(m, variable));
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
        // The factory hands host settings to Program as arguments: this arrives as --datasource=postgres.
        builder.UseSetting("datasource", "postgres");
        builder.ConfigureLogging(l => l.AddProvider(Logs));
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
/// Task 7.3: the same requests against SQLite (fixtures/catalogue-refs) and PostgreSQL give the same statuses and bodies:
/// list, create (201), duplicate SKU (422), named queries and lookups.
/// </summary>
public sealed class PostgresApiTests
{
    private sealed record Exchange(string Request, int Status, string Body);

    /// <summary>Seeds brands, categories and products, then reads; the duplicate SKU comes last so that ids stay
    /// comparable (a failed insert consumes a PostgreSQL identity value).</summary>
    private static async Task<List<Exchange>> Scenario(HttpClient client)
    {
        var log = new List<Exchange>();
        async Task<JsonElement> Send(string method, string path, object? body = null)
        {
            var r = method == "POST" ? await client.PostAsJsonAsync(path, body) : await client.GetAsync(path);
            var text = await r.Content.ReadAsStringAsync();
            log.Add(new($"{method} {path}", (int)r.StatusCode, text));
            Assert.Equal(RuntimeFactory.Commit, r.Headers.GetValues("X-Karu-Model-Commit").Single());
            return JsonDocument.Parse(text).RootElement.Clone();
        }
        async Task<long> Id(string path, object body) => (await Send("POST", path, body)).GetProperty("id").GetInt64();
        static object Product(string sku, string name, long brand, long category, string price, string status) =>
            new { sku, name, brand, category, price, warrantyMonths = 12, status };

        var lumina = await Id("/api/data/catalogue/Brand", new { name = "Lumina" });
        var sonora = await Id("/api/data/catalogue/Brand", new { name = "Sonora" });
        await Id("/api/data/catalogue/Brand", new { name = "100% Audio" });
        var tv = await Id("/api/data/catalogue/Category", new { name = "Televisions" });
        var oled = await Id("/api/data/catalogue/Category", new { name = "OLED", parent = tv });
        await Send("POST", "/api/data/catalogue/Product", Product("B", "Beta", lumina, oled, "1299", "Active"));
        await Send("POST", "/api/data/catalogue/Product", Product("A", "Alpha", sonora, tv, "5.00", "Draft"));
        await Send("POST", "/api/data/catalogue/Product", Product("G", "gamma", sonora, tv, "20.5", "Active"));
        await Send("POST", "/api/data/catalogue/Product", Product("Z", "Zeta", 999, tv, "1", "Draft"));

        await Send("GET", "/api/data/catalogue/Product");
        await Send("GET", "/api/data/catalogue/Product?sort=brand&dir=desc");
        await Send("GET", "/api/data/catalogue/Product?sort=name&size=2&page=2");
        await Send("GET", "/api/data/catalogue/Category");
        await Send("GET", "/api/query/catalogue/ActiveProducts");
        await Send("GET", "/api/query/catalogue/AllProducts?sort=brand.name");
        await Send("GET", "/api/query/catalogue/ProductTree");
        await Send("GET", "/api/lookup/catalogue/Brand");
        await Send("GET", "/api/lookup/catalogue/Brand?q=lum");
        await Send("GET", "/api/lookup/catalogue/Brand?q=%25");
        await Send("GET", "/api/lookup/catalogue/Category?size=1");

        await Send("POST", "/api/data/catalogue/Product", Product("B", "Beta again", lumina, tv, "1", "Draft"));
        await Send("POST", "/api/data/catalogue/Brand", new { name = "Lumina" });
        return log;
    }

    [PostgresFact]
    public async Task Postgresql_serves_the_same_json_as_sqlite()
    {
        List<Exchange> sqlite, postgres;
        using (var f = new RefsRuntimeFactory())
        using (var c = f.CreateClient())
            sqlite = await Scenario(c);
        using (var f = new PgRefsRuntimeFactory())
        using (var c = f.CreateClient())
            postgres = await Scenario(c);

        Assert.Equal(sqlite.Count, postgres.Count);
        for (var i = 0; i < sqlite.Count; i++) Assert.Equal(sqlite[i], postgres[i]);

        // Spot checks that the scenario exercised what it claims (statuses and bodies as in ApiTests/ReferenceApiTests).
        Assert.Equal(201, postgres[5].Status);
        Assert.Contains("\"price\":\"1299.00\"", postgres[5].Body);
        Assert.Equal(422, postgres[8].Status);
        Assert.Contains("\"code\":\"reference\"", postgres[8].Body);
        Assert.Equal("""{"items":[{"id":1,"display":"Lumina"}],"total":1}""", postgres[17].Body);
        var duplicate = postgres[^2];
        Assert.Equal(422, duplicate.Status);
        var error = Assert.Single(JsonDocument.Parse(duplicate.Body).RootElement.GetProperty("errors").EnumerateArray());
        Assert.Equal("sku", error.GetProperty("field").GetString());
        Assert.Equal("unique", error.GetProperty("code").GetString());
        Assert.Equal(422, postgres[^1].Status);
    }

    [PostgresFact]
    public async Task Startup_log_names_dialect_postgresql()
    {
        using var f = new PgRefsRuntimeFactory();
        using var c = f.CreateClient();
        Assert.Equal(HttpStatusCode.OK, (await c.GetAsync("/api/metadata")).StatusCode);
        var line = Assert.Single(f.Logs.Messages, l => l.StartsWith("Karu runtime starting"));
        Assert.Contains($"commit {RuntimeFactory.Commit}", line);
        Assert.Contains("data source postgres, dialect postgresql", line);
    }
}
