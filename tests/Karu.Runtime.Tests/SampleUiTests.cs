using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;

namespace Karu.Runtime.Tests;

/// <summary>
/// Task 10.2: the runtime over a copy of samples/backoffice, which now holds the catalogue UI file of design D11. The
/// effective UI is what the metadata serves, the product list reads from <c>/api/list/...</c> with query-path columns,
/// and the CLI's <c>karu ui</c> prints the same JSON.
/// </summary>
public sealed class SampleUiTests : IClassFixture<RuntimeFactory>
{
    private readonly RuntimeFactory _factory;
    private readonly HttpClient _client;

    public SampleUiTests(RuntimeFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
    }

    private static Dictionary<string, JsonElement> Pages(JsonElement metadata) =>
        metadata.GetProperty("pages").EnumerateArray().ToDictionary(p => p.GetProperty("name").GetString()!);

    private static IEnumerable<string?> Strings(JsonElement array) => array.EnumerateArray().Select(e => e.GetString());

    [Fact]
    public async Task Sample_metadata_serves_the_overridden_product_list_and_detail()
    {
        var body = await _client.GetFromJsonAsync<JsonElement>("/api/metadata");
        var pages = Pages(body);

        var list = pages["ProductList"];
        Assert.Equal(("catalogue/product", "Products", false),
            (list.GetProperty("route").GetString(), list.GetProperty("title").GetProperty("text").GetString(), list.GetProperty("isDefault").GetBoolean()));
        Assert.Equal("/api/list/catalogue/ProductList", list.GetProperty("dataEndpoint").GetString());
        Assert.Equal("Catalogue.AllProducts", list.GetProperty("query").GetString());
        Assert.Equal("ProductDetail", list.GetProperty("detailPage").GetString());
        var columns = list.GetProperty("columns").EnumerateArray().ToList();
        Assert.Equal(["sku", "name", "brand.name", "category.name", "price", "status"], columns.Select(c => c.GetProperty("field").GetString()));
        Assert.Equal("Brand name", columns[2].GetProperty("label").GetProperty("text").GetString());
        Assert.Equal("Category name", columns[3].GetProperty("label").GetProperty("text").GetString());
        Assert.Equal(["sku", "name", "brand", "category", "status"], list.GetProperty("filters").EnumerateArray().Select(f => f.GetProperty("field").GetString()));
        Assert.True(pages["BrandList"].GetProperty("isDefault").GetBoolean());
        Assert.Equal("/api/data/catalogue/Brand", pages["BrandList"].GetProperty("dataEndpoint").GetString());

        foreach (var name in new[] { "ProductDetail", "ProductCreate" })
        {
            var sections = pages[name].GetProperty("sections").EnumerateArray().ToList();
            Assert.Equal(3, sections.Count);
            Assert.Equal("Identity", sections[0].GetProperty("title").GetProperty("text").GetString());
            Assert.Equal(["sku", "name", "brand", "category"], Strings(sections[0].GetProperty("fields")));
            Assert.Equal("Pricing and warranty", sections[1].GetProperty("title").GetProperty("text").GetString());
            Assert.Equal(["price", "warrantyMonths"], Strings(sections[1].GetProperty("fields")));
            Assert.False(sections[2].TryGetProperty("title", out var t) && t.ValueKind != JsonValueKind.Null);
            Assert.Equal(["status"], Strings(sections[2].GetProperty("fields")));
        }

        // design D11: the declared navigation equals the default group, so the start route and labels stay the same
        Assert.Equal("catalogue/product", body.GetProperty("startRoute").GetString());
        var group = Assert.Single(body.GetProperty("navigation").EnumerateArray());
        Assert.Equal("Catalogue", group.GetProperty("label").GetProperty("text").GetString());
        var items = group.GetProperty("items").EnumerateArray().ToList();
        Assert.Equal(["ProductList", "BrandList", "CategoryList"], items.Select(i => i.GetProperty("page").GetString()));
        Assert.Equal(["Products", "Brands", "Categories"], items.Select(i => i.GetProperty("label").GetProperty("text").GetString()));
    }

