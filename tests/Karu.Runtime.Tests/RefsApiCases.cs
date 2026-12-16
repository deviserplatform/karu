using System.Net.Http.Json;
using System.Text.Json;

namespace Karu.Runtime.Tests;

/// <summary>
/// Task 7.3: the references, named queries and lookups scenario over fixtures/catalogue-refs, run on SQLite
/// (<c>false</c>) or PostgreSQL (<c>true</c>). The PostgreSQL tests compare both runs.
/// </summary>
internal static class RefsApiCases
{
    internal sealed record Exchange(string Request, int Status, string Body);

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

    /// <summary>Runs the scenario on a fresh runtime of the chosen database.</summary>
    internal static async Task<List<Exchange>> Run(bool postgres)
    {
        if (postgres)
        {
            using var f = new PgRefsRuntimeFactory();
            using var c = f.CreateClient();
            return await Scenario(c);
        }
        else
        {
            using var f = new RefsRuntimeFactory();
            using var c = f.CreateClient();
            return await Scenario(c);
        }
    }

    /// <summary>Runs the scenario on one database and checks what it claims to exercise.</summary>
    internal static async Task ServesTheExpectedJson(bool postgres) => AssertSpotChecks(await Run(postgres));

    internal static void AssertSpotChecks(List<Exchange> postgres)
    {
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
}
