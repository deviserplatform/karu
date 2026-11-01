using System.Text.Json.Nodes;
using Karu.Cli;
using Karu.Data.Providers;
using Karu.Metamodel;
using Karu.Model;
using Karu.Ui;

namespace Karu.Cli.Tests;

/// <summary><c>karu ui &lt;folder&gt; [feature] [--user &lt;name&gt;]</c> (designs D9 and D12, spec ui-metadata
/// "Effective UI command").</summary>
[Collection(CliCollection.Name)]
public sealed class UiCommandTests
{
    static readonly string Fixtures = FixturesPath();
    static string Catalogue => Path.Combine(Fixtures, "catalogue");
    static string SchemaError => Path.Combine(Fixtures, "schema-error");
    static string CatalogueAccess => Path.Combine(Fixtures, "catalogue-access");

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
        Assert.Contains("features/catalogue/catalogue.ui.yaml:5:5: error KARU201: unknown key 'parameters'", stderr);
        Assert.Contains("1 error(s), 0 warning(s)", stderr);
        Assert.Equal("", stdout);
    }

    [Fact]
    public void Ui_without_a_folder_prints_usage_and_exits_2()
    {
        var (code, _, stderr) = Run("ui");
        Assert.Equal(2, code);
        Assert.Contains("ui <folder> [feature] [--user <name>]", stderr);
        Assert.Contains("ui <folder> [feature] [--user <name>]", Program.Usage);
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

    static JsonObject Expected(string folder, Func<BuildResult, UiMetadata> compute)
    {
        var build = MetamodelBuilder.Build(folder, DataSources.Known);
        Assert.False(build.HasErrors, string.Join("\n", build.Diagnostics));
        var json = JsonNode.Parse(compute(build).ToJson())!.AsObject();
        json.Remove("modelCommit");
        return json;
    }

    static void AssertSame(JsonObject expected, string stdout)
    {
        var actual = JsonNode.Parse(stdout)!.AsObject();
        actual.Remove("modelCommit");
        Assert.True(JsonNode.DeepEquals(expected, actual), $"expected {expected.ToJsonString()}\nactual {actual.ToJsonString()}");
    }

    static IEnumerable<string> PageNames(JsonNode json) => json["pages"]!.AsArray().Select(p => (string)p!["name"]!);

    static IEnumerable<string> NavPages(JsonNode json) =>
        json["navigation"]!.AsArray().SelectMany(g => g!["items"]!.AsArray()).Select(i => (string)i!["page"]!);

    static IEnumerable<string> ActionNames(JsonObject page) =>
        page["actions"] is JsonArray a ? a.Select(x => (string)x!["name"]!) : [];

    [Theory]
    [InlineData("ui", "{0}", "--user", "warehouse.dev")]
    [InlineData("ui", "--user", "warehouse.dev", "{0}")]
    [InlineData("ui", "{0}", "catalogue", "--user", "warehouse.dev")]
    [InlineData("ui", "{0}", "--user", "warehouse.dev", "catalogue")]
    public void User_warehouse_sees_products_without_brands_or_create(params string[] template)
    {
        var args = template.Select(a => string.Format(a, CatalogueAccess)).ToArray();
        var (code, stdout, stderr) = Run(args);
        Assert.True(code == 0, stderr);
        var json = JsonNode.Parse(stdout)!;
        Assert.DoesNotContain("BrandList", PageNames(json));
        Assert.DoesNotContain("BrandList", NavPages(json));
        Assert.DoesNotContain("ProductCreate", PageNames(json));
        Assert.DoesNotContain("create", ActionNames(Page(json, "ProductList")));
        Assert.Equal(["ProductList"], NavPages(json));
        var caller = new Caller("warehouse.dev", new HashSet<string> { "Warehouse" });
        AssertSame(args.Contains("catalogue")
            ? Expected(CatalogueAccess, b => EffectiveUi.ComputeFeature(b.Model!, b.Ui, "catalogue", caller))
            : Expected(CatalogueAccess, b => EffectiveUi.Compute(b.Model!, b.Ui, caller)), stdout);
    }

    [Fact]
    public void User_manager_sees_brands_and_the_create_action()
    {
        var (code, stdout, stderr) = Run("ui", CatalogueAccess, "--user", "manager.dev");
        Assert.True(code == 0, stderr);
        var json = JsonNode.Parse(stdout)!;
        Assert.Contains("BrandList", PageNames(json));
        Assert.Contains("create", ActionNames(Page(json, "ProductList")));
    }

    [Fact]
    public void Unknown_user_exits_2_naming_it_and_listing_the_dev_users()
    {
        var (code, stdout, stderr) = Run("ui", CatalogueAccess, "--user", "boss.dev");
        Assert.Equal(2, code);
        Assert.Contains("unknown user 'boss.dev'; dev users: sales.dev, warehouse.dev, support.dev, manager.dev, finance.dev, admin.dev", stderr);
        Assert.Equal("", stdout);
    }

    [Fact]
    public void User_on_a_model_without_identity_exits_2()
    {
        var (code, stdout, stderr) = Run("ui", Catalogue, "--user", "warehouse.dev");
        Assert.Equal(2, code);
        Assert.Contains("unknown user 'warehouse.dev': the model has no dev users", stderr);
        Assert.Equal("", stdout);
    }

    [Fact]
    public void Without_user_the_output_is_the_unrestricted_ui()
    {
        var (code, stdout, stderr) = Run("ui", CatalogueAccess);
        Assert.True(code == 0, stderr);
        AssertSame(Expected(CatalogueAccess, b => EffectiveUi.Compute(b.Model!, b.Ui, Caller.Unrestricted)), stdout);
        var json = JsonNode.Parse(stdout)!;
        Assert.Contains("BrandList", PageNames(json));
        Assert.Contains("create", ActionNames(Page(json, "ProductList")));

        var (fcode, fout, ferr) = Run("ui", CatalogueAccess, "catalogue");
        Assert.True(fcode == 0, ferr);
        AssertSame(Expected(CatalogueAccess, b => EffectiveUi.ComputeFeature(b.Model!, b.Ui, "catalogue", Caller.Unrestricted)), fout);
    }

    [Theory]
    [InlineData("--user")]
    [InlineData("--user", "a.dev", "--user", "b.dev")]
    [InlineData("--user", "--verbose")]
    [InlineData("catalogue", "extra")]
    [InlineData("--verbose")]
    public void Malformed_ui_arguments_print_usage_and_exit_2(params string[] rest)
    {
        var (code, stdout, stderr) = Run(["ui", CatalogueAccess, .. rest]);
        Assert.Equal(2, code);
        Assert.Contains("Usage: karu", stderr);
        Assert.Equal("", stdout);
    }

    [Fact]
    public void Model_errors_win_over_an_unknown_user()
    {
        var (code, _, stderr) = Run("ui", SchemaError, "--user", "boss.dev");
        Assert.Equal(1, code);
        Assert.DoesNotContain("unknown user", stderr);
    }
}
