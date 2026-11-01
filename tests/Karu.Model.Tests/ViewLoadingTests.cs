using Karu.Metamodel;
using Karu.Metamodel.Ui;
using Karu.Model.Diagnostics;

namespace Karu.Model.Tests;

/// <summary>Loading and building views on list pages and navigation items with a view (add-views group 1). The
/// load-time view rules (KARU407-409) are group 4's; these tests pin the schema and the builder.</summary>
public class ViewLoadingTests
{
    static LoadedModel Load(string fixture) => ModelLoader.Load(Path.Combine(TestPaths.Fixtures, fixture));

    const string UiFile = "features/catalogue/catalogue.ui.yaml";

    [Fact]
    public void Catalogue_overrides_with_views_load_with_no_diagnostics()
    {
        var loaded = Load("ui-views");
        Assert.Empty(loaded.Diagnostics);
        Assert.Equal(UiFile, Assert.Single(loaded.Features).Ui!.Path);
    }

    [Theory]
    // Views not supported yet: a per-view sort.
    [InlineData("ui-views-order-by", 9, 50, Codes.UnknownKey,
        "unknown key 'orderBy' in page 'ProductList' > 'views' > 'DraftProducts'. Allowed keys: where")]
    // View in navigation not supported yet: a count badge.
    [InlineData("ui-views-nav-badge", 13, 51, Codes.UnknownKey,
        "unknown key 'badge' in item 1 of navigation group 1. Allowed keys: page, view")]
    [InlineData("ui-views-no-where", 9, 7, Codes.MissingRequired,
        "missing required key 'where' in page 'ProductList' > 'views' > 'DraftProducts'")]
    [InlineData("ui-views-empty", 8, 12, Codes.OutOfRange,
        "the block in page 'ProductList' > 'views' must not be empty")]
    public void View_schema_errors_are_placed_at_the_offending_key(string fixture, int line, int col, string code, string message)
    {
        var d = Assert.Single(Load(fixture).Diagnostics);
        Assert.Equal(Severity.Error, d.Severity);
        Assert.Equal(UiFile, d.File);
        Assert.Equal((line, col), (d.Line, d.Col));
        Assert.Equal(code, d.Code);
        Assert.Equal(message, d.Message);
    }

    static PageDef ProductList()
    {
        var build = MetamodelBuilder.Build(Path.Combine(TestPaths.Fixtures, "ui-views"));
        Assert.False(build.HasErrors);
        return build.Ui.For("catalogue").FindPage("ProductList")!;
    }

    [Fact]
    public void Views_are_built_in_declaration_order()
    {
        var page = ProductList();
        Assert.Equal(["DraftProducts", "ActiveProducts", "Open", "OpenTelevisions", "DraftLumina"], page.Views.Select(v => v.Name));
        Assert.Same(page.Views[1], page.FindView("ActiveProducts"));
        Assert.Null(page.FindView("Drafts"));
        Assert.Null(page.FindView("draftProducts"));
    }

    [Fact]
    public void Draft_products_view_built()
    {
        var c = Assert.IsType<CondCompare>(ProductList().FindView("DraftProducts")!.Where);
        Assert.Equal(new CondCompare("status", CondOp.Eq, "Draft"), c);
    }

    [Fact]
    public void Shorthand_list_built()
    {
        var c = Assert.IsType<CondCompare>(ProductList().FindView("Open")!.Where);
        Assert.Equal(("status", CondOp.In), (c.Path, c.Op));
        Assert.Equal(["Draft", "Active"], Assert.IsAssignableFrom<IEnumerable<object>>(c.Value));
    }

    [Fact]
    public void Combined_condition_built()
    {
        var all = Assert.IsType<CondAll>(ProductList().FindView("OpenTelevisions")!.Where);
        Assert.Equal(2, all.Items.Count);
        var open = Assert.IsType<CondCompare>(all.Items[0]);
        Assert.Equal(("status", CondOp.In), (open.Path, open.Op));
        Assert.Equal(["Draft", "Active"], Assert.IsAssignableFrom<IEnumerable<object>>(open.Value));
        var not = Assert.IsType<CondNot>(all.Items[1]);
        Assert.Equal(new CondCompare("name", CondOp.Contains, "refurbished"), not.Inner);
    }

    [Fact]
    public void Several_shorthand_keys_build_all()
    {
        var all = Assert.IsType<CondAll>(ProductList().FindView("DraftLumina")!.Where);
        Assert.Equal([new CondCompare("status", CondOp.Eq, "Draft"), new CondCompare("name", CondOp.Eq, "Lumina")], all.Items);
    }

    [Fact]
    public void Navigation_item_with_a_view()
    {
        var build = MetamodelBuilder.Build(Path.Combine(TestPaths.Fixtures, "ui-views"));
        var ui = build.Ui.For("catalogue");
        var items = Assert.Single(ui.Navigation!).Items;
        Assert.Equal(
            [new NavItemDef("catalogue", "ProductList"),
             new NavItemDef("catalogue", "ProductList") { View = "DraftProducts" },
             new NavItemDef("catalogue", "ProductList") { View = "ActiveProducts" },
             new NavItemDef("catalogue", "BrandList"),
             new NavItemDef("catalogue", "CategoryList")],
            items);
        Assert.Null(items[0].View);
        Assert.Null(items[4].View);
        Assert.Empty(ui.FindPage("ProductDetail")!.Views);
    }

    [Fact]
    public void Pages_without_views_hold_none()
    {
        var build = MetamodelBuilder.Build(Path.Combine(TestPaths.Fixtures, "ui-catalogue"));
        Assert.All(build.Ui.For("catalogue").Pages, p => Assert.Empty(p.Views));
        Assert.All(build.Ui.For("catalogue").Navigation!.SelectMany(g => g.Items), i => Assert.Null(i.View));
    }

    [Fact]
    public void Positional_constructors_default_to_no_views()
    {
        Assert.Empty(new PageDef("ProductList", "catalogue", PageTemplate.List, null, null).Views);
        Assert.Null(new NavItemDef("catalogue", "ProductList").View);
        Assert.NotEqual(new NavItemDef("catalogue", "ProductList"), new NavItemDef("catalogue", "ProductList") { View = "DraftProducts" });
    }
}
