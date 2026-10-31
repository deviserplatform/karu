using System.Text.Json.Nodes;
using Karu.Cli;
using Karu.Data.Providers;
using Karu.Metamodel;
using Karu.Model;
using Karu.Ui;

namespace Karu.Cli.Tests;

/// <summary><c>karu ui &lt;folder&gt; [feature]</c> (design D9, spec ui-metadata "Effective UI command").</summary>
[Collection(CliCollection.Name)]
public sealed class UiCommandTests
{
    static readonly string Fixtures = FixturesPath();
    static string Catalogue => Path.Combine(Fixtures, "catalogue");
    static string SchemaError => Path.Combine(Fixtures, "schema-error");

    static string FixturesPath()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Karu.slnx"))) dir = dir.Parent;
        return Path.Combine(dir!.FullName, "tests", "Karu.Cli.Tests", "fixtures", "ui");
    }

    static (int Code, string Out, string Err) Run(params string[] args)
    {
        var o = new StringWriter(); var e = new StringWriter();
        var code = Program.Run(args, o, e);
        return (code, o.ToString(), e.ToString());
    }

    static JsonObject Page(JsonNode json, string name) =>
        json["pages"]!.AsArray().Select(p => p!.AsObject()).Single(p => (string?)p["name"] == name);

    [Fact]
    public void Feature_prints_its_pages_with_overrides_and_defaults()
    {
        var (code, stdout, stderr) = Run("ui", Catalogue, "catalogue");
        Assert.True(code == 0, stderr);
        var json = JsonNode.Parse(stdout)!;
        Assert.False((bool)Page(json, "ProductList")["isDefault"]!);
        Assert.True((bool)Page(json, "BrandList")["isDefault"]!);
        Assert.Equal("", (string?)json["modelCommit"]);
        Assert.Contains("\n  ", stdout); // indented
    }

    [Fact]
    public void Unlisted_feature_exits_2_naming_it()
    {
        var (code, stdout, stderr) = Run("ui", Catalogue, "orders");
        Assert.Equal(2, code);
        Assert.Contains("unknown feature 'orders'", stderr);
        Assert.Equal("", stdout);
    }

    [Fact]
    public void Schema_error_in_ui_file_prints_the_diagnostic_and_exits_1()
    {
        var (code, stdout, stderr) = Run("ui", SchemaError);
        Assert.Equal(1, code);
        Assert.Contains("features/catalogue/catalogue.ui.yaml:5:5: error KARU201: unknown key 'views'", stderr);
        Assert.Contains("1 error(s), 0 warning(s)", stderr);
        Assert.Equal("", stdout);
    }

    [Fact]
    public void Ui_without_a_folder_prints_usage_and_exits_2()
    {
        var (code, _, stderr) = Run("ui");
        Assert.Equal(2, code);
        Assert.Contains("ui <folder> [feature]", stderr);
        Assert.Contains("ui <folder> [feature]", Program.Usage);
    }

    [Fact]
    public void Json_equals_EffectiveUi_serialised_with_the_runtime_options()
    {
        var (code, stdout, stderr) = Run("ui", Catalogue);
        Assert.True(code == 0, stderr);
        var build = MetamodelBuilder.Build(Catalogue, DataSources.Known);
        Assert.False(build.HasErrors);
        var expected = JsonNode.Parse(EffectiveUi.Compute(build.Model!, build.Ui).ToJson())!.AsObject();
        var actual = JsonNode.Parse(stdout)!.AsObject();
        expected.Remove("modelCommit");
        actual.Remove("modelCommit");
        Assert.True(JsonNode.DeepEquals(expected, actual), $"expected {expected.ToJsonString()}\nactual {actual.ToJsonString()}");
        Assert.Contains(actual["pages"]!.AsArray(), p => (string?)p!["name"] == "ProductDetail");
    }
}
