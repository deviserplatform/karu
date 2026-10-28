using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

namespace Karu.Runtime.Tests;

public class ApiTests : IClassFixture<RuntimeFactory>
{
    private readonly RuntimeFactory _factory;
    private readonly HttpClient _client;

    public ApiTests(RuntimeFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
    }

    private static object Product(string sku, string name = "Phone", string price = "10.00") => new
    {
        sku, name, brand = "Lumina", category = "Phones", price, warrantyMonths = 12,
    };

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
            sku = "TV-55-OLED", name = "55\" OLED TV", brand = "Lumina", category = "Televisions", price = "1299.00", warrantyMonths = 24,
        });
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var created = await Json(r);
        Assert.True(created.GetProperty("id").GetInt64() > 0);
        Assert.Equal("1299.00", created.GetProperty("price").GetString());
        Assert.Equal(24, created.GetProperty("warrantyMonths").GetInt32());

        var list = await Json(await _client.GetAsync("/api/data/catalogue/Product?size=100"));
        Assert.Contains(list.GetProperty("items").EnumerateArray(), i => i.GetProperty("sku").GetString() == "TV-55-OLED");
    }

    [Fact]
    public async Task Price_as_json_number_is_accepted_and_listed_with_scale()
    {
        var r = await _client.PostAsync("/api/data/catalogue/Product", new StringContent(
            """{"sku":"NUM-1","name":"N","brand":"B","category":"Audio","price":1299,"warrantyMonths":1}""", Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        Assert.Equal("1299.00", (await Json(r)).GetProperty("price").GetString());
    }

    [Fact]
    public async Task Several_invalid_fields_give_422_with_one_error_each_and_insert_nothing()
    {
        var before = (await Json(await _client.GetAsync("/api/data/catalogue/Product"))).GetProperty("total").GetInt32();
        var r = await Post(new { name = "X", brand = "B", category = "Toys", price = "-1", warrantyMonths = 1 });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, r.StatusCode);
        var body = await Json(r);
        AssertError(body, "sku", "required");
        AssertError(body, "price", "min");
        AssertError(body, "category", "enum");
        Assert.Equal(before, (await Json(await _client.GetAsync("/api/data/catalogue/Product"))).GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task Missing_name_has_the_documented_error()
    {
        var r = await Post(new { sku = "M-1", brand = "B", category = "Audio", price = "1", warrantyMonths = 1 });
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
            """{"sku":"UF-1","name":"N","brand":"B","category":"Audio","price":"1","warrantyMonths":1,"colour":"red"}""", Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, r.StatusCode);
        AssertError(await Json(r), "colour", "unknownField");
    }

    [Fact]
    public async Task Client_sent_id_is_rejected()
    {
        var r = await _client.PostAsync("/api/data/catalogue/Product", new StringContent(
            """{"id":5,"sku":"ID-1","name":"N","brand":"B","category":"Audio","price":"1","warrantyMonths":1}""", Encoding.UTF8, "application/json"));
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

/// <summary>Runtime with 25 products already created.</summary>
public sealed class ListingFactory : RuntimeFactory
{
    public ListingFactory()
    {
        var client = CreateClient();
        for (var i = 1; i <= 25; i++)
        {
            // names repeat in pairs so that sorting needs the id tie-break
            var r = client.PostAsJsonAsync("/api/data/catalogue/Product", new
            {
                sku = $"SKU-{i:00}", name = $"Name {(i + 1) / 2:00}", brand = "B", category = "Audio", price = $"{i}.50", warrantyMonths = i,
            }).Result;
            Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        }
    }
}

public class ListingTests : IClassFixture<ListingFactory>
{
    private readonly HttpClient _client;

    public ListingTests(ListingFactory factory) => _client = factory.CreateClient();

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
