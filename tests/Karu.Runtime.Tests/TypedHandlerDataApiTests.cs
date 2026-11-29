using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Karu.Runtime.Tests;

/// <summary>Runtime over a temp copy of fixtures/typed-handler-data, whose handlers (Runtime.TypedData) use the
/// generated typed handler data calls.</summary>
public sealed class TypedHandlerDataRuntimeFactory() : RuntimeFactory(null, "typed-handler-data", ExtensionFixture.SourcesBeforeBuild);

/// <summary>add-typed-handler-data through the real runtime: a typed query, command and create (a root with a value field
/// and children) do what the string calls do, and a typed call the running contract does not declare is refused with
/// the runtime's message and rolls the command back (design D2).</summary>
public sealed class TypedHandlerDataApiTests : IDisposable
{
    private readonly TypedHandlerDataRuntimeFactory _factory = new();
    private readonly HttpClient _client;

    public TypedHandlerDataApiTests() => _client = _factory.CreateClient();

    public void Dispose()
    {
        _client.Dispose();
        _factory.Dispose();
    }

    private static async Task<JsonElement> Json(HttpResponseMessage r) =>
        JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.Clone();

    private async Task<long> Create(string entity, object body)
    {
        using var r = await _client.PostAsJsonAsync($"/api/data/sales/{entity}", body);
        Assert.True(r.StatusCode == HttpStatusCode.Created, $"{entity}: {(int)r.StatusCode} {await r.Content.ReadAsStringAsync()}");
        return (await Json(r)).GetProperty("id").GetInt64();
    }

    private async Task<(long Cart, long Stock, long Product)> Cart()
    {
        var product = await Create("Product", new { sku = "P-1" });
        var stock = await Create("Stock", new { product, onHand = 10, reserved = 1 });
        var cart = await Create("Cart", new { lines = new[] { new { product, quantity = 3 } } });
        return (cart, stock, product);
    }

    [Fact]
    public async Task Typed_calls_query_run_and_create_through_the_runtime()
    {
        var (cart, stock, product) = await Cart();

        using var r = await _client.PostAsJsonAsync($"/api/command/sales/PlaceOrder/{cart}", new { });

        Assert.True(r.StatusCode == HttpStatusCode.OK, $"{(int)r.StatusCode} {await r.Content.ReadAsStringAsync()}");
        Assert.Equal(4, (await Json(await _client.GetAsync($"/api/data/sales/Stock/{stock}"))).GetProperty("reserved").GetInt32());
        var orders = await Json(await _client.GetAsync("/api/data/sales/Order"));
        var id = Assert.Single(orders.GetProperty("items").EnumerateArray()).GetProperty("id").GetInt64();
        var order = await Json(await _client.GetAsync($"/api/data/sales/Order/{id}"));
        Assert.Equal(("O-" + cart, "Open"), (order.GetProperty("number").GetString(), order.GetProperty("status").GetString()));
        Assert.Equal(("Bern", "CH"), (order.GetProperty("shipping").GetProperty("city").GetString(), order.GetProperty("shipping").GetProperty("country").GetString()));
        var line = Assert.Single(order.GetProperty("lines").EnumerateArray());
        Assert.Equal((product, "P-1", 3), (line.GetProperty("product").GetProperty("id").GetInt64(), line.GetProperty("sku").GetString(), line.GetProperty("quantity").GetInt32()));
    }

    [Fact]
    public async Task An_undeclared_typed_call_is_refused_and_rolls_back()
    {
        var (cart, stock, _) = await Cart();

        using var r = await _client.PostAsJsonAsync($"/api/command/sales/SneakOrder/{cart}", new { });

        Assert.Equal(HttpStatusCode.UnprocessableEntity, r.StatusCode);
        Assert.Equal("""{"errors":[{"field":null,"code":"handler","message":"'Sales.StockByProduct' is not declared in the data capabilities of Sales.Sneak."}]}""",
            await r.Content.ReadAsStringAsync());
        Assert.Equal(0, (await Json(await _client.GetAsync("/api/data/sales/Order"))).GetProperty("total").GetInt32());
        Assert.Equal(1, (await Json(await _client.GetAsync($"/api/data/sales/Stock/{stock}"))).GetProperty("reserved").GetInt32());
    }
}
