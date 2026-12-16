using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Karu.Runtime.Tests;

/// <summary>
/// Task 8.2: <c>GET /api/list/{feature}/{Page}</c> with user filters (data-api spec: List page endpoint, User filter
/// parameters, User filters allow-list) and the effective-UI metadata, over fixtures/catalogue-ui. Each test gets its
/// own runtime and database.
/// </summary>
public sealed class ListPageApiTests : IDisposable
{
    private readonly UiRuntimeFactory _factory = new();
    private readonly HttpClient _client;

    public ListPageApiTests() => _client = _factory.CreateClient();

    [Fact]
    public Task The_list_page_scenario_answers_as_expected() => ListPageApiCases.ListPagesAndRecordByIdAnswerAsExpected(false);

    public void Dispose()
    {
        _client.Dispose();
        _factory.Dispose();
    }

    private async Task<(HttpStatusCode Status, JsonElement Body)> Get(string path)
    {
        using var r = await _client.GetAsync(path);
        Assert.Equal(RuntimeFactory.Commit, r.Headers.GetValues("X-Karu-Model-Commit").Single());
        return (r.StatusCode, JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.Clone());
    }

    private static List<string> Skus(JsonElement page) =>
        page.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("sku").GetString()!).ToList();

    private static JsonElement FilterError(HttpStatusCode status, JsonElement body, string code)
    {
        Assert.Equal(HttpStatusCode.BadRequest, status);
        var e = Assert.Single(body.GetProperty("errors").EnumerateArray());
        Assert.Equal("f", e.GetProperty("field").GetString());
        Assert.Equal(code, e.GetProperty("code").GetString());
        return e;
    }

    [Fact]
    public async Task Product_list_rows_in_query_order_with_path_keys()
    {
        var api = new CatalogueApi(_client);
        var lumina = await api.Create("Brand", new { name = "Lumina" });
        var tv = await api.Create("Category", new { name = "Televisions" });
        await api.Create("Product", CatalogueApi.Product("B-1", "Beta", lumina, tv, "10.00", "Active"));
        await api.Create("Product", CatalogueApi.Product("A-1", "Alpha", lumina, tv, "20.00", "Draft"));

        var (status, body) = await Get("/api/list/catalogue/ProductList");
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(2, body.GetProperty("total").GetInt32());
        Assert.Equal(1, body.GetProperty("page").GetInt32());
        Assert.Equal(20, body.GetProperty("size").GetInt32());
        var items = body.GetProperty("items").EnumerateArray().ToList();
        Assert.Equal(["Alpha", "Beta"], items.Select(i => i.GetProperty("name").GetString()));
        foreach (var item in items)
        {
            // Design D8: list-page rows end with _actions; without roles every standard action is listed.
            Assert.Equal(["id", "sku", "name", "brand.name", "category.name", "price", "status", "_actions"], item.EnumerateObject().Select(p => p.Name));
            Assert.Equal("""["update","delete"]""", item.GetProperty("_actions").GetRawText());
        }
        Assert.Equal("Lumina", items[0].GetProperty("brand.name").GetString());
        Assert.Equal("20.00", items[0].GetProperty("price").GetString());
    }

    [Fact]
    public async Task Paging_and_sort_work_as_on_the_query_endpoint()
    {
        var api = new CatalogueApi(_client);
        await api.SeedFilterCatalogue();
        var (status, body) = await Get("/api/list/catalogue/ProductList?sort=sku&dir=desc&size=2&page=1");
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(["TV-65-OLED", "TV-55-OLED"], Skus(body));
        Assert.Equal(3, body.GetProperty("total").GetInt32());
        (status, body) = await Get("/api/list/catalogue/ProductList?sort=warrantyMonths");
        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal("sort", body.GetProperty("errors")[0].GetProperty("field").GetString());
    }

    [Theory]
    [InlineData("BrandList")]
    [InlineData("ProductDetail")]
    [InlineData("Nope")]
    public async Task Page_without_a_declared_grid_is_404_naming_it(string page)
    {
        var (status, body) = await Get($"/api/list/catalogue/{page}");
        Assert.Equal(HttpStatusCode.NotFound, status);
        var e = Assert.Single(body.GetProperty("errors").EnumerateArray());
        Assert.Equal("notFound", e.GetProperty("code").GetString());
        Assert.Equal($"Unknown list page 'catalogue/{page}'.", e.GetProperty("message").GetString());
    }

    [Fact]
    public async Task Unknown_feature_is_404()
    {
        var (status, body) = await Get("/api/list/orders/ProductList");
        Assert.Equal(HttpStatusCode.NotFound, status);
        Assert.Contains("orders/ProductList", body.GetProperty("errors")[0].GetProperty("message").GetString());
    }

    [Fact]
    public async Task Two_filters_are_anded()
    {
        var api = new CatalogueApi(_client);
        await api.SeedFilterCatalogue();
        var (status, body) = await Get("/api/list/catalogue/ProductList?f=sku:startsWith:tv&f=status:eq:Active");
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(["TV-55-OLED"], Skus(body));
        Assert.Equal(1, body.GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task Filter_by_reference_takes_the_id()
    {
        var api = new CatalogueApi(_client);
        var seed = await api.SeedFilterCatalogue();
        var (status, body) = await Get($"/api/list/catalogue/ProductList?f=brand:eq:{seed.Lumina}");
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(["TV-55-OLED", "TV-65-OLED"], Skus(body).Order());
        Assert.All(body.GetProperty("items").EnumerateArray(), i => Assert.Equal("Lumina", i.GetProperty("brand.name").GetString()));
    }

    [Theory]
    [InlineData("status:eq:Toys", "status:eq", "Draft, Active, Discontinued")]
    [InlineData("brand:eq:x", "brand:eq", "id")]
    public async Task Value_of_the_wrong_type_is_filterValue(string filter, string names, string expected)
    {
        var (status, body) = await Get($"/api/list/catalogue/ProductList?f={filter}");
        var message = FilterError(status, body, "filterValue").GetProperty("message").GetString()!;
        Assert.Contains(names, message);
        Assert.Contains(expected, message);
    }

    [Fact]
    public async Task Path_not_in_userFilters_is_filterNotAllowed_listing_the_allowed_paths()
    {
        var (status, body) = await Get("/api/list/catalogue/ProductList?f=price:lt:100");
        var message = FilterError(status, body, "filterNotAllowed").GetProperty("message").GetString()!;
        Assert.Contains("'price'", message);
        Assert.Contains("sku, name, brand, category, status", message);
    }

    [Fact]
    public async Task Operator_not_offered_is_filterOp_listing_the_ops()
    {
        var (status, body) = await Get("/api/list/catalogue/ProductList?f=status:contains:Act");
        var message = FilterError(status, body, "filterOp").GetProperty("message").GetString()!;
        Assert.Contains("eq, ne", message);
    }

    [Fact]
    public async Task Filter_without_two_colons_is_filterSyntax()
    {
        var (status, body) = await Get("/api/list/catalogue/ProductList?f=status");
        FilterError(status, body, "filterSyntax");
    }

    [Fact]
    public async Task Deleted_records_stay_hidden()
    {
        var api = new CatalogueApi(_client);
        var seed = await api.SeedFilterCatalogue();
        TestSupport.Sql(_factory.ModelFolder,
            $"UPDATE \"catalogue_product\" SET \"deleted_at\" = '2026-10-29T10:00:00.000Z' WHERE \"id\" = {seed.Oled55}");
        var (status, body) = await Get("/api/list/catalogue/ProductList?f=sku:eq:TV-55-OLED");
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Empty(Skus(body));
        Assert.Equal(0, body.GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task Quote_in_a_filter_value_is_200_with_no_items()
    {
        var api = new CatalogueApi(_client);
        await api.SeedFilterCatalogue();
        var (status, body) = await Get("/api/list/catalogue/ProductList?f=" + Uri.EscapeDataString("name:contains:'; DROP TABLE x; --"));
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Empty(Skus(body));
        Assert.Equal(3, (await Get("/api/list/catalogue/ProductList")).Body.GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task Query_endpoint_still_ignores_f()
    {
        var api = new CatalogueApi(_client);
        await api.SeedFilterCatalogue();
        var (status, body) = await Get("/api/query/catalogue/AllProducts?f=status:eq:Draft&f=price:lt:1");
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(3, body.GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task Metadata_is_the_effective_ui()
    {
        var (status, body) = await Get("/api/metadata");
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(RuntimeFactory.Commit, body.GetProperty("modelCommit").GetString());
        var pages = body.GetProperty("pages").EnumerateArray().ToDictionary(p => p.GetProperty("name").GetString()!);

        var list = pages["ProductList"];
        Assert.False(list.GetProperty("isDefault").GetBoolean());
        Assert.Equal("/api/list/catalogue/ProductList", list.GetProperty("dataEndpoint").GetString());
        Assert.Equal("Catalogue.AllProducts", list.GetProperty("query").GetString());
        Assert.Equal(["sku", "name", "brand", "category", "status"],
            list.GetProperty("filters").EnumerateArray().Select(f => f.GetProperty("field").GetString()));
        Assert.True(pages["BrandList"].GetProperty("isDefault").GetBoolean());

        var detail = pages["ProductDetail"];
        Assert.False(detail.GetProperty("isDefault").GetBoolean());
        var sections = detail.GetProperty("sections").EnumerateArray().ToList();
        Assert.Equal(3, sections.Count);
        Assert.Equal("Identity", sections[0].GetProperty("title").GetProperty("text").GetString());
        Assert.Equal(["sku", "name", "brand", "category"], sections[0].GetProperty("fields").EnumerateArray().Select(f => f.GetString()));
        Assert.Equal("Pricing and warranty", sections[1].GetProperty("title").GetProperty("text").GetString());
        Assert.Equal(["price", "warrantyMonths"], sections[1].GetProperty("fields").EnumerateArray().Select(f => f.GetString()));
        Assert.False(sections[2].TryGetProperty("title", out var t) && t.ValueKind != JsonValueKind.Null);
        Assert.Equal(["status"], sections[2].GetProperty("fields").EnumerateArray().Select(f => f.GetString()));
    }
}

/// <summary>Creates catalogue records through the API of a runtime over fixtures/catalogue-ui (or catalogue-refs).</summary>
internal sealed class CatalogueApi(HttpClient client)
{
    public sealed record Seed(long Lumina, long Sonora, long Televisions, long Audio, long Oled55, long Oled65, long Soundbar);

    public async Task<long> Create(string entity, object body)
    {
        using var r = await client.PostAsJsonAsync($"/api/data/catalogue/{entity}", body);
        var text = await r.Content.ReadAsStringAsync();
        Assert.True(r.StatusCode == HttpStatusCode.Created, $"{entity}: {(int)r.StatusCode} {text}");
        return JsonDocument.Parse(text).RootElement.GetProperty("id").GetInt64();
    }

    public static object Product(string sku, string name, long brand, long category, string price, string status) =>
        new { sku, name, brand, category, price, warrantyMonths = 12, status };

    /// <summary>Brands Lumina and Sonora; products TV-55-OLED (Lumina, Active), TV-65-OLED (Lumina, Draft) and SB-200
    /// (Sonora, Active).</summary>
    public async Task<Seed> SeedFilterCatalogue()
    {
        var lumina = await Create("Brand", new { name = "Lumina" });
        var sonora = await Create("Brand", new { name = "Sonora" });
        var tv = await Create("Category", new { name = "Televisions" });
        var audio = await Create("Category", new { name = "Audio" });
        var a = await Create("Product", Product("TV-55-OLED", "55\" OLED TV", lumina, tv, "1299.00", "Active"));
        var b = await Create("Product", Product("TV-65-OLED", "65\" OLED TV", lumina, tv, "1999.00", "Draft"));
        var c = await Create("Product", Product("SB-200", "Soundbar 200", sonora, audio, "299.00", "Active"));
        return new(lumina, sonora, tv, audio, a, b, c);
    }

}
