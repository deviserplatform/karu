using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Karu.Runtime.Tests;

/// <summary>Runtime over a temp copy of fixtures/reference-snapshots (cart and order lines with <c>refWhen</c>, and the
/// PlaceOrder handler of Runtime.Snapshots built).</summary>
public sealed class ReferenceSnapshotRuntimeFactory() : RuntimeFactory(null, "reference-snapshots", ExtensionFixture.SourcesBeforeBuild);

/// <summary>add-reference-snapshot over HTTP: the entity-references write scenarios (design D6): a collection command's
/// discontinued product is 422 <c>reference</c> at the key input, a line that keeps its product is not checked, and a
/// handler's nested create of a discontinued product is 422 <c>handler</c> with the platform's message. The
/// reference-snapshots scenarios (D3, D4): a new line copies its product's values, a later price change leaves them,
/// and a body that sends one is 422 <c>readOnly</c>.</summary>
public sealed class ReferenceSnapshotApiTests : IDisposable
{
    private readonly ReferenceSnapshotRuntimeFactory _factory = new();
    private readonly HttpClient _client;

    public ReferenceSnapshotApiTests() => _client = _factory.CreateClient();

    public void Dispose()
    {
        _client.Dispose();
        _factory.Dispose();
    }

    private static async Task<JsonElement> Json(HttpResponseMessage r) =>
        JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.Clone();

    private async Task<long> Create(string feature, string entity, object body)
    {
        using var r = await _client.PostAsJsonAsync($"/api/data/{feature}/{entity}", body);
        Assert.True(r.StatusCode == HttpStatusCode.Created, $"{entity}: {(int)r.StatusCode} {await r.Content.ReadAsStringAsync()}");
        return (await Json(r)).GetProperty("id").GetInt64();
    }

    private async Task<(long Active, long Discontinued)> Products()
    {
        var books = await Create("catalogue", "Category", new { name = "Books", taxClass = "Reduced" });
        var active = await Create("catalogue", "Product", new { sku = "P-1", name = "Atlas", price = "12.50", category = books });
        var discontinued = await Create("catalogue", "Product", new { sku = "P-2", name = "Almanac", price = "8.00", category = books, status = "Discontinued" });
        return (active, discontinued);
    }

    private void Discontinue(long product) =>
        TestSupport.Sql(_factory.ModelFolder, $"UPDATE \"catalogue_product\" SET \"status\" = 'Discontinued' WHERE \"id\" = {product}");

    private Task<HttpResponseMessage> Command(string name, long id, object input) =>
        _client.PostAsJsonAsync($"/api/command/sales/{name}/{id}", input);

    [Fact]
    public async Task Add_a_discontinued_product_is_422_reference_at_the_input()
    {
        var (active, discontinued) = await Products();
        var cart = await Create("sales", "Cart", new { lines = new[] { new { product = active, quantity = 1 } } });

        using var r = await Command("AddItem", cart, new { product = discontinued, quantity = 1 });

        Assert.Equal(HttpStatusCode.UnprocessableEntity, r.StatusCode);
        Assert.Equal($$"""{"errors":[{"field":"product","code":"reference","message":"Product {{discontinued}} is not available."}]}""",
            await r.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task A_line_that_keeps_its_product_is_not_checked()
    {
        var (active, _) = await Products();
        var cart = await Create("sales", "Cart", new { lines = new[] { new { product = active, quantity = 1 } } });
        Discontinue(active);

        using var r = await Command("AddItem", cart, new { product = active, quantity = 2 });

        Assert.True(r.StatusCode == HttpStatusCode.OK, $"{(int)r.StatusCode} {await r.Content.ReadAsStringAsync()}");
    }

    [Fact]
    public async Task A_nested_create_of_a_discontinued_product_is_a_handler_error()
    {
        var (active, _) = await Products();
        var cart = await Create("sales", "Cart", new { lines = new[] { new { product = active, quantity = 1 } } });
        Discontinue(active);

        using var r = await Command("PlaceOrder", cart, new { });

        Assert.Equal(HttpStatusCode.UnprocessableEntity, r.StatusCode);
        Assert.Equal($$"""{"errors":[{"field":null,"code":"handler","message":"Product {{active}} is not available."}]}""",
            await r.Content.ReadAsStringAsync());
        var orders = await Json(await _client.GetAsync("/api/data/sales/Order"));
        Assert.Equal(0, orders.GetProperty("total").GetInt32());
    }

    private async Task<JsonElement> Get(string feature, string entity, long id) =>
        await Json(await _client.GetAsync($"/api/data/{feature}/{entity}/{id}"));

    [Fact]
    public async Task A_new_line_copies_its_product_and_keeps_it()
    {
        var (active, _) = await Products();
        var order = await Create("sales", "Order", new { number = "O-1" });

        using (var r = await Command("AddOrderItem", order, new { product = active, quantity = 2 }))
            Assert.True(r.StatusCode == HttpStatusCode.OK, $"{(int)r.StatusCode} {await r.Content.ReadAsStringAsync()}");
        TestSupport.Sql(_factory.ModelFolder, $"UPDATE \"catalogue_product\" SET \"price\" = '15.00' WHERE \"id\" = {active}");
        using (var r = await Command("AddOrderItem", order, new { product = active, quantity = 1 }))
            Assert.True(r.StatusCode == HttpStatusCode.OK, $"{(int)r.StatusCode} {await r.Content.ReadAsStringAsync()}");

        var line = (await Get("sales", "Order", order)).GetProperty("lines")[0];
        Assert.Equal(("P-1", "12.50", "Reduced", 3), (line.GetProperty("sku").GetString(), line.GetProperty("unitPrice").GetString(),
            line.GetProperty("taxClass").GetString(), line.GetProperty("quantity").GetInt32()));
    }

    [Fact]
    public async Task A_body_that_sends_a_snapshot_is_422_readOnly()
    {
        var (active, _) = await Products();
        var order = await Create("sales", "Order", new { number = "O-1", lines = new[] { new { product = active, quantity = 1 } } });
        var line = (await Get("sales", "Order", order)).GetProperty("lines")[0].GetProperty("id").GetInt64();

        using var r = await _client.PutAsJsonAsync($"/api/data/sales/Order/{order}",
            new { number = "O-1", lines = new object[] { new { id = line, product = active, quantity = 1, unitPrice = "0.01" } } });

        Assert.Equal(HttpStatusCode.UnprocessableEntity, r.StatusCode);
        Assert.Equal("""{"errors":[{"field":"lines[0].unitPrice","code":"readOnly","message":"Unit price is copied from Product and cannot be set."}]}""",
            await r.Content.ReadAsStringAsync());
        Assert.Equal("12.50", (await Get("sales", "Order", order)).GetProperty("lines")[0].GetProperty("unitPrice").GetString());
    }
}
