using System.Text.Json.Nodes;
using Karu.Metamodel;
using Karu.Metamodel.Ui;
using Karu.Ui;

namespace Karu.Ui.Tests;

/// <summary>Group icons in effective navigation (add-backoffice-shell group 2, spec ui-metadata "Icons in effective
/// navigation"): carried unchanged from the UI overrides, kept through role filtering, omitted (never invented) for
/// computed and platform groups, never affecting labels, items, order or routes. Models are built in code.</summary>
public class NavigationIconUiTests
{
    private const string C = Pilot.C;

    private static UiOverrides Ui(params NavGroupDef[] navigation) => Pilot.Ui(navigation: navigation);

    private static UiMetadata Compute(UiOverrides ui, params string[] roles) =>
        roles.Length == 0 ? EffectiveUi.Compute(Pilot.Model(), ui) : EffectiveUi.Compute(Pilot.Model(), ui, Pilot.Caller(roles));

    private static JsonArray Groups(UiMetadata m) => JsonNode.Parse(m.ToJson())!["navigation"]!.AsArray();

    private static NavGroupDef Catalogue(string? icon) =>
        new("Catalogue", [new(C, "ProductList"), new(C, "BrandList")]) { Icon = icon };

    [Fact]
    public void Old_two_argument_group_has_no_icon_and_metadata_is_unchanged()
    {
        var m = Compute(Ui(new NavGroupDef("Catalogue", [new(C, "ProductList"), new(C, "BrandList")])));
        var group = Assert.Single(m.Navigation);
        Assert.Null(group.Icon);
        Assert.Equal("""{"label":{"key":"catalogue.navigation.1","text":"Catalogue"},"items":[{"label":{"key":"catalogue.pages.ProductList","text":"Products"},"page":"ProductList"},{"label":{"key":"catalogue.pages.BrandList","text":"Brands"},"page":"BrandList"}]}""",
            Groups(m).Single()!.ToJsonString());
        Assert.False(Groups(m).Single()!.AsObject().ContainsKey("icon"));
    }

    [Fact]
    public void Declared_icon_passes_unchanged_and_serialises_as_the_last_property()
    {
        var m = Compute(Ui(Catalogue("package")));
        var group = Assert.Single(m.Navigation);
        Assert.Equal("package", group.Icon);
        Assert.Equal(["label", "items", "icon"], Groups(m).Single()!.AsObject().Select(p => p.Key));
        Assert.Equal("package", (string?)Groups(m).Single()!["icon"]);
        Assert.Equal("""{"label":{"key":"catalogue.navigation.1","text":"Catalogue"},"items":[{"label":{"key":"catalogue.pages.ProductList","text":"Products"},"page":"ProductList"},{"label":{"key":"catalogue.pages.BrandList","text":"Brands"},"page":"BrandList"}],"icon":"package"}""",
            Groups(m).Single()!.ToJsonString());
    }

