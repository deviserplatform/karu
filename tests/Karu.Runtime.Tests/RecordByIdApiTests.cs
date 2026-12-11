using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

namespace Karu.Runtime.Tests;

/// <summary>
/// Task 8.1: <c>GET</c> and <c>PUT /api/data/{feature}/{Entity}/{id}</c> (data-api spec: Read one record, Update one
/// record, Server-side field rules on update), over fixtures/catalogue-ui. Every response is checked for the
/// <c>X-Karu-Model-Commit</c> header. Each test gets its own runtime and database.
/// </summary>
public sealed class RecordByIdApiTests : IDisposable
{
    private readonly UiRuntimeFactory _factory = new();
    private readonly HttpClient _client;

    public RecordByIdApiTests() => _client = _factory.CreateClient();

    public void Dispose()
    {
        _client.Dispose();
        _factory.Dispose();
    }

    private static void AssertCommit(HttpResponseMessage r) =>
        Assert.Equal(RuntimeFactory.Commit, r.Headers.GetValues("X-Karu-Model-Commit").Single());

    private async Task<(HttpStatusCode Status, JsonElement Body)> Send(HttpRequestMessage request)
    {
        using var r = await _client.SendAsync(request);
        AssertCommit(r);
        var text = await r.Content.ReadAsStringAsync();
        return (r.StatusCode, JsonDocument.Parse(text).RootElement.Clone());
    }

    private Task<(HttpStatusCode Status, JsonElement Body)> Get(string path) => Send(new HttpRequestMessage(HttpMethod.Get, path));

    private Task<(HttpStatusCode Status, JsonElement Body)> Put(string path, object body) =>
        Send(new HttpRequestMessage(HttpMethod.Put, path) { Content = JsonContent.Create(body) });

    private async Task<long> Create(string entity, object body)
    {
        var (status, json) = await Send(new HttpRequestMessage(HttpMethod.Post, $"/api/data/catalogue/{entity}") { Content = JsonContent.Create(body) });
        Assert.True(status == HttpStatusCode.Created, $"{entity}: {(int)status} {json}");
        return json.GetProperty("id").GetInt64();
    }

    private static Dictionary<string, object?> Product(string sku, long brand, long category, string price = "1299.00", string name = "55\" OLED TV") =>
        new() { ["sku"] = sku, ["name"] = name, ["brand"] = brand, ["category"] = category, ["price"] = price, ["warrantyMonths"] = 24, ["status"] = "Active" };

    private sealed record Seed(long Lumina, long Sonora, long Tv, long Oled55, long Oled65);

    /// <summary>Brands Lumina and Sonora, category Televisions, products TV-55-OLED and TV-65-OLED.</summary>
    private async Task<Seed> SeedCatalogue()
    {
        var lumina = await Create("Brand", new { name = "Lumina" });
        var sonora = await Create("Brand", new { name = "Sonora" });
        var tv = await Create("Category", new { name = "Televisions" });
        var a = await Create("Product", Product("TV-55-OLED", lumina, tv));
        var b = await Create("Product", Product("TV-65-OLED", lumina, tv, "1999.00", "65\" OLED TV"));
        return new(lumina, sonora, tv, a, b);
    }

    private void SoftDelete(string table, long id) =>
        TestSupport.Sql(_factory.ModelFolder, $"UPDATE \"{table}\" SET \"deleted_at\" = '2026-10-29T10:00:00.000Z' WHERE \"id\" = {id}");

    private static JsonElement SingleError(JsonElement body) => Assert.Single(body.GetProperty("errors").EnumerateArray());

    private async Task<int> ProductTotal() => (await Get("/api/data/catalogue/Product")).Body.GetProperty("total").GetInt32();

    // --- Read one record ---

    [Fact]
    public async Task Read_a_product()
    {
        var s = await SeedCatalogue();
        var (status, body) = await Get($"/api/data/catalogue/Product/{s.Oled55}");
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(s.Oled55, body.GetProperty("id").GetInt64());
        Assert.Equal("TV-55-OLED", body.GetProperty("sku").GetString());
        Assert.Equal("1299.00", body.GetProperty("price").GetString());
        Assert.Equal($$"""{"id":{{s.Lumina}},"display":"Lumina"}""", body.GetProperty("brand").GetRawText());
        // Design D8: _actions last; without roles every standard action.
        Assert.Equal(["id", "sku", "name", "brand", "category", "price", "warrantyMonths", "status", "_actions"],
            body.EnumerateObject().Select(p => p.Name));
        Assert.Equal("""["update","delete"]""", body.GetProperty("_actions").GetRawText());
        // Same shape as a list item.
        var item = (await Get("/api/data/catalogue/Product")).Body.GetProperty("items")[0];
        Assert.Equal(item.GetRawText(), body.GetRawText());
    }

