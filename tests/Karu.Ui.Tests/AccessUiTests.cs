using Karu.Metamodel;
using Karu.Metamodel.Ui;
using Karu.Ui;

namespace Karu.Ui.Tests;

/// <summary>Metadata for the signed-in user (ui-metadata "Metadata for the signed-in user"): pages and navigation by
/// read permission, create pages and actions by create permission, empty groups dropped, the start route from the first
/// remaining item.</summary>
public class AccessUiTests
{
    private const string C = Pilot.C;

    private static UiMetadata For(params string[] roles) => EffectiveUi.Compute(Pilot.Model(), Pilot.Ui(), Pilot.Caller(roles));

    [Fact]
    public void Warehouse_metadata()
    {
        var m = For("Warehouse");
        Assert.Equal(["ProductList", "ProductDetail"], m.Pages.Select(p => p.Name));
        var group = Assert.Single(m.Navigation);
        Assert.Equal("Catalogue", group.Label.Text);
        var item = Assert.Single(group.Items);
        Assert.Equal(("Products", "ProductList"), (item.Label.Text, item.Page));
        Assert.Null(Pilot.Page(m, "ProductList").Actions);
        Assert.False(Pilot.JsonPage(m, "ProductList").ContainsKey("actions"));
        Assert.Equal("catalogue/product", m.StartRoute);
    }

    [Fact]
    public void Same_metadata_for_the_same_roles()
    {
        var model = Pilot.Model();
        var a = EffectiveUi.Compute(model, Pilot.Ui(), new Caller("manager.dev", new HashSet<string> { "Manager", "Sales" }));
        var b = EffectiveUi.Compute(model, Pilot.Ui(), new Caller("other.dev", new HashSet<string> { "Sales", "Manager" }));
        Assert.Equal(a.ToJson(), b.ToJson());
        Assert.NotEqual(a.ToJson(), For("Warehouse").ToJson());
    }

    [Fact]
    public void Create_page_and_action_need_create_permission()
    {
        var sales = For("Sales");
        Assert.Equal(["ProductList", "ProductDetail", "BrandList", "BrandDetail", "CategoryList", "CategoryDetail"], sales.Pages.Select(p => p.Name));
        Assert.All(sales.Pages, p => Assert.Null(p.Actions));
        var manager = For("Manager");
        Assert.Contains(manager.Pages, p => p.Name == "ProductCreate");
        var action = Assert.Single(Pilot.Page(manager, "ProductList").Actions!);
        Assert.Equal(("create", "ProductCreate"), (action.Name, action.Page));
        Assert.Single(Pilot.Page(manager, "BrandList").Actions!);
    }

    [Fact]
    public void Caller_without_roles_sees_nothing()
    {
        var m = For();
        Assert.Empty(m.Pages);
        Assert.Empty(m.Navigation);
        Assert.Equal("", m.StartRoute);
    }

    [Fact]
    public void Empty_groups_are_dropped_and_start_route_is_the_first_remaining_item()
    {
        var nav = new[]
        {
            new NavGroupDef("Setup", [new(C, "BrandList"), new(C, "CategoryList")]),
            new NavGroupDef("Products", [new(C, "ProductList")]),
        };
        var m = EffectiveUi.Compute(Pilot.Model(), Pilot.Ui(navigation: nav), Pilot.Caller("Warehouse"));
        var group = Assert.Single(m.Navigation);
        Assert.Equal(new UiLabel("catalogue.navigation.2", "Products"), group.Label);
        Assert.Equal("catalogue/product", m.StartRoute);
        Assert.Equal("catalogue/brand", EffectiveUi.Compute(Pilot.Model(), Pilot.Ui(navigation: nav), Pilot.Caller("Sales")).StartRoute);
    }

    [Fact]
    public void Default_navigation_is_filtered_too()
    {
        var m = EffectiveUi.Compute(Pilot.Model(orders: true), UiOverrides.Empty, Pilot.Caller("Warehouse"));
        Assert.Equal([("Catalogue", "ProductList")], m.Navigation.Select(g => (g.Label.Text, string.Join(",", g.Items.Select(i => i.Page)))));
        Assert.DoesNotContain(m.Pages, p => p.Name.StartsWith("Order"));
    }

    [Fact]
    public void Compute_feature_for_a_caller()
    {
        var model = Pilot.Model(orders: true);
        var orders = EffectiveUi.ComputeFeature(model, Pilot.Ui(), Pilot.O, Pilot.Caller("Warehouse"));
        Assert.Empty(orders.Pages);
        Assert.Empty(orders.Navigation);
        Assert.Equal("", orders.StartRoute);
        var catalogue = EffectiveUi.ComputeFeature(model, Pilot.Ui(), C, Pilot.Caller("Warehouse"));
        Assert.Equal(["ProductList", "ProductDetail"], catalogue.Pages.Select(p => p.Name));
        Assert.Throws<ArgumentException>(() => EffectiveUi.ComputeFeature(model, Pilot.Ui(), "billing", Pilot.Caller("Warehouse")));
    }

    [Fact]
    public void Unrestricted_caller_sees_everything_even_with_roles()
    {
        var m = EffectiveUi.Compute(Pilot.Model(), Pilot.Ui());
        Assert.Equal(9, m.Pages.Count);
        Assert.Equal(m.ToJson(), EffectiveUi.Compute(Pilot.Model(), Pilot.Ui(), Caller.Unrestricted).ToJson());
        Assert.Equal(EffectiveUi.ComputeFeature(Pilot.Model(), Pilot.Ui(), C).ToJson(),
            EffectiveUi.ComputeFeature(Pilot.Model(), Pilot.Ui(), C, Caller.Unrestricted).ToJson());
    }

    [Fact]
    public void Access_checks_off_ignore_the_callers_roles()
    {
        var model = Pilot.Model(roles: false);
        Assert.Equal(EffectiveUi.Compute(model, Pilot.Ui()).ToJson(), EffectiveUi.Compute(model, Pilot.Ui(), Pilot.Caller("Warehouse")).ToJson());
    }
}
