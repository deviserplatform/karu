using System.Text.Json.Nodes;
using Karu.Cli;
using Karu.Data.Providers;
using Karu.Metamodel;
using Karu.Model;
using Karu.Ui;

namespace Karu.Cli.Tests;

/// <summary><c>karu ui</c> prints report pages and parameters (add-sql-queries group 9, design D12, spec ui-metadata
/// "Reports in the effective UI command") on the <c>catalogue-report</c> fixture: <c>catalogue-views</c> without views,
/// a parameterised ProductList, and the Manager-only sql query BrandSummary with the page BrandSummaryReport.</summary>
[Collection(CliCollection.Name)]
public sealed class ReportUiCommandTests
{
    static readonly string Fixture = FixturePath();

    static string FixturePath()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Karu.slnx"))) dir = dir.Parent;
        return Path.Combine(dir!.FullName, "tests", "Karu.Cli.Tests", "fixtures", "ui", "catalogue-report");
    }

    static (string Out, JsonNode Json) Ui(params string[] args)
    {
        var o = new StringWriter(); var e = new StringWriter();
        var code = Program.Run(["ui", Fixture, .. args], o, e);
        Assert.True(code == 0, e.ToString());
        return (o.ToString(), JsonNode.Parse(o.ToString())!);
    }

    static JsonObject? Page(JsonNode json, string name) =>
        json["pages"]!.AsArray().Select(p => p!.AsObject()).SingleOrDefault(p => (string?)p["name"] == name);

    static IEnumerable<string> NavPages(JsonNode json) =>
        json["navigation"]!.AsArray().SelectMany(g => g!["items"]!.AsArray()).Select(i => (string)i!["page"]!);

    static void AssertEqualsEffectiveUi(string stdout, Caller caller, string? feature)
    {
        var build = MetamodelBuilder.Build(Fixture, DataSources.Known);
        Assert.False(build.HasErrors, string.Join("\n", build.Diagnostics));
        var ui = feature == null ? EffectiveUi.Compute(build.Model!, build.Ui, caller) : EffectiveUi.ComputeFeature(build.Model!, build.Ui, feature, caller);
        var expected = JsonNode.Parse(ui.ToJson())!.AsObject();
        expected.Remove("modelCommit");
        var actual = JsonNode.Parse(stdout)!.AsObject();
        actual.Remove("modelCommit");
        Assert.True(JsonNode.DeepEquals(expected, actual), $"expected {expected.ToJsonString()}\nactual {actual.ToJsonString()}");
    }

    [Fact]
    public void Print_the_report()
    {
        var (stdout, json) = Ui("catalogue");
        var report = Page(json, "BrandSummaryReport")!;
        Assert.Equal("report", (string?)report["template"]);
        Assert.Equal("catalogue/brand-summary-report", (string?)report["route"]);
        Assert.Equal("Catalogue.BrandSummary", (string?)report["query"]);
        Assert.Equal(1000, (int?)report["maxRows"]);
        Assert.Equal("/api/list/catalogue/BrandSummaryReport", (string?)report["dataEndpoint"]);
        Assert.Equal("""[{"field":"minPrice","label":{"key":"catalogue.queries.BrandSummary.params.minPrice","text":"Min price"},"type":"decimal","required":true}]""",
            report["params"]!.ToJsonString());
        Assert.Equal(["brand", "products", "averagePrice"], report["columns"]!.AsArray().Select(c => (string)c!["field"]!));
        foreach (var key in new[] { "entity", "actions", "detailPage", "recordActions", "filters", "views" })
            Assert.False(report.ContainsKey(key), key);

        var list = Page(json, "ProductList")!;
        Assert.Equal("""[{"field":"maxPrice","label":{"key":"catalogue.queries.AllProducts.params.maxPrice","text":"Max price"},"type":"decimal"}]""",
            list["params"]!.ToJsonString());
        Assert.Contains("BrandSummaryReport", NavPages(json));
        Assert.Equal("catalogue/product", (string?)json["startRoute"]);
        AssertEqualsEffectiveUi(stdout, Caller.Unrestricted, "catalogue");
    }

    [Fact]
    public void Print_for_a_manager_equals_the_effective_ui_of_that_caller()
    {
        var (stdout, json) = Ui("--user", "manager.dev");
        Assert.NotNull(Page(json, "BrandSummaryReport"));
        AssertEqualsEffectiveUi(stdout, new Caller("manager.dev", new HashSet<string> { "Manager", "Sales" }), null);
    }

    [Fact]
    public void Print_for_sales()
    {
        var (stdout, json) = Ui("--user", "sales.dev");
        Assert.Null(Page(json, "BrandSummaryReport"));
        Assert.DoesNotContain("BrandSummaryReport", NavPages(json));
        Assert.DoesNotContain("BrandSummaryReport", stdout);
        Assert.NotNull(Page(json, "ProductList")!["params"]);
        Assert.Equal("catalogue/product", (string?)json["startRoute"]);
        AssertEqualsEffectiveUi(stdout, new Caller("sales.dev", new HashSet<string> { "Sales" }), null);
    }

    [Fact]
    public void Print_for_sales_by_feature_equals_the_effective_ui()
    {
        var (stdout, json) = Ui("catalogue", "--user", "sales.dev");
        Assert.Null(Page(json, "BrandSummaryReport"));
        AssertEqualsEffectiveUi(stdout, new Caller("sales.dev", new HashSet<string> { "Sales" }), "catalogue");
    }
}