    [Fact]
    public async Task Soft_deleted_record_is_404_naming_entity_and_id()
    {
        var s = await SeedCatalogue();
        SoftDelete("catalogue_product", s.Oled55);
        var (status, body) = await Get($"/api/data/catalogue/Product/{s.Oled55}");
        Assert.Equal(HttpStatusCode.NotFound, status);
        var e = SingleError(body);
        Assert.Equal(JsonValueKind.Null, e.GetProperty("field").ValueKind);
        Assert.Equal("notFound", e.GetProperty("code").GetString());
        Assert.Equal($"catalogue/Product {s.Oled55} was not found.", e.GetProperty("message").GetString());
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("1.5")]
    [InlineData("007")]
    public async Task Id_that_is_not_a_positive_number_is_404(string id)
    {
        var (status, body) = await Get($"/api/data/catalogue/Product/{id}");
        Assert.Equal(HttpStatusCode.NotFound, status);
        var e = SingleError(body);
        Assert.Equal("notFound", e.GetProperty("code").GetString());
        Assert.Contains("catalogue/Product", e.GetProperty("message").GetString());
        Assert.Contains(id, e.GetProperty("message").GetString());
    }

    [Fact]
    public async Task Unknown_entity_is_404()
    {
        var (status, body) = await Get("/api/data/catalogue/Nope/1");
        Assert.Equal(HttpStatusCode.NotFound, status);
        Assert.Equal("notFound", SingleError(body).GetProperty("code").GetString());
        (status, _) = await Put("/api/data/catalogue/Nope/1", new { name = "x" });
        Assert.Equal(HttpStatusCode.NotFound, status);
    }

    // --- Update one record ---

    [Fact]
    public async Task Change_a_price()
    {
        var s = await SeedCatalogue();
        var body = Product("TV-55-OLED", s.Lumina, s.Tv, "1199.00");
        var (status, stored) = await Put($"/api/data/catalogue/Product/{s.Oled55}", body);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(s.Oled55, stored.GetProperty("id").GetInt64());
        Assert.Equal("1199.00", stored.GetProperty("price").GetString());
        Assert.Equal($$"""{"id":{{s.Lumina}},"display":"Lumina"}""", stored.GetProperty("brand").GetRawText());

        var (_, read) = await Get($"/api/data/catalogue/Product/{s.Oled55}");
        Assert.Equal("1199.00", read.GetProperty("price").GetString());
        Assert.Equal(stored.GetRawText(), read.GetRawText());
    }

    [Fact]
    public async Task Required_field_left_out_is_422_and_record_unchanged()
    {
        var s = await SeedCatalogue();
        var (_, before) = await Get($"/api/data/catalogue/Product/{s.Oled55}");
        var body = Product("TV-55-OLED", s.Lumina, s.Tv, "1.00");
        body.Remove("name");
        var (status, errors) = await Put($"/api/data/catalogue/Product/{s.Oled55}", body);
        Assert.Equal((HttpStatusCode)422, status);
        var e = SingleError(errors);
        Assert.Equal("name", e.GetProperty("field").GetString());
        Assert.Equal("required", e.GetProperty("code").GetString());
        Assert.Equal(before.GetRawText(), (await Get($"/api/data/catalogue/Product/{s.Oled55}")).Body.GetRawText());
    }

    [Fact]
    public async Task Update_a_missing_record_is_404_and_inserts_nothing()
    {
        var s = await SeedCatalogue();
        var (status, body) = await Put("/api/data/catalogue/Product/999", Product("NEW-1", s.Lumina, s.Tv));
        Assert.Equal(HttpStatusCode.NotFound, status);
        Assert.Equal("catalogue/Product 999 was not found.", SingleError(body).GetProperty("message").GetString());
        Assert.Equal(2, await ProductTotal());
        Assert.Equal(HttpStatusCode.NotFound, (await Get("/api/data/catalogue/Product/999")).Status);
    }

