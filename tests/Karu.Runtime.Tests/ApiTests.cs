using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

namespace Karu.Runtime.Tests;

/// <summary>Runtime over the sample with brand Lumina and categories Televisions and Audio created through the API.</summary>
public sealed class CatalogueFactory : RuntimeFactory
{
    public long Lumina { get; }
    public long Televisions { get; }
    public long Audio { get; }

    public CatalogueFactory()
    {
        var client = SignedInClient();
        Lumina = Create(client, "Brand", "Lumina");
        Televisions = Create(client, "Category", "Televisions");
        Audio = Create(client, "Category", "Audio");
    }

    public static long Create(HttpClient client, string entity, string name)
    {
        var r = client.PostAsJsonAsync($"/api/data/catalogue/{entity}", new { name }).Result;
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        return r.Content.ReadFromJsonAsync<JsonElement>().Result.GetProperty("id").GetInt64();
    }
}

public class ApiTests : IClassFixture<CatalogueFactory>
{
    private readonly CatalogueFactory _factory;
    private readonly HttpClient _client;

    public ApiTests(CatalogueFactory factory)
    {
        _factory = factory;
        _client = factory.SignedInClient();
    }

    private object Product(string sku, string name = "Phone", string price = "10.00") => new
    {
        sku, name, brand = _factory.Lumina, category = _factory.Audio, price, warrantyMonths = 12,
    };

    /// <summary>A product body as raw JSON; <paramref name="extra"/> is spliced in before the closing brace.</summary>
    private string Raw(string sku, string price = "\"1\"", string extra = "", int warrantyMonths = 1) =>
        $$"""{"sku":"{{sku}}","name":"N","brand":{{_factory.Lumina}},"category":{{_factory.Audio}},"price":{{price}},"warrantyMonths":{{warrantyMonths}}{{extra}}}""";

    private static async Task<JsonElement> Json(HttpResponseMessage r) => (await r.Content.ReadFromJsonAsync<JsonElement>());

    private static void AssertError(JsonElement body, string? field, string code)
    {
        var errors = body.GetProperty("errors").EnumerateArray().ToList();
        Assert.Contains(errors, e =>
            e.GetProperty("code").GetString() == code &&
            (field is null ? e.GetProperty("field").ValueKind == JsonValueKind.Null : e.GetProperty("field").GetString() == field));
    }

    private async Task<HttpResponseMessage> Post(object body, string path = "/api/data/catalogue/Product") =>
        await _client.PostAsJsonAsync(path, body);

