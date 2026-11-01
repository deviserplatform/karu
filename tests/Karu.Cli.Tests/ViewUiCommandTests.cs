using System.Text.Json.Nodes;
using Karu.Cli;

namespace Karu.Cli.Tests;

/// <summary><c>karu ui</c> prints views and view navigation items (design D8, spec ui-metadata "Effective UI command",
/// scenario "Views printed"), on the <c>catalogue-views</c> fixture: <c>catalogue-access</c> plus the D11 views and
/// navigation.</summary>
[Collection(CliCollection.Name)]
public sealed class ViewUiCommandTests
{
    static readonly string CatalogueViews = FixturePath();

    static string FixturePath()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Karu.slnx"))) dir = dir.Parent;
        return Path.Combine(dir!.FullName, "tests", "Karu.Cli.Tests", "fixtures", "ui", "catalogue-views");
    }

    static JsonNode Ui(params string[] args)
    {
        var o = new StringWriter(); var e = new StringWriter();
        var code = Program.Run(["ui", CatalogueViews, .. args], o, e);
        Assert.True(code == 0, e.ToString());
        return JsonNode.Parse(o.ToString())!;
    }

    static JsonObject Page(JsonNode json, string name) =>
        json["pages"]!.AsArray().Select(p => p!.AsObject()).Single(p => (string?)p["name"] == name);

    static IEnumerable<JsonObject> Items(JsonNode json) =>
        json["navigation"]!.AsArray().SelectMany(g => g!["items"]!.AsArray()).Select(i => i!.AsObject());

    [Fact]
    public void Views_printed()
    {
        var json = Ui("catalogue");
        var views = Page(json, "ProductList")["views"]!.AsArray();
        string[] names = ["DraftProducts", "ActiveProducts", "DiscontinuedProducts"];
        string[] texts = ["Draft products", "Active products", "Discontinued products"];
        string[] states = ["Draft", "Active", "Discontinued"];
        Assert.Equal(names, views.Select(v => (string?)v!["name"]));
        for (var i = 0; i < 3; i++)
        {
            Assert.Equal($$"""{"key":"catalogue.pages.ProductList.views.{{names[i]}}","text":"{{texts[i]}}"}""", views[i]!["label"]!.ToJsonString());
            Assert.Equal($$"""{"field":"status","op":"eq","value":"{{states[i]}}"}""", views[i]!["where"]!.ToJsonString());
        }
        Assert.False(Page(json, "BrandList").ContainsKey("views"));
        Assert.False(Page(json, "ProductDetail").ContainsKey("views"));

        var items = Items(json).ToList();
        Assert.Equal(["Products", "Draft products", "Active products", "Discontinued products", "Brands", "Categories"],
            items.Select(i => (string?)i["label"]!["text"]));
        Assert.Equal([null, .. names, null, null], items.Select(i => (string?)i["view"]));
        Assert.All(items.Take(4), i => Assert.Equal("ProductList", (string?)i["page"]));
        Assert.Equal("catalogue.pages.ProductList.views.DraftProducts", (string?)items[1]["label"]!["key"]);
        Assert.False(items[0].ContainsKey("view"));
        Assert.Equal("catalogue/product", (string?)json["startRoute"]);
    }

    [Fact]
    public void Warehouse_keeps_the_view_items()
    {
        var json = Ui("--user", "warehouse.dev");
        Assert.Equal([null, "DraftProducts", "ActiveProducts", "DiscontinuedProducts"], Items(json).Select(i => (string?)i["view"]));
        Assert.Equal(3, Page(json, "ProductList")["views"]!.AsArray().Count);
    }

    [Fact]
    public void User_who_cannot_read_products_gets_no_view_items()
    {
        var json = Ui("--user", "finance.dev");
        Assert.DoesNotContain(Items(json), i => i.ContainsKey("view"));
        Assert.DoesNotContain(json["pages"]!.AsArray(), p => (string?)p!["name"] == "ProductList");
        Assert.DoesNotContain("\"views\"", json.ToJsonString());
    }
}
