using System.Text.Json.Nodes;
using Karu.Metamodel.Ui;
using Karu.Model.Diagnostics;

namespace Karu.Model.Tests;

/// <summary>The optional <c>icon</c> of a UI navigation group (add-backoffice-shell group 2, spec ui-overrides "Optional
/// navigation group icon"): schema vocabulary, positioned diagnostics, builder resolution. Fixtures
/// <c>ui-group-icon-*</c>; each one's expected.txt is also checked by ModelLoaderTests.</summary>
public class NavigationIconTests
{
    const string UiFile = "features/catalogue/catalogue.ui.yaml";

    static readonly string[] Vocabulary =
    [
        "boxes", "package", "users", "contact", "shopping-cart", "receipt", "chart-no-axes-combined", "clipboard-check",
        "calendar-days", "warehouse", "truck", "settings", "file-text", "folder-open", "circle-help", "layout-dashboard",
    ];

    static string Path(string fixture) => System.IO.Path.Combine(TestPaths.Fixtures, fixture);

    static LoadedModel Load(string fixture) => ModelLoader.Load(Path(fixture));

    static IReadOnlyList<NavGroupDef> Groups(string fixture)
    {
        var build = MetamodelBuilder.Build(Path(fixture));
        Assert.False(build.HasErrors, string.Join("\n", build.Diagnostics));
        return build.Ui.For("catalogue").Navigation!;
    }

    static JsonObject IconProperty()
    {
        var schema = JsonNode.Parse(File.ReadAllText(System.IO.Path.Combine(TestPaths.Schemas, "ui.schema.json")))!;
        return schema["properties"]!["navigation"]!["items"]!["properties"]!["icon"]!.AsObject();
    }

    [Fact]
    public void Schema_holds_exactly_the_sixteen_names_as_a_string_enum_appended_after_label_and_items()
    {
        var group = JsonNode.Parse(File.ReadAllText(System.IO.Path.Combine(TestPaths.Schemas, "ui.schema.json")))!["properties"]!["navigation"]!["items"]!.AsObject();
        Assert.Equal(["label", "items", "icon"], group["properties"]!.AsObject().Select(p => p.Key));
        Assert.Equal(["label", "items"], group["required"]!.AsArray().Select(x => (string?)x));
        Assert.False((bool)group["additionalProperties"]!);
        var icon = IconProperty();
        Assert.Equal("string", (string?)icon["type"]);
        Assert.Equal(Vocabulary, icon["enum"]!.AsArray().Select(x => (string?)x));
        Assert.Equal(16, Vocabulary.Distinct().Count());
    }

    [Fact]
    public void Every_name_loads_and_builds_in_order_with_its_items_unchanged()
    {
        var loaded = Load("ui-group-icon-all-names");
        Assert.Empty(loaded.Diagnostics);
        var groups = Groups("ui-group-icon-all-names");
        Assert.Equal(Vocabulary, groups.Select(g => g.Icon));
        Assert.Equal(Enumerable.Range(1, 16).Select(i => $"Group {i}"), groups.Select(g => g.Label));
        Assert.All(groups, g => Assert.Equal([new NavItemDef("catalogue", "ProductList")], g.Items));
    }

    [Fact]
    public void Group_with_and_without_an_icon_keeps_it_independently_of_label_and_items()
    {
        Assert.Empty(Load("ui-group-icon-valid").Diagnostics);
        var groups = Groups("ui-group-icon-valid");
        Assert.Equal(["Catalogue", "Plain"], groups.Select(g => g.Label));
        Assert.Equal(["package", null], groups.Select(g => g.Icon));
        Assert.Equal(["ProductList", "BrandList"], groups[0].Items.Select(i => i.Page));
        Assert.Equal(["CategoryList"], groups[1].Items.Select(i => i.Page));
    }

    [Fact]
    public void Existing_ui_files_without_icons_still_load_and_build_with_no_icon()
    {
        var loaded = Load("ui-catalogue");
        Assert.Empty(loaded.Diagnostics);
        var group = Assert.Single(Groups("ui-catalogue"));
        Assert.Null(group.Icon);
        Assert.Equal(["ProductList", "BrandList", "CategoryList"], group.Items.Select(i => i.Page));
    }