    [Fact]
    public async Task Unknown_entity_is_404_naming_it()
    {
        var r = await _client.GetAsync("/api/data/catalogue/Gadget");
        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
        var body = await Json(r);
        AssertError(body, null, "notFound");
        Assert.Contains("catalogue/Gadget", body.GetProperty("errors")[0].GetProperty("message").GetString());
        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync("/api/data/shop/Product")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.PostAsJsonAsync("/api/data/catalogue/Gadget", new { })).StatusCode);
    }

    [Fact]
    public async Task Unknown_api_path_is_404_in_error_shape()
    {
        var r = await _client.GetAsync("/api/nope");
        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
        AssertError(await Json(r), null, "notFound");
    }

    [Fact]
    public async Task Create_returns_201_with_id_and_decimal_string_and_appears_in_list()
    {
        var r = await Post(new
        {
            sku = "TV-55-OLED", name = "55\" OLED TV", brand = _factory.Lumina, category = _factory.Televisions, price = "1299.00",
            warrantyMonths = 24,
        });
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var created = await Json(r);
        Assert.True(created.GetProperty("id").GetInt64() > 0);
        Assert.Equal(_factory.Lumina, created.GetProperty("brand").GetProperty("id").GetInt64());
        Assert.Equal("Lumina", created.GetProperty("brand").GetProperty("display").GetString());
        Assert.Equal("Televisions", created.GetProperty("category").GetProperty("display").GetString());
        Assert.Equal("Draft", created.GetProperty("status").GetString());
        Assert.False(created.TryGetProperty("deletedAt", out _));
        Assert.Equal("1299.00", created.GetProperty("price").GetString());
        Assert.Equal(24, created.GetProperty("warrantyMonths").GetInt32());

        // Design D8: _actions is the last key. manager.dev (Manager, Sales) may update a Draft product but not delete it
        // (delete: [Admin]); publishing is the [System] completion of its ProductApproval, never a user action.
        Assert.Equal("_actions", created.EnumerateObject().Last().Name);
        Assert.Equal("""["update"]""", created.GetProperty("_actions").GetRawText());

        var list = await Json(await _client.GetAsync("/api/data/catalogue/Product?size=100"));
        var item = Assert.Single(list.GetProperty("items").EnumerateArray(), i => i.GetProperty("sku").GetString() == "TV-55-OLED");
        Assert.Equal(created.GetRawText(), item.GetRawText());
    }

    [Fact]
    public async Task Price_as_json_number_is_accepted_and_listed_with_scale()
    {
        var r = await _client.PostAsync("/api/data/catalogue/Product", new StringContent(
            Raw("NUM-1", price: "1299", warrantyMonths: 12), Encoding.UTF8, "application/json")); // premium: PremiumNeedsWarranty needs 12
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        Assert.Equal("1299.00", (await Json(r)).GetProperty("price").GetString());
    }

    [Fact]
    public async Task Several_invalid_fields_give_422_with_one_error_each_and_insert_nothing()
    {
        var before = (await Json(await _client.GetAsync("/api/data/catalogue/Product"))).GetProperty("total").GetInt32();
        var r = await Post(new { name = "X", brand = _factory.Lumina, category = 999, price = "-1", warrantyMonths = 1, status = "Toys" });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, r.StatusCode);
        var body = await Json(r);
        AssertError(body, "sku", "required");
        AssertError(body, "price", "min");
        // status is the sample's state field: any value in a create body is readOnly (commands "Status in a create body")
        AssertError(body, "status", "readOnly");
        AssertError(body, "category", "reference");
        Assert.Equal(4, body.GetProperty("errors").GetArrayLength());
        Assert.Equal(before, (await Json(await _client.GetAsync("/api/data/catalogue/Product"))).GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task Missing_name_has_the_documented_error()
    {
        var r = await Post(new { sku = "M-1", brand = _factory.Lumina, category = _factory.Audio, price = "1", warrantyMonths = 1 });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, r.StatusCode);
        var e = (await Json(r)).GetProperty("errors").EnumerateArray().Single(x => x.GetProperty("field").GetString() == "name");
        Assert.Equal("required", e.GetProperty("code").GetString());
        Assert.Equal("Name is required.", e.GetProperty("message").GetString());
    }

    [Fact]
    public async Task Too_many_decimal_places_is_422_and_not_rounded()
    {
        var r = await Post(Product("DEC-1", price: "9.999"));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, r.StatusCode);
        var e = (await Json(r)).GetProperty("errors").EnumerateArray().Single(x => x.GetProperty("field").GetString() == "price");
        Assert.Contains("2 decimal places", e.GetProperty("message").GetString());
        var list = await Json(await _client.GetAsync("/api/data/catalogue/Product?size=100"));
        Assert.DoesNotContain(list.GetProperty("items").EnumerateArray(), i => i.GetProperty("sku").GetString() == "DEC-1");
    }

    [Fact]
    public async Task Unknown_field_is_422()
    {
        var r = await _client.PostAsync("/api/data/catalogue/Product", new StringContent(
            Raw("UF-1", extra: ",\"colour\":\"red\""), Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, r.StatusCode);
        AssertError(await Json(r), "colour", "unknownField");
    }

    [Fact]
    public async Task Client_sent_id_is_rejected()
    {
        var r = await _client.PostAsync("/api/data/catalogue/Product", new StringContent(
            Raw("ID-1", extra: ",\"id\":5"), Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, r.StatusCode);
        AssertError(await Json(r), "id", "readOnly");
    }

    [Fact]
    public async Task Duplicate_sku_is_422_unique()
    {
        Assert.Equal(HttpStatusCode.Created, (await Post(Product("DUP-1"))).StatusCode);
        var r = await Post(Product("DUP-1"));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, r.StatusCode);
        AssertError(await Json(r), "sku", "unique");
    }

    [Fact]
    public async Task Sort_by_a_reference_orders_by_brand_name()
    {
        foreach (var brand in new[] { "Sonora", "Aurel" })
        {
            var id = CatalogueFactory.Create(_client, "Brand", brand);
            Assert.Equal(HttpStatusCode.Created, (await Post(new
            {
                sku = $"SORT-{brand}", name = "S", brand = id, category = _factory.Audio, price = "1", warrantyMonths = 1,
            })).StatusCode);
        }
        Assert.Equal(HttpStatusCode.Created, (await Post(Product("SORT-Lumina"))).StatusCode);

        var body = await Json(await _client.GetAsync("/api/data/catalogue/Product?sort=brand&size=100"));
        var brands = body.GetProperty("items").EnumerateArray()
            .Where(i => i.GetProperty("sku").GetString()!.StartsWith("SORT-"))
            .Select(i => i.GetProperty("brand").GetProperty("display").GetString()).ToList();
        Assert.Equal(["Aurel", "Lumina", "Sonora"], brands);
        var all = body.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("brand").GetProperty("display").GetString()!).ToList();
        Assert.Equal(all.Order(StringComparer.Ordinal).ToList(), all);
    }

    [Fact]
    public async Task Sample_queries_are_served()
    {
        var all = await Json(await _client.GetAsync("/api/query/catalogue/AllProducts"));
        Assert.Equal(HttpStatusCode.OK, (await _client.GetAsync("/api/query/catalogue/ActiveProducts")).StatusCode);
        Assert.True(all.TryGetProperty("total", out _));
        var lookup = await Json(await _client.GetAsync("/api/lookup/catalogue/Brand?q=lum"));
        Assert.Contains(lookup.GetProperty("items").EnumerateArray(), i => i.GetProperty("display").GetString() == "Lumina");
        // Design D8: query rows and lookup items carry no _actions.
        Assert.Equal(["id", "display"], lookup.GetProperty("items")[0].EnumerateObject().Select(p => p.Name));
        Assert.Equal(HttpStatusCode.Created, (await Post(Product("Q-1"))).StatusCode);
        all = await Json(await _client.GetAsync("/api/query/catalogue/AllProducts?size=100"));
        Assert.All(all.GetProperty("items").EnumerateArray(), i => Assert.False(i.TryGetProperty("_actions", out _)));
    }

    [Fact]
    public async Task Malformed_json_is_400_with_null_field()
    {
        var r = await _client.PostAsync("/api/data/catalogue/Product", new StringContent("{not json", Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        AssertError(await Json(r), null, "malformedJson");
        Assert.True(r.Headers.Contains("X-Karu-Model-Commit"));
    }

    [Theory]
    [InlineData("size=500", "size")]
    [InlineData("sort=cost", "sort")]
    [InlineData("dir=up", "dir")]
    [InlineData("page=0", "page")]
    public async Task Invalid_list_parameter_is_400_naming_it(string query, string parameter)
    {
        var r = await _client.GetAsync("/api/data/catalogue/Product?" + query);
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        var body = await Json(r);
        AssertError(body, parameter, body.GetProperty("errors")[0].GetProperty("code").GetString()!);
    }

    [Fact]
    public async Task Each_invalid_parameter_gets_its_own_error()
    {
        var body = await Json(await _client.GetAsync("/api/data/catalogue/Product?size=500&sort=cost&dir=up"));
        var fields = body.GetProperty("errors").EnumerateArray().Select(e => e.GetProperty("field").GetString()).ToHashSet();
        Assert.Equal(new HashSet<string?> { "size", "sort", "dir" }, fields);
    }

    [Fact]
    public async Task Metadata_has_model_commit_and_pages()
    {
        var r = await _client.GetAsync("/api/metadata");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var body = await Json(r);
        Assert.Equal(RuntimeFactory.Commit, body.GetProperty("modelCommit").GetString());
        Assert.Equal(RuntimeFactory.Commit, r.Headers.GetValues("X-Karu-Model-Commit").Single());
        Assert.Equal("backoffice", body.GetProperty("app").GetProperty("name").GetString());
    }

    [Fact]
    public async Task Header_is_on_200_404_and_422_responses()
    {
        var ok = await _client.GetAsync("/api/data/catalogue/Product");
        var missing = await _client.GetAsync("/api/data/catalogue/Gadget");
        var invalid = await Post(new { });
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, invalid.StatusCode);
        foreach (var r in new[] { ok, missing, invalid })
            Assert.Equal(RuntimeFactory.Commit, r.Headers.GetValues("X-Karu-Model-Commit").Single());
    }
}

