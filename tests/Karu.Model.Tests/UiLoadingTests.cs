using Karu.Metamodel.Ui;
using Karu.Model.Diagnostics;

namespace Karu.Model.Tests;

/// <summary>Loading and building &lt;feature&gt;.ui.yaml (add-ui-overrides group 1). Exact locations are also pinned
/// by each ui-* fixture's expected.txt; these tests pin codes, positions and wording.</summary>
public class UiLoadingTests
{
    static LoadedModel Load(string fixture) => ModelLoader.Load(Path.Combine(TestPaths.Fixtures, fixture));

    static Diagnostic Single(string fixture) => Assert.Single(Load(fixture).Diagnostics);

    const string UiFile = "features/catalogue/catalogue.ui.yaml";

    [Fact]
    public void Catalogue_overrides_load_with_no_diagnostics()
    {
        var loaded = Load("ui-catalogue");
        Assert.Empty(loaded.Diagnostics);
        var feature = Assert.Single(loaded.Features);
        Assert.NotNull(feature.Ui);
        Assert.Equal(UiFile, feature.Ui!.Path);
    }

    [Fact]
    public void A_stacked_section_loads_and_others_default_to_grid()
    {
        var build = MetamodelBuilder.Build(Path.Combine(TestPaths.Fixtures, "ui-section-stacked"));
        Assert.Empty(build.Diagnostics);
        var sections = build.Ui.For("catalogue").FindPage("ProductDetail")!.Form!.Sections;
        Assert.Equal([("Identity", "grid"), ("Pricing", "stacked")], sections.Select(s => (s.Title, s.Layout)));
    }

    [Fact]
    public void Feature_without_a_ui_file_loads()
    {
        var loaded = Load("valid");
        Assert.Empty(loaded.Diagnostics);
        Assert.Null(Assert.Single(loaded.Features).Ui);
    }

    [Theory]
    [InlineData("ui-page-parameters", 5, 5, Codes.UnknownKey, "unknown key 'parameters' in page 'ProductList'. Allowed keys: template, grid, form, related, views")]
    [InlineData("ui-unknown-template", 3, 15, Codes.NotAllowedValue, "'kanban' is not allowed as 'template' in page 'ProductList'. Use one of: list, detail")]
    [InlineData("ui-section-visible-when", 7, 45, Codes.UnknownKey, "unknown key 'visibleWhen' in section 1 of page 'ProductDetail'. Allowed keys: title, fields, layout")]
    [InlineData("ui-unknown-layout", 7, 53, Codes.NotAllowedValue, "'columns' is not allowed as 'layout' in section 1 of page 'ProductDetail'. Use one of: grid, stacked")]
    [InlineData("ui-nav-badge", 4, 30, Codes.UnknownKey, "unknown key 'badge' in item 1 of navigation group 1. Allowed keys: page, view")]
    [InlineData("ui-nav-number", 3, 20, Codes.WrongType, "item 2 of navigation group 1 must be a page or entity name, or { page: <Page>, view: <View> }, but is 42")]
    public void Schema_errors_are_placed_at_the_offending_key_or_value(string fixture, int line, int col, string code, string message)
    {
        var d = Single(fixture);
        Assert.Equal(Severity.Error, d.Severity);
        Assert.Equal(UiFile, d.File);
        Assert.Equal((line, col), (d.Line, d.Col));
        Assert.Equal(code, d.Code);
        Assert.Equal(message, d.Message);
    }

    [Fact]
    public void Ui_file_named_for_another_feature_is_a_stray_file_warning()
    {
        var loaded = Load("ui-named-for-other-feature");
        Assert.False(loaded.HasErrors);
        var d = Assert.Single(loaded.Diagnostics);
        Assert.Equal((Severity.Warning, Codes.StrayFile, "features/catalogue/orders.ui.yaml"), (d.Severity, d.Code, d.File));
        Assert.Equal("'orders.ui.yaml' is ignored: a feature folder holds catalogue.app.yaml and catalogue.ui.yaml only", d.Message);
        Assert.Null(Assert.Single(loaded.Features).Ui);
    }

