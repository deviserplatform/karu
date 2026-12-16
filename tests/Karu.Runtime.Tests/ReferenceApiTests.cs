using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Karu.Runtime.Tests;

/// <summary>
/// References, named queries, lookups and soft-delete reads end to end, over fixtures/catalogue-refs. Each test gets
/// its own runtime and database, because the scenarios need exact sets of records.
/// </summary>
public sealed class ReferenceApiTests : IDisposable
{
    private readonly RefsRuntimeFactory _factory = new();
    private readonly HttpClient _client;

    public ReferenceApiTests() => _client = _factory.CreateClient();

    [Fact]
    public Task The_scenario_serves_the_expected_json() => RefsApiCases.ServesTheExpectedJson(false);

    public void Dispose()
    {
        _client.Dispose();
        _factory.Dispose();
    }

    private static async Task<JsonElement> Json(HttpResponseMessage r) => await r.Content.ReadFromJsonAsync<JsonElement>();

    private async Task<long> Create(string entity, object body)
    {
        var r = await _client.PostAsJsonAsync($"/api/data/catalogue/{entity}", body);
        Assert.True(r.StatusCode == HttpStatusCode.Created, $"{entity}: {(int)r.StatusCode} {await r.Content.ReadAsStringAsync()}");
        return (await Json(r)).GetProperty("id").GetInt64();
    }

    private Task<long> Brand(string name) => Create("Brand", new { name });

    private Task<long> Category(string name, long? parent = null) => Create("Category", new { name, parent });

    private static object Product(string sku, string name, long brand, long category, string price = "10.00", string status = "Draft") =>
        new { sku, name, brand, category, price, warrantyMonths = 12, status };

    private void SoftDelete(string table, long id) =>
        TestSupport.Sql(_factory.ModelFolder, $"UPDATE \"{table}\" SET \"deleted_at\" = '2026-10-29T10:00:00.000Z' WHERE \"id\" = {id}");

    private static List<string> Names(JsonElement page, string key = "name") =>
        page.GetProperty("items").EnumerateArray().Select(i => i.GetProperty(key).GetString()!).ToList();

    private static List<JsonElement> Errors(JsonElement body) => body.GetProperty("errors").EnumerateArray().ToList();

    private async Task<int> ProductCount() =>
        (await Json(await _client.GetAsync("/api/data/catalogue/Product"))).GetProperty("total").GetInt32();

    // --- entity-references / data-api: reads ---

    [Fact]
    public async Task Reference_is_listed_as_id_and_display()
    {
        var lumina = await Brand("Lumina");
        var tv = await Category("Televisions");
        var r = await _client.PostAsJsonAsync("/api/data/catalogue/Product", Product("TV-55-OLED", "55\" OLED TV", lumina, tv, "1299.00"));
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var created = await Json(r);
        Assert.Equal($$"""{"id":{{lumina}},"display":"Lumina"}""", created.GetProperty("brand").GetRawText());

        var item = (await Json(await _client.GetAsync("/api/data/catalogue/Product"))).GetProperty("items")[0];
        Assert.Equal($$"""{"id":{{lumina}},"display":"Lumina"}""", item.GetProperty("brand").GetRawText());
        Assert.Equal($$"""{"id":{{tv}},"display":"Televisions"}""", item.GetProperty("category").GetRawText());
        Assert.Equal("1299.00", item.GetProperty("price").GetString());
    }

    [Fact]
    public async Task Category_without_parent_is_null_and_with_parent_is_an_object()
    {
        var tv = await Category("Televisions");
        await Category("OLED", tv);
        var items = (await Json(await _client.GetAsync("/api/data/catalogue/Category"))).GetProperty("items");
        Assert.Equal(JsonValueKind.Null, items[0].GetProperty("parent").ValueKind);
        Assert.Equal($$"""{"id":{{tv}},"display":"Televisions"}""", items[1].GetProperty("parent").GetRawText());
    }

    [Fact]
    public async Task Sort_by_a_reference_orders_by_display_text()
    {
        var cat = await Category("Audio");
        foreach (var (brand, sku) in new[] { ("Sonora", "S"), ("Lumina", "L"), ("Aurel", "A") })
            await Create("Product", Product(sku, "P " + sku, await Brand(brand), cat));
        var page = await Json(await _client.GetAsync("/api/data/catalogue/Product?sort=brand"));
        Assert.Equal(["A", "L", "S"], Names(page, "sku"));
    }

