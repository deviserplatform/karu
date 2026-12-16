using System.Net;
using System.Text.Json;

namespace Karu.Runtime.Tests;

/// <summary>Runtime over a temp copy of fixtures/catalogue-views (catalogue-access plus the product views and navigation
/// of design D11, a declared <c>BrandList</c> without views, and <c>BrandSearch</c> with the views <c>Ale</c> and
/// <c>Quoted</c>) in Development.</summary>
public sealed class ViewsRuntimeFactory() : LoggingRuntimeFactory("catalogue-views");

/// <summary>
/// Task 6.1 and 6.2: the <c>view</c> parameter of <c>GET /api/list/{feature}/{Page}</c> (spec data-api "View parameter
/// on list pages", "Invalid view parameter", "Views need no permission of their own"; design D9), over
/// fixtures/catalogue-views. Each test gets its own runtime and database.
/// </summary>
public sealed class ViewApiTests : IDisposable
{
    private const string List = "/api/list/catalogue/ProductList";
    private const string Manager = CommandsApi.Manager;

    private readonly ViewsRuntimeFactory _factory = new();
    private readonly CommandsApi _api;

    public ViewApiTests() => _api = CommandsApi.For(_factory);

    [Fact]
    public Task The_view_scenario_answers_as_expected() => ViewApiCases.ViewsAnswerAsExpected(false);

    public void Dispose() => _factory.Dispose();

    /// <summary>Products TV-55-OLED "OLED 55" (Active), TV-65-OLED "OLED 65" (Draft) and SB-200 "Soundbar 200"
    /// (Draft), as in the spec scenarios, of one brand and category; returns their ids.</summary>
    private async Task<(long Brand, long Category, long[] Products)> Seed()
    {
        var brand = await _api.Create("Brand", new { name = "Lumina" });
        var category = await _api.Create("Category", new { name = "Televisions" });
        return (brand, category,
        [
            await _api.Create("Product", CatalogueApi.Product("TV-55-OLED", "OLED 55", brand, category, "1299.00", "Active")),
            await _api.Create("Product", CatalogueApi.Product("TV-65-OLED", "OLED 65", brand, category, "1999.00", "Draft")),
            await _api.Create("Product", CatalogueApi.Product("SB-200", "Soundbar 200", brand, category, "299.00", "Draft")),
        ]);
    }

    private async Task<Reply> Get(string path, string user = Manager)
    {
        var r = await _api.Get(path, user);
        Assert.Equal(RuntimeFactory.Commit, r.Commit);
        return r;
    }

