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
/// and the CLI's <c>karu ui</c> prints the same JSON. Since add-commands-and-state-machines (design D13) the sample
/// declares roles, so the runtime runs in Development and every client signs in first (manager.dev unless stated).
/// </summary>
public sealed class SampleUiTests : IClassFixture<RuntimeFactory>
{
    private readonly RuntimeFactory _factory;
    private readonly HttpClient _client;

    public SampleUiTests(RuntimeFactory factory)
    {
        _factory = factory;
        _client = factory.SignedInClient();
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

        // ui-metadata "Product detail sections": the detail page ends with an untitled section (status, premium); the
        // create page leaves the state field and the computed field out and drops the section it empties
        foreach (var (name, count) in new[] { ("ProductDetail", 3), ("ProductCreate", 2) })
        {
            var sections = pages[name].GetProperty("sections").EnumerateArray().ToList();
            Assert.Equal(count, sections.Count);
            Assert.Equal("Identity", sections[0].GetProperty("title").GetProperty("text").GetString());
            Assert.Equal(["sku", "name", "brand", "category"], Strings(sections[0].GetProperty("fields")));
            Assert.Equal("Pricing and warranty", sections[1].GetProperty("title").GetProperty("text").GetString());
            Assert.Equal(["price", "warrantyMonths"], Strings(sections[1].GetProperty("fields")));
        }
        var trailing = pages["ProductDetail"].GetProperty("sections")[2];
        Assert.False(trailing.TryGetProperty("title", out var t) && t.ValueKind != JsonValueKind.Null);
        Assert.Equal(["status", "premium"], Strings(trailing.GetProperty("fields")));

        // ui-metadata "Product form fields"
        var create = pages["ProductCreate"].GetProperty("fields").EnumerateArray().ToDictionary(f => f.GetProperty("field").GetString()!);
        Assert.Equal(["sku", "name", "brand", "category", "price", "warrantyMonths"], create.Keys);
        Assert.True(create["sku"].GetProperty("required").GetBoolean());
        Assert.Equal(32, create["sku"].GetProperty("maxLength").GetInt32());
        Assert.Equal(("decimal", "0", 2), (create["price"].GetProperty("type").GetString(), create["price"].GetProperty("min").GetString(),
            create["price"].GetProperty("scale").GetInt32()));
        Assert.Equal(("ref", true, "/api/lookup/catalogue/Category"), (create["category"].GetProperty("type").GetString(),
            create["category"].GetProperty("required").GetBoolean(), create["category"].GetProperty("lookup").GetString()));

        Assert.False(create.ContainsKey("premium"));

        // ui-metadata "Premium read-only on the detail page" (add-extension-sdk D14)
        var premium = pages["ProductDetail"].GetProperty("fields").EnumerateArray().Single(f => f.GetProperty("field").GetString() == "premium");
        Assert.Equal(("bool", true), (premium.GetProperty("type").GetString(), premium.GetProperty("readOnly").GetBoolean()));

        // ui-metadata "Product status" and "Entity without a state machine"
        var status = pages["ProductDetail"].GetProperty("fields").EnumerateArray().Single(f => f.GetProperty("field").GetString() == "status");
        Assert.True(status.GetProperty("readOnly").GetBoolean());
        var stateField = pages["ProductDetail"].GetProperty("stateField");
        Assert.Equal("status", stateField.GetProperty("field").GetString());
        Assert.Equal(["Draft", "Active", "Discontinued"], stateField.GetProperty("values").EnumerateArray().Select(v => v.GetProperty("value").GetString()));
        Assert.False(pages["BrandDetail"].TryGetProperty("stateField", out _));
        Assert.DoesNotContain(pages["BrandDetail"].GetProperty("fields").EnumerateArray(), f => f.TryGetProperty("readOnly", out _));

        // ui-metadata "Manager actions on products": update and the user-runnable commands (RepriceProduct of
        // add-handlers-and-events D10 has no hint), no delete. PublishProduct and RejectPublication are [System]
        // approval completions (add-approvals-engine) and never appear.
        foreach (var name in new[] { "ProductList", "ProductDetail" })
        {
            var actions = pages[name].GetProperty("recordActions").EnumerateArray().ToList();
            Assert.Equal(["update", "DiscontinueProduct", "RepriceProduct"], actions.Select(a => a.GetProperty("name").GetString()));
            Assert.Equal(("catalogue.commands.RepriceProduct", "Reprice product"),
                (actions[2].GetProperty("label").GetProperty("key").GetString(), actions[2].GetProperty("label").GetProperty("text").GetString()));
            Assert.Equal(("danger", true), (actions[1].GetProperty("intent").GetString(), actions[1].GetProperty("confirm").GetBoolean()));
        }
        Assert.Equal("create", Assert.Single(pages["ProductList"].GetProperty("actions").EnumerateArray()).GetProperty("name").GetString());

        // ui-metadata "Pilot navigation" and "Draft products item" (add-views design D11): the product list, its three
        // views in lifecycle order, then brands and categories; the start route stays the product list
        Assert.Equal("catalogue/product", body.GetProperty("startRoute").GetString());
        var groups = body.GetProperty("navigation").EnumerateArray().ToList();
        Assert.Equal(["Catalogue", "Customers", "Approvals"], groups.Select(g => g.GetProperty("label").GetProperty("text").GetString()));
        // The customers UI file supplies navigation/icons only: its pages remain computed defaults.
        // Customers (page CustomerList) stays between Catalogue and Approvals; the start route is still the product list.
        Assert.Equal("package", groups[0].GetProperty("icon").GetString());
        Assert.Equal("users", groups[1].GetProperty("icon").GetString());
        Assert.False(groups[2].TryGetProperty("icon", out _)); // Generated Approvals retains first-letter fallback.
        var customersItem = Assert.Single(groups[1].GetProperty("items").EnumerateArray());
        Assert.Equal(("CustomerList", "Customers"), (customersItem.GetProperty("page").GetString(), customersItem.GetProperty("label").GetProperty("text").GetString()));
        Assert.False(customersItem.TryGetProperty("view", out _));
        Assert.True(pages.ContainsKey("CustomerList") && pages.ContainsKey("CustomerCreate") && pages.ContainsKey("CustomerDetail"));
        foreach (var name in new[] { "CustomerList", "CustomerCreate", "CustomerDetail" })
            Assert.True(pages[name].GetProperty("isDefault").GetBoolean(), name);
        var group = groups[0];
        var items = group.GetProperty("items").EnumerateArray().ToList();
        Assert.Equal(["ProductList", "ProductList", "ProductList", "ProductList", "BrandList", "CategoryList", "BrandSummaryReport"],
            items.Select(i => i.GetProperty("page").GetString()));
        Assert.Equal([null, "DraftProducts", "ActiveProducts", "DiscontinuedProducts", null, null, null],
            items.Select(i => i.TryGetProperty("view", out var v) ? v.GetString() : null));
        Assert.Equal(["Products", "Draft products", "Active products", "Discontinued products", "Brands", "Categories", "Brand summary report"],
            items.Select(i => i.GetProperty("label").GetProperty("text").GetString()));
        Assert.Equal("catalogue.pages.ProductList.views.DraftProducts", items[1].GetProperty("label").GetProperty("key").GetString());

        // ui-metadata "Product views in metadata" and "No views"
        var views = list.GetProperty("views").EnumerateArray().ToList();
        Assert.Equal(["DraftProducts", "ActiveProducts", "DiscontinuedProducts"], views.Select(v => v.GetProperty("name").GetString()));
        Assert.Equal(("catalogue.pages.ProductList.views.DraftProducts", "Draft products"),
            (views[0].GetProperty("label").GetProperty("key").GetString(), views[0].GetProperty("label").GetProperty("text").GetString()));
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse("""{"field":"status","op":"eq","value":"Draft"}"""),
            JsonNode.Parse(views[0].GetProperty("where").GetRawText())), views[0].GetProperty("where").GetRawText());
        foreach (var name in new[] { "BrandList", "ProductDetail" }) Assert.False(pages[name].TryGetProperty("views", out _), name);
    }

    [Fact]
    public async Task Sample_product_list_reads_query_paths_and_filters_on_its_user_filters()
    {
        var api = new CatalogueApi(_client);
        var brand = await api.Create("Brand", new { name = "Sample UI brand" });
        var category = await api.Create("Category", new { name = "Sample UI category" });
        var id = await api.Create("Product", new
        {
            sku = "SUI-001", name = "Sample UI product", brand, category, price = "12.50", warrantyMonths = 6,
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

    // ui-metadata "Warehouse metadata": Warehouse may read products only
    [Fact]
    public async Task Warehouse_metadata_holds_the_products_pages_only_and_no_create_action()
    {
        var client = _factory.SignedInClient("warehouse.dev");
        var body = await client.GetFromJsonAsync<JsonElement>("/api/metadata");
        var pages = Pages(body);
        Assert.Equal(["ProductList", "ProductDetail", "karu.MyNotifications"], pages.Keys); // add-notifications: the page is for every caller
        Assert.False(pages["ProductList"].TryGetProperty("actions", out var a) && a.GetArrayLength() > 0);
        Assert.False(pages["ProductList"].TryGetProperty("recordActions", out var r) && r.GetArrayLength() > 0);
        var group = Assert.Single(body.GetProperty("navigation").EnumerateArray());
        Assert.Equal("Catalogue", group.GetProperty("label").GetProperty("text").GetString());
        Assert.Equal("package", group.GetProperty("icon").GetString());
        Assert.Equal(["Products", "Draft products", "Active products", "Discontinued products"],
            group.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("label").GetProperty("text").GetString()));
        Assert.Equal(["DraftProducts", "ActiveProducts", "DiscontinuedProducts"],
            pages["ProductList"].GetProperty("views").EnumerateArray().Select(v => v.GetProperty("name").GetString()));
        Assert.Equal("catalogue/product", body.GetProperty("startRoute").GetString());
    }

    // ui-metadata "Same as the runtime": `karu ui samples/backoffice --user <name>` equals GET /api/metadata of that
    // user's session apart from modelCommit
    [Theory]
    [InlineData("warehouse.dev")]
    [InlineData("manager.dev")]
    public async Task Karu_ui_on_the_sample_for_a_dev_user_equals_the_runtime_metadata_of_that_session(string user)
    {
        var o = new StringWriter(); var e = new StringWriter();
        var code = Karu.Cli.Program.Run(["ui", Path.Combine(TestSupport.RepoRoot, "samples", "backoffice"), "--user", user], o, e);
        Assert.True(code == 0, e.ToString());

        var cli = JsonNode.Parse(o.ToString())!.AsObject();
        var runtime = JsonNode.Parse(await _factory.SignedInClient(user).GetStringAsync("/api/metadata"))!.AsObject();
        Assert.Equal("", (string?)cli["modelCommit"]);
        Assert.Equal(RuntimeFactory.Commit, (string?)runtime["modelCommit"]);
        cli.Remove("modelCommit");
        runtime.Remove("modelCommit");
        Assert.True(JsonNode.DeepEquals(cli, runtime), $"cli {cli.ToJsonString()}\nruntime {runtime.ToJsonString()}");
    }

    // access-control "No session": the sample's metadata needs a user
    [Fact]
    public async Task Sample_metadata_without_a_session_is_401_unauthenticated()
    {
        var r = await _factory.CreateClient().GetAsync("/api/metadata");
        Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
        var error = (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errors")[0];
        Assert.Equal("unauthenticated", error.GetProperty("code").GetString());
    }
}

/// <summary>
/// data-api "Draft products" on the sample (add-views design D11): a fresh runtime over a copy of samples/backoffice
/// with the products of the spec scenario, created as Draft and published by approving their ProductApproval (the
/// System-only PublishProduct runs as its completion; state fields change only through commands).
/// </summary>
public sealed class SampleViewTests : IDisposable
{
    private readonly RuntimeFactory _factory = new();

    public void Dispose() => _factory.Dispose();

    [Fact]
    public async Task Draft_products_view_lists_the_draft_products_by_name()
    {
        var api = CommandsApi.For(_factory);
        await api.SignIn(); // The sample's ProductApproval needs a persisted, signed-in Manager before products exist.
        var brand = await api.Create("Brand", new { name = "Lumina" });
        var category = await api.Create("Category", new { name = "Televisions" });
        object Product(string sku, string name) => new { sku, name, brand, category, price = "1299.00", warrantyMonths = 12 };
        var oled55 = await api.Create("Product", Product("TV-55-OLED", "OLED 55"));
        await api.Create("Product", Product("TV-65-OLED", "OLED 65"));
        await api.Create("Product", Product("SB-200", "Soundbar 200"));
        var published = await api.Decide(oled55);
        Assert.True(published.Status == HttpStatusCode.OK, $"{(int)published.Status} {published.Text}");

        static List<string> Skus(Reply r)
        {
            Assert.True(r.Status == HttpStatusCode.OK, $"{(int)r.Status} {r.Text}");
            return r.Body.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("sku").GetString()!).ToList();
        }
        var drafts = await api.Get("/api/list/catalogue/ProductList?view=DraftProducts", CommandsApi.Manager);
        Assert.Equal(["TV-65-OLED", "SB-200"], Skus(drafts));
        Assert.Equal(2, drafts.Body.GetProperty("total").GetInt32());

        var active = await api.Get("/api/list/catalogue/ProductList?view=ActiveProducts", CommandsApi.Manager);
        Assert.Equal(["TV-55-OLED"], Skus(active));
        var combined = await api.Get("/api/list/catalogue/ProductList?view=DraftProducts&f=sku:startsWith:tv", CommandsApi.Manager);
        Assert.Equal(["TV-65-OLED"], Skus(combined));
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
        Assert.Contains("\n    rules:", text);
        File.WriteAllText(app, text.Replace("\n    rules:", "\n      ean:            { type: string, max: 13 }\n    rules:"));

        // Adding a field to an existing table is not a supported migration yet, so the copy's migrations are
        // regenerated from scratch for a new database (the copy has no data folder).
        Directory.Delete(Path.Combine(model, "migrations"), recursive: true);
        var o = new StringWriter(); var e = new StringWriter();
        var code = Karu.Cli.Program.Run(["migrations", "add", model, "create_catalogue"], o, e);
        Assert.True(code == 0, e.ToString());
        Assert.Contains("ean", File.ReadAllText(Path.Combine(model, "migrations", "sqlite", "0001_create_catalogue.sql")));
        TestSupport.Migrate(model);

        await using var host = RuntimeHost.Build(new RuntimeOptions(model), TestSupport.Development("--urls", "http://127.0.0.1:0"), null,
            n => n == "KARU_MODEL_COMMIT" ? RuntimeFactory.Commit : null);
        await host.StartAsync();
        try
        {
            var address = host.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
            using var client = new HttpClient { BaseAddress = new Uri(address) };
            await TestSupport.SignIn(client);
            var metadata = await client.GetFromJsonAsync<JsonElement>("/api/metadata");

            // the new column is stored: a product with an ean is created and read back
            var brand = await new CatalogueApi(client).Create("Brand", new { name = "B" });
            var category = await new CatalogueApi(client).Create("Category", new { name = "C" });
            var id = await new CatalogueApi(client).Create("Product", new
            {
                sku = "EAN-1", name = "With ean", brand, category, price = "1.00", warrantyMonths = 0, ean = "4006381333931",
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
        // the create page leaves the state field out of the trailing section (ui-metadata "Sections with a final
        // untitled section")
        foreach (var (name, trailingFields) in new[] { ("ProductDetail", new[] { "status", "premium", "ean" }), ("ProductCreate", new[] { "ean" }) })
        {
            var sections = pages[name].GetProperty("sections").EnumerateArray().ToList();
            Assert.Equal(3, sections.Count);
            var trailing = sections[^1];
            Assert.False(trailing.TryGetProperty("title", out var t) && t.ValueKind != JsonValueKind.Null, name);
            Assert.Equal(trailingFields, trailing.GetProperty("fields").EnumerateArray().Select(f => f.GetString()));
            Assert.Equal("ean", pages[name].GetProperty("fields").EnumerateArray().Last().GetProperty("field").GetString());
        }
        Assert.Equal(["sku", "name", "brand.name", "category.name", "price", "status"],
            pages["ProductList"].GetProperty("columns").EnumerateArray().Select(c => c.GetProperty("field").GetString()));
    }
}