    [Fact]
    public async Task Update_a_soft_deleted_record_is_404()
    {
        var s = await SeedCatalogue();
        SoftDelete("catalogue_product", s.Oled55);
        var (status, _) = await Put($"/api/data/catalogue/Product/{s.Oled55}", Product("TV-55-OLED", s.Lumina, s.Tv));
        Assert.Equal(HttpStatusCode.NotFound, status);
    }

    [Fact]
    public async Task Update_with_a_non_numeric_id_is_404()
    {
        var s = await SeedCatalogue();
        var (status, body) = await Put("/api/data/catalogue/Product/abc", Product("TV-55-OLED", s.Lumina, s.Tv));
        Assert.Equal(HttpStatusCode.NotFound, status);
        Assert.Equal("catalogue/Product abc was not found.", SingleError(body).GetProperty("message").GetString());
    }

    // --- Server-side field rules on update ---

    [Fact]
    public async Task Keep_its_own_unique_value()
    {
        var s = await SeedCatalogue();
        var (status, stored) = await Put($"/api/data/catalogue/Product/{s.Oled55}", Product("TV-55-OLED", s.Lumina, s.Tv, "1249.50"));
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("TV-55-OLED", stored.GetProperty("sku").GetString());
    }

    [Fact]
    public async Task Take_another_records_unique_value_is_422_and_record_unchanged()
    {
        var s = await SeedCatalogue();
        var (_, before) = await Get($"/api/data/catalogue/Product/{s.Oled65}");
        var (status, errors) = await Put($"/api/data/catalogue/Product/{s.Oled65}", Product("TV-55-OLED", s.Lumina, s.Tv));
        Assert.Equal((HttpStatusCode)422, status);
        var e = SingleError(errors);
        Assert.Equal("sku", e.GetProperty("field").GetString());
        Assert.Equal("unique", e.GetProperty("code").GetString());
        Assert.Contains("already used", e.GetProperty("message").GetString());
        Assert.Equal(before.GetRawText(), (await Get($"/api/data/catalogue/Product/{s.Oled65}")).Body.GetRawText());
    }

    [Fact]
    public async Task Id_in_the_body_is_422_and_neither_product_changes()
    {
        var s = await SeedCatalogue();
        var (_, a) = await Get($"/api/data/catalogue/Product/{s.Oled55}");
        var (_, b) = await Get($"/api/data/catalogue/Product/{s.Oled65}");
        var body = Product("TV-55-OLED", s.Lumina, s.Tv, "1.00");
        body["id"] = s.Oled65;
        var (status, errors) = await Put($"/api/data/catalogue/Product/{s.Oled55}", body);
        Assert.Equal((HttpStatusCode)422, status);
        Assert.Contains(errors.GetProperty("errors").EnumerateArray(), e => e.GetProperty("field").GetString() == "id");
        Assert.Equal(a.GetRawText(), (await Get($"/api/data/catalogue/Product/{s.Oled55}")).Body.GetRawText());
        Assert.Equal(b.GetRawText(), (await Get($"/api/data/catalogue/Product/{s.Oled65}")).Body.GetRawText());
    }

    [Fact]
    public async Task Reference_to_a_deleted_record_is_422()
    {
        var s = await SeedCatalogue();
        SoftDelete("catalogue_brand", s.Sonora);
        var (status, errors) = await Put($"/api/data/catalogue/Product/{s.Oled55}", Product("TV-55-OLED", s.Sonora, s.Tv));
        Assert.Equal((HttpStatusCode)422, status);
        var e = SingleError(errors);
        Assert.Equal("brand", e.GetProperty("field").GetString());
        Assert.Equal("reference", e.GetProperty("code").GetString());
    }

    [Fact]
    public async Task Malformed_json_is_400()
    {
        var s = await SeedCatalogue();
        var (status, errors) = await Send(new HttpRequestMessage(HttpMethod.Put, $"/api/data/catalogue/Product/{s.Oled55}")
        {
            Content = new StringContent("{\"sku\": ", Encoding.UTF8, "application/json"),
        });
        Assert.Equal(HttpStatusCode.BadRequest, status);
        var e = SingleError(errors);
        Assert.Equal(JsonValueKind.Null, e.GetProperty("field").ValueKind);
        Assert.Equal("malformedJson", e.GetProperty("code").GetString());
    }
}