    private static List<string> Skus(Reply r)
    {
        Assert.True(r.Status == HttpStatusCode.OK, $"{(int)r.Status} {r.Text}");
        return r.Body.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("sku").GetString()!).ToList();
    }

    private static int Total(Reply r) => r.Body.GetProperty("total").GetInt32();

    /// <summary>Asserts one 400 error on field <c>view</c> with <paramref name="code"/> and returns its message.</summary>
    private static string ViewError(Reply r, string code)
    {
        Assert.True(r.Status == HttpStatusCode.BadRequest, $"expected 400, got {(int)r.Status}: {r.Text}");
        var e = r.SingleError();
        Assert.Equal(["field", "code", "message"], e.EnumerateObject().Select(p => p.Name));
        Assert.Equal("view", e.GetProperty("field").GetString());
        Assert.Equal(code, e.GetProperty("code").GetString());
        return e.GetProperty("message").GetString()!;
    }

    [Fact]
    public async Task Draft_products()
    {
        await Seed();
        var r = await Get(List + "?view=DraftProducts");
        Assert.Equal(["TV-65-OLED", "SB-200"], Skus(r));
        Assert.Equal(2, Total(r));
        Assert.Equal(1, r.Body.GetProperty("page").GetInt32());
        Assert.Equal(20, r.Body.GetProperty("size").GetInt32());
        // Rows keep their per-record actions as the last key (manager.dev may update, not delete).
        foreach (var item in r.Body.GetProperty("items").EnumerateArray())
        {
            var last = item.EnumerateObject().Last();
            Assert.Equal(ApiEndpoints.ActionsKey, last.Name);
            Assert.Equal("""["update"]""", last.Value.GetRawText());
            Assert.Equal("Draft", item.GetProperty("status").GetString());
        }
    }

    [Fact]
    public async Task View_and_user_filter_combined()
    {
        await Seed();
        var r = await Get(List + "?view=DraftProducts&f=sku:startsWith:tv");
        Assert.Equal(["TV-65-OLED"], Skus(r));
        Assert.Equal(1, Total(r));
    }

    [Fact]
    public async Task Filter_cannot_widen_a_view()
    {
        await Seed();
        var r = await Get(List + "?view=DraftProducts&f=status:eq:Active");
        Assert.Empty(Skus(r));
        Assert.Equal(0, Total(r));
    }

    [Fact]
    public async Task View_keeps_paging_and_sort()
    {
        await Seed();
        var r = await Get(List + "?view=DraftProducts&sort=sku&dir=asc&size=1&page=2");
        Assert.Equal(["TV-65-OLED"], Skus(r));
        Assert.Equal(2, Total(r));
    }

    [Fact]
    public async Task Empty_view_parameter()
    {
        await Seed();
        var without = await Get(List);
        var empty = await Get(List + "?view=");
        Assert.Equal(HttpStatusCode.OK, empty.Status);
        Assert.Equal(without.Text, empty.Text);
        Assert.Equal(3, Total(empty));
    }

    [Fact]
    public async Task Deleted_records_stay_hidden_in_a_view()
    {
        var (brand, category, _) = await Seed();
        var deleted = await _api.Create("Product", CatalogueApi.Product("TV-75-OLED", "OLED 75", brand, category, "2999.00", "Draft"));
        Assert.Equal(3, Total(await Get(List + "?view=DraftProducts")));
        Assert.Equal(HttpStatusCode.NoContent, (await _api.Delete("Product", deleted, CommandsApi.Admin)).Status);

        var r = await Get(List + "?view=DraftProducts");
        Assert.Equal(["TV-65-OLED", "SB-200"], Skus(r));
        Assert.Equal(2, Total(r));
    }

    [Fact]
    public async Task Unknown_view()
    {
        await Seed();
        var r = await Get(List + "?view=Drafts");
        Assert.Equal("Unknown view 'Drafts' of list page 'catalogue/ProductList'. Views: DraftProducts, ActiveProducts, DiscontinuedProducts.",
            ViewError(r, "unknownView"));
    }

    [Fact]
    public async Task View_names_are_exact()
    {
        var r = await Get(List + "?view=draftproducts");
        Assert.StartsWith("Unknown view 'draftproducts' of list page 'catalogue/ProductList'.", ViewError(r, "unknownView"));
    }

    [Theory]
    [InlineData("?view=DraftProducts&view=ActiveProducts", 2)]
    [InlineData("?view=DraftProducts&view=DraftProducts", 2)]
    [InlineData("?view=&view=", 2)]
    [InlineData("?view=DraftProducts&view=Drafts&view=ActiveProducts", 3)]
    public async Task Two_views(string query, int count)
    {
        var r = await Get(List + query);
        Assert.Equal($"Give at most one view; this request names {count}.", ViewError(r, "viewRepeated"));
    }

    [Fact]
    public async Task View_on_a_list_page_without_views()
    {
        Assert.Equal(HttpStatusCode.OK, (await Get("/api/list/catalogue/BrandList")).Status);
        var r = await Get("/api/list/catalogue/BrandList?view=DraftProducts");
        Assert.Equal("List page 'catalogue/BrandList' declares no views.", ViewError(r, "unknownView"));
        // An empty view is no view there too.
        Assert.Equal(HttpStatusCode.OK, (await Get("/api/list/catalogue/BrandList?view=")).Status);
    }

    [Fact]
    public async Task Unknown_page_is_404_before_the_view_lookup()
    {
        var r = await Get("/api/list/catalogue/Nope?view=Bogus&view=Twice");
        Assert.Equal("Unknown list page 'catalogue/Nope'.", r.Error(HttpStatusCode.NotFound, "notFound"));
    }

    [Fact]
    public async Task Warehouse_uses_a_view()
    {
        await Seed();
        var r = await Get(List + "?view=ActiveProducts", CommandsApi.Warehouse);
        Assert.Equal(["TV-55-OLED"], Skus(r));
        Assert.Equal(1, Total(r));
        // Warehouse may not update or delete products, so its rows carry no actions.
        Assert.Equal("[]", r.Body.GetProperty("items")[0].GetProperty(ApiEndpoints.ActionsKey).GetRawText());
    }

    [Theory]
    [InlineData("?view=Bogus")]
    [InlineData("?view=DraftProducts")]
    [InlineData("?view=DraftProducts&view=ActiveProducts")]
    public async Task Finance_cannot_read_products(string query)
    {
        var r = await Get(List + query, CommandsApi.Finance);
        Assert.Equal("Your roles do not allow read on Product.", r.Error(HttpStatusCode.Forbidden, "forbidden"));
    }

    [Fact]
    public async Task Non_ASCII_text_in_a_view()
    {
        await _api.Create("Brand", new { name = "Ålesund" });
        await _api.Create("Brand", new { name = "alesund" });
        var r = await Get("/api/list/catalogue/BrandSearch?view=Ale");
        Assert.Equal(["alesund"], Names(r));
    }

    [Fact]
    public async Task View_value_is_a_parameter()
    {
        await _api.Create("Brand", new { name = "Lumina" });
        Assert.Empty(Names(await Get("/api/list/catalogue/BrandSearch?view=Quoted")));
        await _api.Create("Brand", new { name = "'; DROP TABLE x; --" });
        Assert.Equal(["'; DROP TABLE x; --"], Names(await Get("/api/list/catalogue/BrandSearch?view=Quoted")));
        Assert.Equal(2, Total(await Get("/api/list/catalogue/BrandSearch")));
    }

    private static List<string> Names(Reply r)
    {
        Assert.True(r.Status == HttpStatusCode.OK, $"{(int)r.Status} {r.Text}");
        return r.Body.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("name").GetString()!).ToList();
    }
}