    [Fact]
    public void Unknown_name_is_KARU204_at_the_value_and_lists_the_permitted_names()
    {
        var d = Assert.Single(Load("ui-group-icon-unknown").Diagnostics);
        Assert.Equal((Severity.Error, Codes.NotAllowedValue, UiFile, 4, 11), (d.Severity, d.Code, d.File, d.Line, d.Col));
        Assert.Equal(
            "'spaceship' is not allowed as 'icon' in navigation group 1. Use one of: " + string.Join(", ", Vocabulary), d.Message);
    }

    [Theory]
    [InlineData("Package")]
    [InlineData("package ")]
    [InlineData("lucide-package")]
    [InlineData("")]
    public void Case_variants_other_spellings_and_empty_are_refused(string value)
    {
        // Copy of the valid fixture inside the test's own scratch directory, removed in finally.
        var dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "karu-icon-" + Guid.NewGuid().ToString("N"));
        try
        {
            CopyDirectory(Path("ui-group-icon-valid"), dir);
            var ui = System.IO.Path.Combine(dir, "features", "catalogue", "catalogue.ui.yaml");
            File.WriteAllText(ui, $"navigation:\n  - label: Catalogue\n    icon: \"{value}\"\n    items: [ProductList]\n");
            var errors = ModelLoader.Load(dir).Diagnostics.Where(d => d.Severity == Severity.Error).ToList();
            var d = Assert.Single(errors);
            Assert.Equal((Codes.NotAllowedValue, UiFile, 3, 11), (d.Code, d.File, d.Line, d.Col));
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void Wrong_type_fails_string_validation_at_the_value()
    {
        var errors = Load("ui-group-icon-wrong-type").Diagnostics;
        Assert.All(errors, d => Assert.Equal((Severity.Error, UiFile, 3, 11), (d.Severity, d.File, d.Line, d.Col)));
        var type = Assert.Single(errors, d => d.Code == Codes.WrongType);
        Assert.Equal("'icon' in navigation group 1 must be text, but is 7", type.Message);
    }

    [Fact]
    public void Item_level_icon_is_an_unknown_key_at_the_key_and_names_the_allowed_item_keys()
    {
        var d = Assert.Single(Load("ui-group-icon-on-item").Diagnostics);
        Assert.Equal((Codes.UnknownKey, UiFile, 4, 30), (d.Code, d.File, d.Line, d.Col));
        Assert.Equal("unknown key 'icon' in item 1 of navigation group 1. Allowed keys: page, view", d.Message);
    }

    [Fact]
    public void Css_classes_and_future_hints_stay_refused_on_a_group_that_has_an_icon()
    {
        var cls = Assert.Single(Load("ui-group-icon-css-class").Diagnostics);
        Assert.Equal((Codes.UnknownKey, UiFile, 4, 5), (cls.Code, cls.File, cls.Line, cls.Col));
        Assert.Equal("unknown key 'class' in navigation group 1. Allowed keys: label, items, icon", cls.Message);

        var future = Load("ui-group-icon-future-keys").Diagnostics;
        Assert.Equal(["visibleWhen", "placement", "parameters"],
            future.Select(d => System.Text.RegularExpressions.Regex.Match(d.Message, "'([^']+)'").Groups[1].Value));
        Assert.All(future, d => Assert.Equal((Codes.UnknownKey, UiFile, "Allowed keys: label, items, icon"), (d.Code, d.File, d.Message[d.Message.IndexOf("Allowed", StringComparison.Ordinal)..])));
        Assert.Equal([4, 5, 6], future.Select(d => d.Line));
    }

    [Fact]
    public void Pages_and_page_items_still_refuse_an_icon_key()
    {
        // The schema adds icon to the navigation group only: no other object of ui.schema.json lists it.
        var json = File.ReadAllText(System.IO.Path.Combine(TestPaths.Schemas, "ui.schema.json"));
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(json, "\"icon\"\\s*:"));
    }

    static void CopyDirectory(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var f in Directory.GetFiles(from)) File.Copy(f, System.IO.Path.Combine(to, System.IO.Path.GetFileName(f)));
        foreach (var d in Directory.GetDirectories(from)) CopyDirectory(d, System.IO.Path.Combine(to, System.IO.Path.GetFileName(d)));
    }
}
