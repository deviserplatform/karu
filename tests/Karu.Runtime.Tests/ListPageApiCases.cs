using System.Net.Http.Json;
using System.Text.Json;

namespace Karu.Runtime.Tests;

/// <summary>
/// Task 8.2: the list page, its user filters and the record-by-id endpoints over fixtures/catalogue-ui, run on SQLite
/// (<c>false</c>) or PostgreSQL (<c>true</c>). The PostgreSQL tests compare both runs.
/// </summary>
internal static class ListPageApiCases
{
    internal sealed record Exchange(string Request, int Status, string Body);

    private static async Task<List<Exchange>> Scenario(HttpClient client, Action<string> sql)
    {
        var log = new List<Exchange>();
        async Task Send(string method, string path, object? body = null)
        {
            using var r = method switch
            {
                "PUT" => await client.PutAsJsonAsync(path, body),
                _ => await client.GetAsync(path),
            };
            Assert.Equal(RuntimeFactory.Commit, r.Headers.GetValues("X-Karu-Model-Commit").Single());
            log.Add(new($"{method} {path}", (int)r.StatusCode, await r.Content.ReadAsStringAsync()));
        }

        var seed = await new CatalogueApi(client).SeedFilterCatalogue();
        const string list = "/api/list/catalogue/ProductList";

        await Send("GET", list);                                                           // 0
        await Send("GET", list + "?f=sku:startsWith:tv&f=status:eq:Active");               // 1
        await Send("GET", list + $"?f=brand:eq:{seed.Lumina}");                            // 2
        await Send("GET", list + "?f=name:contains:OLED&sort=price&dir=desc");             // 3
        await Send("GET", list + "?f=status:ne:Draft&size=1&page=2");                      // 4
        await Send("GET", list + "?f=status:eq:Toys");                                     // 5
        await Send("GET", list + "?f=brand:eq:x");                                         // 6
        await Send("GET", list + "?f=price:lt:100");                                       // 7
        await Send("GET", list + "?f=status:contains:Act");                                // 8
        await Send("GET", list + "?f=" + Uri.EscapeDataString("name:contains:'; DROP TABLE x; --")); // 9
        await Send("GET", "/api/list/catalogue/BrandList");                                // 10
        await Send("GET", list + $"?f=sku:contains:oled&f=category:eq:{seed.Televisions}");  // 11

        await Send("GET", $"/api/data/catalogue/Product/{seed.Oled55}");                   // 12
        await Send("PUT", $"/api/data/catalogue/Product/{seed.Oled55}",
            CatalogueApi.Product("TV-55-OLED", "55\" OLED TV", seed.Lumina, seed.Televisions, "1199.00", "Active")); // 13
        await Send("PUT", $"/api/data/catalogue/Product/{seed.Oled65}",
            CatalogueApi.Product("TV-55-OLED", "65\" OLED TV", seed.Lumina, seed.Televisions, "1999.00", "Draft"));  // 14
        await Send("PUT", "/api/data/catalogue/Product/999",
            CatalogueApi.Product("NEW-1", "New", seed.Lumina, seed.Televisions, "1.00", "Draft"));                  // 15

        sql($"UPDATE \"catalogue_product\" SET \"deleted_at\" = '2026-10-29T10:00:00.000Z' WHERE \"id\" = {seed.Oled55}");
        await Send("GET", list + "?f=sku:eq:TV-55-OLED");                                  // 16
        await Send("GET", $"/api/data/catalogue/Product/{seed.Oled55}");                   // 17
        await Send("GET", list);                                                           // 18
        return log;
    }

    private static List<string> Skus(Exchange e) =>
        JsonDocument.Parse(e.Body).RootElement.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("sku").GetString()!).ToList();

    private static string Code(Exchange e) =>
        JsonDocument.Parse(e.Body).RootElement.GetProperty("errors")[0].GetProperty("code").GetString()!;


    /// <summary>Runs the scenario on a fresh runtime of the chosen database.</summary>
    internal static async Task<List<Exchange>> Run(bool postgres)
    {
        if (postgres)
        {
            using var f = new PgUiRuntimeFactory();
            using var c = f.CreateClient();
            return await Scenario(c, f.Sql);
        }
        else
        {
            using var f = new UiRuntimeFactory();
            using var c = f.CreateClient();
            return await Scenario(c, s => TestSupport.Sql(f.ModelFolder, s));
        }
    }

    /// <summary>Runs the scenario on one database and checks what it claims to exercise.</summary>
    internal static async Task ListPagesAndRecordByIdAnswerAsExpected(bool postgres) => AssertSpotChecks(await Run(postgres));

    internal static void AssertSpotChecks(List<Exchange> postgres)
    {
        // The scenario exercised what it claims (same expectations as ListPageApiTests and RecordByIdApiTests).
        Assert.Equal(["TV-55-OLED", "TV-65-OLED", "SB-200"], Skus(postgres[0]));
        Assert.Equal(["TV-55-OLED"], Skus(postgres[1]));
        Assert.Equal(["TV-55-OLED", "TV-65-OLED"], Skus(postgres[2]));
        Assert.Equal(["TV-65-OLED", "TV-55-OLED"], Skus(postgres[3]));
        Assert.Equal(["SB-200"], Skus(postgres[4]));
        Assert.Equal((400, "filterValue"), (postgres[5].Status, Code(postgres[5])));
        Assert.Equal((400, "filterValue"), (postgres[6].Status, Code(postgres[6])));
        Assert.Equal((400, "filterNotAllowed"), (postgres[7].Status, Code(postgres[7])));
        Assert.Equal((400, "filterOp"), (postgres[8].Status, Code(postgres[8])));
        Assert.Equal(200, postgres[9].Status);
        Assert.Empty(Skus(postgres[9]));
        Assert.Equal(404, postgres[10].Status);
        Assert.Equal(["TV-55-OLED", "TV-65-OLED"], Skus(postgres[11]));
        Assert.Equal(200, postgres[12].Status);
        Assert.Contains("\"price\":\"1199.00\"", postgres[13].Body);
        Assert.Equal((422, "unique"), (postgres[14].Status, Code(postgres[14])));
        Assert.Equal(404, postgres[15].Status);
        Assert.Empty(Skus(postgres[16]));
        Assert.Equal(404, postgres[17].Status);
        Assert.Equal(["TV-65-OLED", "SB-200"], Skus(postgres[18]));
    }
}
