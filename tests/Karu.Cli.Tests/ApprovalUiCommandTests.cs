using System.Text.Json.Nodes;
using Karu.Cli;

namespace Karu.Cli.Tests;

/// <summary><c>karu ui</c> on the sample prints the approvals UI under the runtime's rules (ui-metadata "Approvals in
/// the effective UI command", design D3): My approvals and its group only for callers who could be asked to decide, the
/// ProductDetail <c>approvals</c> block for every reader, and no platform page in feature output.</summary>
[Collection(CliCollection.Name)]
public sealed class ApprovalUiCommandTests
{
    static readonly string Sample = SamplePath();

    static string SamplePath()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Karu.slnx"))) dir = dir.Parent;
        return Path.Combine(dir!.FullName, "samples", "backoffice");
    }

    static JsonNode Ui(params string[] args)
    {
        var o = new StringWriter(); var e = new StringWriter();
        var code = Program.Run(["ui", Sample, .. args], o, e);
        Assert.True(code == 0, e.ToString());
        Assert.Equal("", e.ToString());
        return JsonNode.Parse(o.ToString())!;
    }

    static JsonObject[] Pages(JsonNode json) => json["pages"]!.AsArray().Select(p => p!.AsObject()).ToArray();
    static JsonObject? Page(JsonNode json, string name) => Pages(json).SingleOrDefault(p => (string?)p["name"] == name);
    static string[] Groups(JsonNode json) => json["navigation"]!.AsArray().Select(g => (string)g!["label"]!["text"]!).ToArray();

    static void AssertProductDetailBlock(JsonNode json)
    {
        var block = Page(json, "ProductDetail")!["approvals"]!;
        Assert.Equal("/api/approvals/record/catalogue/Product", (string?)block["dataEndpoint"]);
        Assert.Equal(("karu.approvals.title", "Approvals"), ((string?)block["title"]!["key"], (string?)block["title"]!["text"]));
        Assert.Equal(["approver", "status", "comment", "decidedAt"], block["columns"]!.AsArray().Select(c => (string?)c!["field"]));
        var definition = Assert.Single(block["definitions"]!.AsArray())!;
        Assert.Equal("Catalogue.ProductApproval", (string?)definition["name"]);
        Assert.Equal(["Approved", "Rejected"], block["decisions"]!.AsArray().Select(d => (string?)d!["name"]));
        Assert.Null(Page(json, "BrandDetail")!["approvals"]);
    }

    static void AssertMyApprovals(JsonNode json)
    {
        var pages = Pages(json);
        var page = pages[^1];
        Assert.Equal(("karu.MyApprovals", "approvals", "approvals"), ((string?)page["name"], (string?)page["template"], (string?)page["route"]));
        Assert.False(page.ContainsKey("entity"));
        Assert.Equal("/api/approvals/pending", (string?)page["approvals"]!["dataEndpoint"]);
        var group = json["navigation"]!.AsArray()[^1]!;
        Assert.Equal(("karu.navigation.approvals", "Approvals"), ((string?)group["label"]!["key"], (string?)group["label"]!["text"]));
        var item = Assert.Single(group["items"]!.AsArray())!;
        Assert.Equal(("My approvals", "karu.MyApprovals"), ((string?)item["label"]!["text"], (string?)item["page"]));
        Assert.Equal("catalogue/product", (string?)json["startRoute"]);
    }

    [Fact]
    public void Manager_in_the_cli_gets_my_approvals_last_and_the_product_detail_block()
    {
        var json = Ui("--user", "manager.dev");
        AssertMyApprovals(json);
        Assert.Equal(["Catalogue", "Customers", "Approvals"], Groups(json));
        AssertProductDetailBlock(json);
    }

    [Fact]
    public void Warehouse_in_the_cli_gets_no_my_approvals_but_still_the_product_detail_block()
    {
        var json = Ui("--user", "warehouse.dev");
        Assert.Null(Page(json, "karu.MyApprovals"));
        Assert.Equal(["Catalogue"], Groups(json));
        Assert.NotNull(Page(json, "ProductDetail")!["approvals"]);
    }

    [Fact]
    public void Feature_output_keeps_the_detail_block_without_the_platform_page()
    {
        var json = Ui("catalogue");
        Assert.Null(Page(json, "karu.MyApprovals"));
        Assert.DoesNotContain("Approvals", Groups(json));
        AssertProductDetailBlock(json);
    }

    [Fact]
    public void Unrestricted_output_has_my_approvals_and_its_group()
    {
        var json = Ui();
        AssertMyApprovals(json);
        Assert.Equal("Approvals", Groups(json)[^1]);
        AssertProductDetailBlock(json);
    }
}
