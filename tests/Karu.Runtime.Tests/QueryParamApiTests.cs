using System.Net;
using System.Text.Json;

namespace Karu.Runtime.Tests;

/// <summary>
/// add-sql-queries task 8.1: YAML query parameters (<c>p.&lt;name&gt;</c>) on <c>/api/query</c> and <c>/api/list</c>
/// (named-queries "Parameters on the query and list endpoints", "Omitted optional parameters") over fixtures/sql-report:
/// <c>AllProducts</c> (optional <c>maxPrice</c>) behind <c>ProductList</c>, and <c>ProductsOfBrand</c> (required ref
/// <c>brand</c>, optional <c>maxPrice</c>) behind <c>BrandProductList</c>.
/// </summary>
public class QueryParamApiTests(SqlReportRuntimeFactory factory) : IClassFixture<SqlReportRuntimeFactory>
{
    private readonly CommandsApi _api = CommandsApi.For(factory);

    private static List<string> Skus(Reply r) =>
        [.. r.Body.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("sku").GetString()!)];

    private static JsonElement OneError(Reply r, HttpStatusCode status, string field, string code)
    {
        Assert.True(r.Status == status, $"expected {(int)status}, got {(int)r.Status}: {r.Text}");
        var e = r.SingleError();
        Assert.Equal(field, e.GetProperty("field").GetString());
        Assert.Equal(code, e.GetProperty("code").GetString());
        return e;
    }

    /// <summary>Three products of one new brand priced 100.00, 250.00 and 999.00.</summary>
    private async Task<(long Brand, string Prefix)> Seed()
    {
        var prefix = CommandsApi.Unique("QP");
        var brand = await _api.Create("Brand", new { name = prefix });
        var category = await _api.Create("Category", new { name = prefix });
        foreach (var (price, n) in new[] { ("100.00", 1), ("250.00", 2), ("999.00", 3) })
            await _api.Create("Product", SqlReportData.Product($"{prefix}-{n}", prefix, brand, category, price));
        return (brand, prefix);
    }

    [Fact]
    public async Task Missing_required_parameter_is_422_with_one_error_on_the_parameter()
    {
        var r = await _api.Get("/api/query/catalogue/ProductsOfBrand", CommandsApi.Manager);
        var e = OneError(r, HttpStatusCode.UnprocessableEntity, "p.brand", "paramRequired");
        Assert.Equal("Brand is required.", e.GetProperty("message").GetString());
        Assert.Equal(RuntimeFactory.Commit, r.Commit);

        // An empty value counts as absent.
        r = await _api.Get("/api/list/catalogue/BrandProductList?p.brand=", CommandsApi.Manager);
        OneError(r, HttpStatusCode.UnprocessableEntity, "p.brand", "paramRequired");
    }

    [Fact]
    public async Task Invalid_value_is_422_paramInvalid_naming_the_expected_form()
    {
        var r = await _api.Get("/api/list/catalogue/ProductList?p.maxPrice=cheap", CommandsApi.Manager);
        var e = OneError(r, HttpStatusCode.UnprocessableEntity, "p.maxPrice", "paramInvalid");
        Assert.Equal("Max price needs a number such as 12.50.", e.GetProperty("message").GetString());

        r = await _api.Get("/api/query/catalogue/ProductsOfBrand?p.brand=lumina", CommandsApi.Manager);
        e = OneError(r, HttpStatusCode.UnprocessableEntity, "p.brand", "paramInvalid");
        Assert.Equal("Brand needs the id of a brand.", e.GetProperty("message").GetString());
    }

    [Fact]
    public async Task Required_and_invalid_errors_come_together_in_one_422()
    {
        var r = await _api.Get("/api/query/catalogue/ProductsOfBrand?p.maxPrice=cheap", CommandsApi.Manager);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, r.Status);
        var errors = r.Body.GetProperty("errors").EnumerateArray().Select(e => (e.GetProperty("field").GetString(), e.GetProperty("code").GetString())).ToList();
        Assert.Equal([("p.brand", "paramRequired"), ("p.maxPrice", "paramInvalid")], errors.OrderBy(e => e.Item1, StringComparer.Ordinal));
    }

    [Theory]
    [InlineData("/api/list/catalogue/ProductList?p.minPrice=1")]
    [InlineData("/api/query/catalogue/AllProducts?p.minPrice=1")]
    public async Task Undeclared_parameter_in_the_request_is_400_listing_the_declared_ones(string path)
    {
        var r = await _api.Get(path, CommandsApi.Manager);
        var e = OneError(r, HttpStatusCode.BadRequest, "p.minPrice", "unknownParam");
        Assert.Equal("Unknown parameter 'minPrice' of query AllProducts. Parameters: maxPrice.", e.GetProperty("message").GetString());
    }

    [Fact]
    public async Task Repeated_parameter_is_400_and_beats_a_bad_value()
    {
        var r = await _api.Get("/api/query/catalogue/AllProducts?p.maxPrice=cheap&p.maxPrice=5", CommandsApi.Manager);
        var e = OneError(r, HttpStatusCode.BadRequest, "p.maxPrice", "paramRepeated");
        Assert.Equal("Give p.maxPrice once; this request gives it 2 times.", e.GetProperty("message").GetString());
    }

    [Fact]
    public async Task Permission_is_checked_before_the_parameters()
    {
        // finance.dev may read nothing of the catalogue.
        var r = await _api.Get("/api/list/catalogue/ProductList?p.maxPrice=cheap", CommandsApi.Finance);
        Assert.Equal("Your roles do not allow read on Product.", r.Error(HttpStatusCode.Forbidden, "forbidden"));
        r = await _api.Get("/api/query/catalogue/ProductsOfBrand", CommandsApi.Finance);
        Assert.Equal("Your roles do not allow read on Product.", r.Error(HttpStatusCode.Forbidden, "forbidden"));
    }

    [Fact]
    public async Task A_400_sort_error_with_a_missing_required_parameter_answers_400_only()
    {
        var r = await _api.Get("/api/query/catalogue/ProductsOfBrand?sort=warrantyMonths", CommandsApi.Manager);
        Assert.Equal(HttpStatusCode.BadRequest, r.Status);
        var e = r.SingleError();
        Assert.Equal("sort", e.GetProperty("field").GetString());
        Assert.Equal("notSelectable", e.GetProperty("code").GetString());

        // The same through the list page, with an unknown parameter next to the missing one.
        r = await _api.Get("/api/list/catalogue/BrandProductList?sort=warrantyMonths&p.zzz=1", CommandsApi.Manager);
        Assert.Equal(HttpStatusCode.BadRequest, r.Status);
        Assert.DoesNotContain(r.Body.GetProperty("errors").EnumerateArray(), e => e.GetProperty("code").GetString() == "paramRequired");
    }

    [Fact]
    public async Task Both_endpoints_pass_the_parameter_values()
    {
        var (brand, prefix) = await Seed();

        var all = await _api.Get($"/api/list/catalogue/ProductList?p.maxPrice=250&f=name:eq:{prefix}", CommandsApi.Manager);
        Assert.Equal(HttpStatusCode.OK, all.Status);
        Assert.Equal([$"{prefix}-1", $"{prefix}-2"], Skus(all).Order(StringComparer.Ordinal));
        var list = await _api.Get("/api/list/catalogue/ProductList?p.maxPrice=250&size=100", CommandsApi.Manager);
        Assert.Equal(HttpStatusCode.OK, list.Status);
        Assert.Contains($"{prefix}-1", Skus(list));
        Assert.Contains($"{prefix}-2", Skus(list));
        Assert.DoesNotContain($"{prefix}-3", Skus(list));
        Assert.All(list.Body.GetProperty("items").EnumerateArray(), i => Assert.True(decimal.Parse(i.GetProperty("price").GetString()!, System.Globalization.CultureInfo.InvariantCulture) <= 250m));
        Assert.Equal(list.Body.GetProperty("items").GetArrayLength(), list.Body.GetProperty("total").GetInt32());

        var query = await _api.Get($"/api/query/catalogue/ProductsOfBrand?p.brand={brand}&p.maxPrice=250", CommandsApi.Manager);
        Assert.Equal(HttpStatusCode.OK, query.Status);
        Assert.Equal([$"{prefix}-1", $"{prefix}-2"], Skus(query).Order(StringComparer.Ordinal));
        Assert.Equal(2, query.Body.GetProperty("total").GetInt32());

        var page = await _api.Get($"/api/list/catalogue/BrandProductList?p.brand={brand}", CommandsApi.Manager);
        Assert.Equal(HttpStatusCode.OK, page.Status);
        Assert.Equal(3, page.Body.GetProperty("total").GetInt32());
        // Rows of a list page still end in _actions.
        Assert.Equal("_actions", page.Body.GetProperty("items")[0].EnumerateObject().Last().Name);
    }

    [Fact]
    public async Task Without_the_optional_parameter_every_readable_product_is_listed()
    {
        var (_, prefix) = await Seed();
        var all = await _api.Get("/api/list/catalogue/ProductList?size=100", CommandsApi.Manager);
        var one = await _api.Get("/api/query/catalogue/AllProducts?size=100", CommandsApi.Manager);
        Assert.Equal(HttpStatusCode.OK, all.Status);
        Assert.Contains($"{prefix}-3", Skus(all));
        Assert.Contains($"{prefix}-3", Skus(one));
        Assert.Equal(all.Body.GetProperty("total").GetInt32(), one.Body.GetProperty("total").GetInt32());
    }
}