/// <summary>Runtime with 25 products (one brand, one category) already created.</summary>
public sealed class ListingFactory : RuntimeFactory
{
    public ListingFactory()
    {
        var client = SignedInClient();
        var brand = CatalogueFactory.Create(client, "Brand", "B");
        var category = CatalogueFactory.Create(client, "Category", "Audio");
        for (var i = 1; i <= 25; i++)
        {
            // names repeat in pairs so that sorting needs the id tie-break
            var r = client.PostAsJsonAsync("/api/data/catalogue/Product", new
            {
                sku = $"SKU-{i:00}", name = $"Name {(i + 1) / 2:00}", brand, category, price = $"{i}.50", warrantyMonths = i,
            }).Result;
            Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        }
    }
}

public class ListingTests : IClassFixture<ListingFactory>
{
    private readonly HttpClient _client;

    public ListingTests(ListingFactory factory) => _client = factory.SignedInClient();

    [Fact]
    public async Task Default_list_is_first_20_by_id()
    {
        var body = await _client.GetFromJsonAsync<JsonElement>("/api/data/catalogue/Product");
        Assert.Equal(25, body.GetProperty("total").GetInt32());
        Assert.Equal(1, body.GetProperty("page").GetInt32());
        Assert.Equal(20, body.GetProperty("size").GetInt32());
        var ids = body.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("id").GetInt64()).ToList();
        Assert.Equal(20, ids.Count);
        Assert.Equal(ids.Order().ToList(), ids);
        Assert.Equal("1.50", body.GetProperty("items")[0].GetProperty("price").GetString());
    }

    [Fact]
    public async Task Sorted_second_page_holds_items_11_to_20_descending_with_id_tie_break()
    {
        var body = await _client.GetFromJsonAsync<JsonElement>("/api/data/catalogue/Product?sort=name&dir=desc&page=2&size=10");
        Assert.Equal(2, body.GetProperty("page").GetInt32());
        Assert.Equal(10, body.GetProperty("size").GetInt32());
        var items = body.GetProperty("items").EnumerateArray().ToList();
        Assert.Equal(10, items.Count);
        // all 25 sorted by name desc then id asc: SKU numbers 25,(23,24),(21,22)...
        var all = Enumerable.Range(1, 25).Select(i => (Name: $"Name {(i + 1) / 2:00}", Sku: $"SKU-{i:00}"))
            .OrderByDescending(x => x.Name, StringComparer.Ordinal).ThenBy(x => x.Sku, StringComparer.Ordinal).Skip(10).Take(10)
            .Select(x => x.Sku).ToList();
        Assert.Equal(all, items.Select(i => i.GetProperty("sku").GetString()!).ToList());
    }
}

public class StaticFilesTests
{
    [Fact]
    public async Task Spa_fallback_serves_index_html_and_api_404_keeps_error_body()
    {
        var web = TestSupport.NewTempDir();
        File.WriteAllText(Path.Combine(web, "index.html"), "<html>karu-index</html>");
        File.WriteAllText(Path.Combine(web, "main.js"), "console.log(1)");
        using var factory = new WebRootRuntimeFactory(web);
        var client = factory.CreateClient();

        // the sample declares roles: static files stay public, every /api call but /api/session needs a user
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/nope")).StatusCode);
        await TestSupport.SignIn(client);

        var page = await client.GetAsync("/catalogue/product");
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        Assert.Contains("karu-index", await page.Content.ReadAsStringAsync());
        Assert.Contains("karu-index", await client.GetStringAsync("/"));
        Assert.Contains("console.log", await client.GetStringAsync("/main.js"));

        var api = await client.GetAsync("/api/nope");
        Assert.Equal(HttpStatusCode.NotFound, api.StatusCode);
        Assert.Contains("\"errors\"", await api.Content.ReadAsStringAsync());
        Assert.Contains("application/json", api.Content.Headers.ContentType!.ToString());
    }
}