    // --- entity-references / data-api: writes ---

    [Fact]
    public async Task Unknown_brand_is_422_reference_and_inserts_nothing()
    {
        var cat = await Category("Audio");
        var r = await _client.PostAsJsonAsync("/api/data/catalogue/Product", Product("X-1", "X", 999, cat));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, r.StatusCode);
        var e = Assert.Single(Errors(await Json(r)));
        Assert.Equal("""{"field":"brand","code":"reference","message":"Brand 999 does not exist."}""", e.GetRawText());
        Assert.Equal(0, await ProductCount());
    }

    [Fact]
    public async Task Deleted_brand_is_422_reference()
    {
        var brand = await Brand("Lumen");
        var cat = await Category("Audio");
        SoftDelete("catalogue_brand", brand);
        var r = await _client.PostAsJsonAsync("/api/data/catalogue/Product", Product("X-1", "X", brand, cat));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, r.StatusCode);
        var e = Assert.Single(Errors(await Json(r)));
        Assert.Equal("brand", e.GetProperty("field").GetString());
        Assert.Equal("reference", e.GetProperty("code").GetString());
    }

    [Fact]
    public async Task Reference_that_is_not_a_number_is_422_type()
    {
        var cat = await Category("Audio");
        var r = await _client.PostAsJsonAsync("/api/data/catalogue/Product",
            new { sku = "X-1", name = "X", brand = "Lumina", category = cat, price = "1.00", warrantyMonths = 1, status = "Draft" });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, r.StatusCode);
        var e = Assert.Single(Errors(await Json(r)));
        Assert.Equal("brand", e.GetProperty("field").GetString());
        Assert.Equal("type", e.GetProperty("code").GetString());
    }

    [Fact]
    public async Task Several_invalid_fields_including_a_reference_give_one_error_each()
    {
        var brand = await Brand("Lumina");
        var r = await _client.PostAsJsonAsync("/api/data/catalogue/Product",
            new { name = "X", brand, category = 999, price = "-1", warrantyMonths = 1, status = "Toys" });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, r.StatusCode);
        var errors = Errors(await Json(r));
        Assert.Equal(["sku", "category", "price", "status"], errors.Select(e => e.GetProperty("field").GetString()).ToList());
        Assert.Equal("reference", errors[1].GetProperty("code").GetString());
        Assert.Equal("Category 999 does not exist.", errors[1].GetProperty("message").GetString());
        Assert.Equal(0, await ProductCount());
    }

    // --- lookups ---

    [Fact]
    public async Task Lookup_lists_live_brands_by_display_text()
    {
        var sonora = await Brand("Sonora");
        var lumina = await Brand("Lumina");
        SoftDelete("catalogue_brand", await Brand("Lumen"));
        var r = await _client.GetAsync("/api/lookup/catalogue/Brand");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal($$"""{"items":[{"id":{{lumina}},"display":"Lumina"},{"id":{{sonora}},"display":"Sonora"}],"total":2}""",
            await r.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Lookup_search_text_keeps_matching_records()
    {
        await Brand("Lumina");
        await Brand("Sonora");
        var body = await Json(await _client.GetAsync("/api/lookup/catalogue/Brand?q=lum"));
        Assert.Equal(["Lumina"], Names(body, "display"));
        Assert.Equal(1, body.GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task Lookup_wildcard_in_search_text_is_literal()
    {
        await Brand("Lumina");
        await Brand("100% Audio");
        var body = await Json(await _client.GetAsync("/api/lookup/catalogue/Brand?q=%25"));
        Assert.Equal(["100% Audio"], Names(body, "display"));
    }

    [Fact]
    public async Task Lookup_invalid_size_is_400_naming_size()
    {
        var r = await _client.GetAsync("/api/lookup/catalogue/Brand?size=500");
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        var e = Assert.Single(Errors(await Json(r)));
        Assert.Equal("size", e.GetProperty("field").GetString());
    }

    [Fact]
    public async Task Lookup_size_limits_items_but_not_total()
    {
        foreach (var n in new[] { "A", "B", "C" }) await Brand(n);
        var body = await Json(await _client.GetAsync("/api/lookup/catalogue/Brand?size=2"));
        Assert.Equal(["A", "B"], Names(body, "display"));
        Assert.Equal(3, body.GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task Lookup_of_unknown_entity_is_404()
    {
        var r = await _client.GetAsync("/api/lookup/catalogue/Gadget");
        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
        var e = Assert.Single(Errors(await Json(r)));
        Assert.Equal("notFound", e.GetProperty("code").GetString());
        Assert.Contains("catalogue/Gadget", e.GetProperty("message").GetString());
    }

    // --- named queries ---

    private async Task<(long Lumina, long Sonora)> SeedProducts()
    {
        var lumina = await Brand("Lumina");
        var sonora = await Brand("Sonora");
        var tv = await Category("Televisions");
        await Create("Product", Product("B", "Beta", lumina, tv, "1299", "Active"));
        await Create("Product", Product("A", "Alpha", sonora, tv, "5.00", "Draft"));
        await Create("Product", Product("G", "Gamma", sonora, tv, "20.00", "Active"));
        return (lumina, sonora);
    }

    [Fact]
    public async Task Active_products_query()
    {
        await SeedProducts();
        var r = await _client.GetAsync("/api/query/catalogue/ActiveProducts");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var body = await Json(r);
        Assert.Equal(["Beta", "Gamma"], Names(body));
        Assert.Equal(2, body.GetProperty("total").GetInt32());
        Assert.Equal(1, body.GetProperty("page").GetInt32());
        Assert.Equal(20, body.GetProperty("size").GetInt32());
        var first = body.GetProperty("items")[0];
        Assert.Equal("Lumina", first.GetProperty("brand.name").GetString());
        Assert.True(first.GetProperty("id").GetInt64() > 0);
        Assert.Equal(["id", "sku", "name", "brand.name", "category.name", "price", "status"],
            first.EnumerateObject().Select(p => p.Name).ToList());
    }

    [Fact]
    public async Task Decimal_in_a_query_row_is_a_string_with_scale_digits()
    {
        await SeedProducts();
        var body = await Json(await _client.GetAsync("/api/query/catalogue/AllProducts"));
        var beta = body.GetProperty("items").EnumerateArray().Single(i => i.GetProperty("name").GetString() == "Beta");
        Assert.Equal("1299.00", beta.GetProperty("price").GetString());
    }

    [Fact]
    public async Task Unset_reference_on_a_path_is_null_and_a_selected_reference_is_an_object()
    {
        var lumina = await Brand("Lumina");
        var tv = await Category("Televisions");
        await Create("Product", Product("T", "TV", lumina, tv));
        var item = (await Json(await _client.GetAsync("/api/query/catalogue/ProductTree"))).GetProperty("items")[0];
        Assert.Equal(JsonValueKind.Null, item.GetProperty("category.parent.name").ValueKind);
        Assert.Equal($$"""{"id":{{lumina}},"display":"Lumina"}""", item.GetProperty("brand").GetRawText());
    }

    [Fact]
    public async Task Unknown_query_is_404_naming_it()
    {
        var r = await _client.GetAsync("/api/query/catalogue/CheapProducts");
        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
        var e = Assert.Single(Errors(await Json(r)));
        Assert.Equal("notFound", e.GetProperty("code").GetString());
        Assert.Contains("catalogue/CheapProducts", e.GetProperty("message").GetString());
        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync("/api/query/shop/AllProducts")).StatusCode);
    }

    [Fact]
    public async Task Sort_by_a_selected_path()
    {
        await SeedProducts();
        var body = await Json(await _client.GetAsync("/api/query/catalogue/AllProducts?sort=brand.name&dir=desc"));
        // Sonora (Alpha, Gamma, by id) then Lumina (Beta).
        Assert.Equal(["Alpha", "Gamma", "Beta"], Names(body));
    }

    [Fact]
    public async Task Sort_by_a_path_not_selected_is_400_listing_the_paths()
    {
        var r = await _client.GetAsync("/api/query/catalogue/AllProducts?sort=warrantyMonths");
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        var e = Assert.Single(Errors(await Json(r)));
        Assert.Equal("sort", e.GetProperty("field").GetString());
        Assert.Contains("sku, name, brand.name, category.name, price, status", e.GetProperty("message").GetString());
    }

    [Fact]
    public async Task Query_paging_parameters_are_validated()
    {
        var r = await _client.GetAsync("/api/query/catalogue/AllProducts?size=500&dir=up");
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Equal(["size", "dir"], Errors(await Json(r)).Select(e => e.GetProperty("field").GetString()).ToList());
    }

    [Fact]
    public async Task Model_commit_header_is_on_query_and_lookup_responses()
    {
        foreach (var path in new[]
                 {
                     "/api/query/catalogue/AllProducts", "/api/query/catalogue/CheapProducts",
                     "/api/lookup/catalogue/Brand", "/api/lookup/catalogue/Brand?size=0",
                 })
        {
            var r = await _client.GetAsync(path);
            Assert.Equal(RuntimeFactory.Commit, r.Headers.GetValues("X-Karu-Model-Commit").Single());
        }
    }

    // --- soft delete, end to end ---

    [Fact]
    public async Task Product_deleted_by_sql_is_missing_from_list_query_and_lookup()
    {
        var brand = await Brand("Lumina");
        var cat = await Category("Audio");
        var ids = new List<long>();
        foreach (var n in new[] { "One", "Two", "Three" }) ids.Add(await Create("Product", Product(n, n, brand, cat)));
        SoftDelete("catalogue_product", ids[1]);

        var list = await Json(await _client.GetAsync("/api/data/catalogue/Product"));
        Assert.Equal(2, list.GetProperty("total").GetInt32());
        Assert.Equal(["One", "Three"], Names(list));

        var query = await Json(await _client.GetAsync("/api/query/catalogue/AllProducts"));
        Assert.Equal(2, query.GetProperty("total").GetInt32());
        Assert.Equal(["One", "Three"], Names(query));

        var lookup = await Json(await _client.GetAsync("/api/lookup/catalogue/Product"));
        Assert.Equal(2, lookup.GetProperty("total").GetInt32());
        Assert.Equal(["One", "Three"], Names(lookup, "display"));
    }

    [Fact]
    public async Task Deleted_sku_can_be_reused_and_live_sku_cannot()
    {
        var brand = await Brand("Lumina");
        var cat = await Category("Audio");
        SoftDelete("catalogue_product", await Create("Product", Product("TV-55-OLED", "Old", brand, cat)));

        var reuse = await _client.PostAsJsonAsync("/api/data/catalogue/Product", Product("TV-55-OLED", "New", brand, cat));
        Assert.Equal(HttpStatusCode.Created, reuse.StatusCode);

        var again = await _client.PostAsJsonAsync("/api/data/catalogue/Product", Product("TV-55-OLED", "Third", brand, cat));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, again.StatusCode);
        var e = Assert.Single(Errors(await Json(again)));
        Assert.Equal("sku", e.GetProperty("field").GetString());
        Assert.Equal("unique", e.GetProperty("code").GetString());
    }

    [Fact]
    public async Task No_response_contains_deletedAt()
    {
        var brand = await Brand("Lumina");
        var cat = await Category("Audio");
        var created = await _client.PostAsJsonAsync("/api/data/catalogue/Product", Product("A", "A", brand, cat));
        var bodies = new List<string> { await created.Content.ReadAsStringAsync() };
        foreach (var path in new[]
                 {
                     "/api/data/catalogue/Product", "/api/data/catalogue/Brand", "/api/data/catalogue/Category",
                     "/api/query/catalogue/AllProducts", "/api/query/catalogue/ProductTree",
                     "/api/lookup/catalogue/Product", "/api/lookup/catalogue/Brand",
                 })
            bodies.Add(await (await _client.GetAsync(path)).Content.ReadAsStringAsync());
        Assert.All(bodies, b => Assert.DoesNotContain("deletedAt", b, StringComparison.OrdinalIgnoreCase));
        Assert.All(bodies, b => Assert.DoesNotContain("deleted_at", b, StringComparison.OrdinalIgnoreCase));
    }
}