    [Fact]
    public async Task Sample_product_list_reads_query_paths_and_filters_on_its_user_filters()
    {
        var api = new CatalogueApi(_client);
        var brand = await api.Create("Brand", new { name = "Sample UI brand" });
        var category = await api.Create("Category", new { name = "Sample UI category" });
        var id = await api.Create("Product", new
        {
            sku = "SUI-001", name = "Sample UI product", brand, category, price = "12.50", warrantyMonths = 6, status = "Active",
        });

        var body = await _client.GetFromJsonAsync<JsonElement>("/api/list/catalogue/ProductList?f=sku:startsWith:SUI-");
        var item = Assert.Single(body.GetProperty("items").EnumerateArray());
        Assert.Equal(id, item.GetProperty("id").GetInt64());
        Assert.Equal("Sample UI brand", item.GetProperty("brand.name").GetString());
        Assert.Equal("Sample UI category", item.GetProperty("category.name").GetString());

        var notAllowed = await _client.GetAsync("/api/list/catalogue/ProductList?f=warrantyMonths:eq:6");
        Assert.Equal(HttpStatusCode.BadRequest, notAllowed.StatusCode);
        var error = (await notAllowed.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errors")[0];
        Assert.Equal(("f", "filterNotAllowed"), (error.GetProperty("field").GetString(), error.GetProperty("code").GetString()));
    }

    // ui-metadata "Same as the runtime": `karu ui samples/backoffice` equals GET /api/metadata apart from modelCommit
    [Fact]
    public async Task Karu_ui_on_the_sample_equals_the_runtime_metadata()
    {
        var o = new StringWriter(); var e = new StringWriter();
        var code = Karu.Cli.Program.Run(["ui", Path.Combine(TestSupport.RepoRoot, "samples", "backoffice")], o, e);
        Assert.True(code == 0, e.ToString());

        var cli = JsonNode.Parse(o.ToString())!.AsObject();
        var runtime = JsonNode.Parse(await _client.GetStringAsync("/api/metadata"))!.AsObject();
        Assert.Equal("", (string?)cli["modelCommit"]);
        Assert.Equal(RuntimeFactory.Commit, (string?)runtime["modelCommit"]);
        cli.Remove("modelCommit");
        runtime.Remove("modelCommit");
        Assert.True(JsonNode.DeepEquals(cli, runtime), $"cli {cli.ToJsonString()}\nruntime {runtime.ToJsonString()}");
        Assert.NotNull(_factory.ModelFolder);
    }
}

/// <summary>
/// ui-metadata "New field appears" and "New field with overrides": a copy of the sample (without, then with its UI
/// file) where Product also declares <c>ean</c>, with its migration generated by `karu migrations add` and applied to a
/// new database before the runtime starts. The sample is not changed and no committed migration is regenerated.
/// </summary>
public sealed class SampleNewFieldTests
{
    private static async Task<JsonElement> MetadataWithEan(bool keepUiFile)
    {
        var model = TestSupport.CopyBackoffice();
        if (!keepUiFile) File.Delete(Path.Combine(model, "features", "catalogue", "catalogue.ui.yaml"));
        var app = Path.Combine(model, "features", "catalogue", "catalogue.app.yaml");
        var text = File.ReadAllText(app);
        Assert.Contains("\n\n  Brand:", text);
        File.WriteAllText(app, text.Replace("\n\n  Brand:", "\n      ean:            { type: string, max: 13 }\n\n  Brand:"));

        // Adding a field to an existing table is not a supported migration yet, so the copy's migrations are
        // regenerated from scratch for a new database (the copy has no data folder).
        Directory.Delete(Path.Combine(model, "migrations"), recursive: true);
        var o = new StringWriter(); var e = new StringWriter();
        var code = Karu.Cli.Program.Run(["migrations", "add", model, "create_catalogue"], o, e);
        Assert.True(code == 0, e.ToString());
        Assert.Contains("ean", File.ReadAllText(Path.Combine(model, "migrations", "sqlite", "0001_create_catalogue.sql")));
        TestSupport.Migrate(model);

        await using var host = RuntimeHost.Build(new RuntimeOptions(model), ["--urls", "http://127.0.0.1:0"], null,
            n => n == "KARU_MODEL_COMMIT" ? RuntimeFactory.Commit : null);
        await host.StartAsync();
        try
        {
            var address = host.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
            using var client = new HttpClient { BaseAddress = new Uri(address) };
            var metadata = await client.GetFromJsonAsync<JsonElement>("/api/metadata");

            // the new column is stored: a product with an ean is created and read back
            var brand = await new CatalogueApi(client).Create("Brand", new { name = "B" });
            var category = await new CatalogueApi(client).Create("Category", new { name = "C" });
            var id = await new CatalogueApi(client).Create("Product", new
            {
                sku = "EAN-1", name = "With ean", brand, category, price = "1.00", warrantyMonths = 0, status = "Draft", ean = "4006381333931",
            });
            var read = await client.GetFromJsonAsync<JsonElement>($"/api/data/catalogue/Product/{id}");
            Assert.Equal("4006381333931", read.GetProperty("ean").GetString());
            return metadata;
        }
        finally
        {
            await host.StopAsync();
        }
    }

    private static Dictionary<string, JsonElement> Pages(JsonElement metadata) =>
        metadata.GetProperty("pages").EnumerateArray().ToDictionary(p => p.GetProperty("name").GetString()!);

    [Fact]
    public async Task New_field_appears_last_in_the_default_list_and_create_form()
    {
        var pages = Pages(await MetadataWithEan(keepUiFile: false));
        var list = pages["ProductList"];
        Assert.True(list.GetProperty("isDefault").GetBoolean());
        Assert.Equal("ean", list.GetProperty("columns").EnumerateArray().Last().GetProperty("field").GetString());
        var create = pages["ProductCreate"];
        Assert.Equal("ean", create.GetProperty("fields").EnumerateArray().Last().GetProperty("field").GetString());
        Assert.Equal(13, create.GetProperty("fields").EnumerateArray().Last().GetProperty("maxLength").GetInt32());
    }

    [Fact]
    public async Task New_field_with_overrides_is_last_in_the_trailing_section_and_the_list_is_unchanged()
    {
        var pages = Pages(await MetadataWithEan(keepUiFile: true));
        foreach (var name in new[] { "ProductDetail", "ProductCreate" })
        {
            var sections = pages[name].GetProperty("sections").EnumerateArray().ToList();
            Assert.Equal(3, sections.Count);
            var trailing = sections[^1];
            Assert.False(trailing.TryGetProperty("title", out var t) && t.ValueKind != JsonValueKind.Null, name);
            Assert.Equal(["status", "ean"], trailing.GetProperty("fields").EnumerateArray().Select(f => f.GetString()));
            Assert.Equal("ean", pages[name].GetProperty("fields").EnumerateArray().Last().GetProperty("field").GetString());
        }
        Assert.Equal(["sku", "name", "brand.name", "category.name", "price", "status"],
            pages["ProductList"].GetProperty("columns").EnumerateArray().Select(c => c.GetProperty("field").GetString()));
    }
}