    [Fact]
    public void Icon_changes_nothing_but_the_icon_property()
    {
        var with = Compute(Ui(Catalogue("warehouse")), "Manager");
        var without = Compute(Ui(Catalogue(null)), "Manager");
        var json = JsonNode.Parse(with.ToJson())!.AsObject();
        json["navigation"]!.AsArray()[0]!.AsObject().Remove("icon");
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(without.ToJson()), json));
        Assert.Equal(without.Pages.Select(p => p.Route).ToList(), with.Pages.Select(p => p.Route).ToList());
        Assert.Equal(without.StartRoute, with.StartRoute);
    }

    [Fact]
    public void Icon_survives_role_filtering_with_only_the_readable_item()
    {
        var ui = Ui(Catalogue("package"));
        var warehouse = Compute(ui, "Warehouse");
        var group = Assert.Single(warehouse.Navigation);
        Assert.Equal("package", group.Icon);
        Assert.Equal(["ProductList"], group.Items.Select(i => i.Page));
        var manager = Compute(ui, "Manager");
        Assert.Equal(["ProductList", "BrandList"], Assert.Single(manager.Navigation).Items.Select(i => i.Page));
        Assert.Equal("package", Assert.Single(manager.Navigation).Icon);
    }

    [Fact]
    public void Group_left_empty_by_filtering_is_removed_with_its_icon_and_the_others_keep_theirs()
    {
        var ui = Ui(
            new NavGroupDef("Catalogue", [new(C, "ProductList")]) { Icon = "package" },
            new NavGroupDef("Partners", [new(C, "BrandList")]) { Icon = "contact" },
            new NavGroupDef("Plain", [new(C, "CategoryList")]));
        var warehouse = Compute(ui, "Warehouse");
        Assert.Equal(["Catalogue"], warehouse.Navigation.Select(g => g.Label.Text));
        Assert.Equal(["package"], warehouse.Navigation.Select(g => g.Icon));
        var sales = Compute(ui, "Sales");
        Assert.Equal(["Catalogue", "Partners", "Plain"], sales.Navigation.Select(g => g.Label.Text));
        Assert.Equal(["package", "contact", null], sales.Navigation.Select(g => g.Icon));
        Assert.Equal(["catalogue.navigation.1", "catalogue.navigation.2", "catalogue.navigation.3"], sales.Navigation.Select(g => g.Label.Key));
        Assert.Equal(["package", "contact", null], Groups(sales).Select(g => (string?)g!["icon"]));
    }

    [Fact]
    public void Group_numbering_keeps_the_declared_position_for_icon_groups_after_a_removed_one()
    {
        var ui = Ui(
            new NavGroupDef("Partners", [new(C, "BrandList")]) { Icon = "contact" },
            new NavGroupDef("Catalogue", [new(C, "ProductList")]) { Icon = "package" });
        var warehouse = Assert.Single(Compute(ui, "Warehouse").Navigation);
        Assert.Equal(("catalogue.navigation.2", "package"), (warehouse.Label.Key, warehouse.Icon));
    }

    [Fact]
    public void Default_group_of_a_feature_without_navigation_carries_no_icon()
    {
        var ui = new UiOverrides([new FeatureUi(C, [Pilot.ProductList(), Pilot.ProductDetail()], null)]);
        var m = EffectiveUi.Compute(Pilot.Model(), ui);
        var group = Assert.Single(m.Navigation);
        Assert.Equal("catalogue.label", group.Label.Key);
        Assert.Null(group.Icon);
        Assert.False(Groups(m).Single()!.AsObject().ContainsKey("icon"));
        Assert.DoesNotContain("icon", m.ToJson());
    }

    [Fact]
    public void Platform_approvals_group_carries_no_icon_and_follows_icon_groups()
    {
        var approval = new ApprovalDef("ProductApproval", "catalogue", "Catalogue.Product", "status", "Draft",
            [new ApprovalStepDef("ManagerReview", ApprovalRuleDef.Any, new ApprovalApproverDef(ApprovalApproverKind.Role, "Manager"))],
            new ApprovalCompletionDef("PublishProduct", []), new ApprovalCompletionDef("RejectProduct", []));
        var original = Pilot.Model();
        var model = original with { Features = [original.Features.Single() with { Approvals = [approval] }] };
        var m = EffectiveUi.Compute(model, Ui(Catalogue("package")), new Caller("manager.dev", new HashSet<string> { "Manager" }));
        Assert.Equal(["Catalogue", "Approvals"], m.Navigation.Select(g => g.Label.Text));
        Assert.Equal(["package", null], m.Navigation.Select(g => g.Icon));
        Assert.False(Groups(m)[1]!.AsObject().ContainsKey("icon"));
    }

    [Fact]
    public void Metadata_carries_no_markup_or_class_for_an_icon()
    {
        var json = Compute(Ui(Catalogue("package"))).ToJson();
        Assert.DoesNotContain("<svg", json);
        Assert.DoesNotContain("class", json, StringComparison.OrdinalIgnoreCase);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(json, "\"icon\""));
    }

    [Fact]
    public void Group_constructor_stays_positional_and_icon_is_init_only()
    {
        var group = new UiNavGroup(new UiLabel("k", "Label"), []);
        Assert.Null(group.Icon);
        Assert.Equal("users", (group with { Icon = "users" }).Icon);
        Assert.Equal(new UiNavGroup(new UiLabel("k", "Label"), group.Items) { Icon = "users" }, new UiNavGroup(new UiLabel("k", "Label"), group.Items) { Icon = "users" });
        Assert.Contains(typeof(UiNavGroup).GetProperty(nameof(UiNavGroup.Icon))!.SetMethod!.ReturnParameter.GetRequiredCustomModifiers(), t => t == typeof(System.Runtime.CompilerServices.IsExternalInit));
    }
}
