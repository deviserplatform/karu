using System.Text.Json;
using System.Text.Json.Nodes;
using Karu.Cli;
using Karu.Data.Providers;
using Karu.Metamodel;
using Karu.Model;
using Karu.Ui;

namespace Karu.Cli.Tests;

/// <summary><c>karu ui</c> prints a group's declared icon exactly as the runtime's metadata producer does (add-backoffice-shell
/// group 2, spec ui-metadata "Icons in effective navigation"). Fixture <c>ui-group-icon-access</c>: group Catalogue with
/// icon package (Product, Brand) and group Reference without an icon (Category); Warehouse may read Product only.</summary>
[Collection(CliCollection.Name)]
public sealed class NavigationIconCommandTests
{
    static readonly string Fixture = FixturePath();

    static string FixturePath()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Karu.slnx"))) dir = dir.Parent;
        return Path.Combine(dir!.FullName, "tests", "Karu.Cli.Tests", "fixtures", "ui-group-icon-access");
    }

    static (int Code, string Out, string Err) Run(params string[] args)
    {
        var o = new StringWriter(); var e = new StringWriter();
        var code = Program.Run(args, o, e);
        return (code, o.ToString(), e.ToString());
    }

    static JsonObject Cli(params string[] extra)
    {
        var (code, stdout, stderr) = Run(["ui", Fixture, .. extra]);
        Assert.True(code == 0, stderr);
        return JsonNode.Parse(stdout)!.AsObject();
    }

    /// <summary>The body of GET /api/metadata for <paramref name="roles"/>: the statement of the runtime's MetadataCache
    /// (a role-only caller, EffectiveUi.Compute, UiMetadata.JsonOptions) over the same loaded model.</summary>
    static JsonObject Runtime(string commit, params string[] roles)
    {
        var build = MetamodelBuilder.Build(Fixture, DataSources.Known);
        Assert.False(build.HasErrors, string.Join("\n", build.Diagnostics));
        var metadata = EffectiveUi.Compute(build.Model!, build.Ui, new Caller(null, roles.ToHashSet())) with { ModelCommit = commit };
        return JsonNode.Parse(JsonSerializer.Serialize(metadata, UiMetadata.JsonOptions))!.AsObject();
    }

    static JsonArray Groups(JsonObject json) => json["navigation"]!.AsArray();

    [Fact]
    public void Printed_groups_carry_the_declared_icon_and_omit_it_otherwise()
    {
        var groups = Groups(Cli("--user", "manager.dev"));
        Assert.Equal(["Catalogue", "Reference"], groups.Select(g => (string?)g!["label"]!["text"]));
        Assert.Equal("package", (string?)groups[0]!["icon"]);
        Assert.False(groups[1]!.AsObject().ContainsKey("icon"));
        Assert.DoesNotContain("\"icon\":null", groups.ToJsonString());
        Assert.Equal(["label", "items", "icon"], groups[0]!.AsObject().Select(p => p.Key));
        Assert.Equal(["label", "items"], groups[1]!.AsObject().Select(p => p.Key));
    }

    [Fact]
    public void Serialized_example_of_a_group_with_an_icon()
    {
        var group = Groups(Cli("--user", "warehouse.dev")).Single()!;
        Assert.Equal(
            """{"label":{"key":"catalogue.navigation.1","text":"Catalogue"},"items":[{"label":{"key":"catalogue.pages.ProductList","text":"Products"},"page":"ProductList"}],"icon":"package"}""",
            group.ToJsonString());
    }

    [Fact]
    public void Icon_survives_role_filtering_and_an_emptied_group_disappears()
    {
        var groups = Groups(Cli("--user", "warehouse.dev"));
        var only = Assert.Single(groups)!;
        Assert.Equal("package", (string?)only["icon"]);
        Assert.Equal(["ProductList"], only["items"]!.AsArray().Select(i => (string?)i!["page"]));
    }

    [Theory]
    [InlineData("manager.dev", "Manager", "Sales")]
    [InlineData("warehouse.dev", "Warehouse")]
    [InlineData("sales.dev", "Sales")]
    [InlineData("finance.dev", "Finance")]
    public void Cli_and_runtime_producer_agree_on_icons_and_documents_equal_apart_from_the_model_commit(string user, params string[] roles)
    {
        var cli = Cli("--user", user);
        var runtime = Runtime("abc1234", roles);
        Assert.Equal("abc1234", (string?)runtime["modelCommit"]);
        runtime.Remove("modelCommit");
        cli.Remove("modelCommit");
        Assert.Equal(Groups(runtime).Select(g => (string?)g!["icon"]), Groups(cli).Select(g => (string?)g!["icon"]));
        Assert.True(JsonNode.DeepEquals(runtime, cli), $"runtime {runtime.ToJsonString()}\ncli {cli.ToJsonString()}");
    }

    [Fact]
    public void Feature_scoped_output_keeps_the_icon_too()
    {
        var groups = Groups(Cli("catalogue", "--user", "manager.dev"));
        Assert.Equal(["package", null], groups.Select(g => (string?)g!["icon"]));
    }

    [Fact]
    public void Unknown_icon_fails_validation_with_the_position_and_exit_code_of_any_schema_error()
    {
        var fixture = Path.Combine(Fixture, "..", "..", "..", "Karu.Model.Tests", "fixtures", "ui-group-icon-unknown");
        var (code, stdout, stderr) = Run("ui", fixture);
        Assert.NotEqual(0, code);
        Assert.Equal("", stdout);
        Assert.Contains("features/catalogue/catalogue.ui.yaml:4:11: error KARU204: 'spaceship' is not allowed as 'icon' in navigation group 1. Use one of: boxes, package, users", stderr);
    }
}