    [Fact]
    public void Ui_file_with_an_empty_page_map_loads()
    {
        Assert.Empty(Load("ui-file-present").Diagnostics);
    }

    [Fact]
    public void Catalogue_overrides_build_with_qualified_names()
    {
        var build = MetamodelBuilder.Build(Path.Combine(TestPaths.Fixtures, "ui-catalogue"));
        Assert.False(build.HasErrors);
        Assert.NotNull(build.Model);
        var ui = Assert.Single(build.Ui.Features);
        Assert.Same(ui, build.Ui.For("catalogue"));
        Assert.Equal("catalogue", ui.Feature);
        Assert.Equal(["ProductList", "ProductDetail"], ui.Pages.Select(p => p.Name));

        var list = ui.Pages[0];
        Assert.Equal(("catalogue", PageTemplate.List), (list.Feature, list.Template));
        Assert.Null(list.Form);
        Assert.Equal("Catalogue.AllProducts", list.Grid!.Query);
        Assert.Equal(["sku", "name", "brand.name", "category.name", "price", "status"], list.Grid.Columns);
        Assert.Equal(["sku", "name", "brand", "category", "status"], list.Grid.UserFilters);

        var detail = ui.Pages[1];
        Assert.Equal(PageTemplate.Detail, detail.Template);
        Assert.Null(detail.Grid);
        Assert.Equal("Catalogue.Product", detail.Form!.Entity);
        Assert.Equal(["Identity", "Pricing and warranty"], detail.Form.Sections.Select(s => s.Title));
        Assert.Equal(["sku", "name", "brand", "category"], detail.Form.Sections[0].Fields);
        Assert.Equal(["price", "warrantyMonths"], detail.Form.Sections[1].Fields);

        var group = Assert.Single(ui.Navigation!);
        Assert.Equal("Catalogue", group.Label);
        Assert.Equal(
            [new NavItemDef("catalogue", "ProductList"), new NavItemDef("catalogue", "BrandList"), new NavItemDef("catalogue", "CategoryList")],
            group.Items);
    }

    [Fact]
    public void Omitted_columns_default_to_the_query_select_and_qualified_items_resolve()
    {
        var build = MetamodelBuilder.Build(Path.Combine(TestPaths.Fixtures, "ui-defaults-omitted"));
        Assert.False(build.HasErrors);
        var ui = build.Ui.For("catalogue");
        var grid = ui.FindPage("ProductList")!.Grid!;
        Assert.Equal("Catalogue.ActiveProducts", grid.Query);
        Assert.Equal(build.Model!.FindQuery("catalogue", "ActiveProducts")!.Select, grid.Columns);
        Assert.Empty(grid.UserFilters);
        var form = ui.FindPage("ProductDetail")!.Form!;
        Assert.Equal("Catalogue.Product", form.Entity);
        Assert.Empty(form.Sections);
        var group = Assert.Single(ui.Navigation!);
        Assert.Equal([new NavItemDef("catalogue", "ProductList"), new NavItemDef("catalogue", "CategoryList")], group.Items);
    }

    [Fact]
    public void Model_without_ui_files_has_empty_overrides()
    {
        var build = MetamodelBuilder.Build(Path.Combine(TestPaths.Fixtures, "valid"));
        Assert.False(build.HasErrors);
        Assert.Same(UiOverrides.Empty, build.Ui);
        Assert.Empty(build.Ui.Features);
        var none = build.Ui.For("catalogue");
        Assert.Equal("catalogue", none.Feature);
        Assert.Empty(none.Pages);
        Assert.Null(none.Navigation);
    }

    [Fact]
    public void Positional_build_result_defaults_to_empty_overrides()
    {
        var result = new BuildResult(null, []);
        Assert.Same(UiOverrides.Empty, result.Ui);
    }

    [Fact]
    public void Ui_schema_errors_stop_the_build()
    {
        var build = MetamodelBuilder.Build(Path.Combine(TestPaths.Fixtures, "ui-page-parameters"));
        Assert.True(build.HasErrors);
        Assert.Null(build.Model);
        Assert.Same(UiOverrides.Empty, build.Ui);
    }
}
