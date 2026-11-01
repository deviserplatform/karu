using Karu.Metamodel;
using Karu.Model.Diagnostics;

namespace Karu.Model.Tests;

/// <summary>View and navigation view rules (add-views group 4, design D5): one test per ui-overrides scenario. Each test
/// writes a temporary copy of the ui-views fixture with its own catalogue.ui.yaml (and, where needed, a second
/// feature).</summary>
public class ViewRuleTests
{
    const string UiFile = "features/catalogue/catalogue.ui.yaml";
    const string OrdersUiFile = "features/orders/orders.ui.yaml";
    static string Base => Path.Combine(TestPaths.Fixtures, "ui-views");

    sealed class TempModel : IDisposable
    {
        public string Dir { get; } = Path.Combine(Path.GetTempPath(), "karu-view-rules-" + Guid.NewGuid().ToString("N"));

        public TempModel(string ui, params (string Path, string Text)[] files)
        {
            foreach (var file in Directory.GetFiles(Base, "*", SearchOption.AllDirectories))
            {
                var rel = Path.GetRelativePath(Base, file);
                if (rel is "expected.txt") continue;
                var to = Path.Combine(Dir, rel);
                Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                File.Copy(file, to);
            }
            File.WriteAllText(Path.Combine(Dir, UiFile), ui);
            foreach (var (rel, text) in files)
            {
                var to = Path.Combine(Dir, rel);
                Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                File.WriteAllText(to, text);
            }
        }

        public LoadedModel Load() => ModelLoader.Load(Dir);

        public void Dispose()
        {
            try { Directory.Delete(Dir, recursive: true); } catch (IOException) { }
        }
    }

    static IReadOnlyList<Diagnostic> Diagnostics(string ui, params (string, string)[] files)
    {
        using var m = new TempModel(ui, files);
        return m.Load().Diagnostics;
    }

    static (int Line, int Col) At(string text, string token, int occurrence = 1)
    {
        var lines = text.Replace("\r\n", "\n").Split('\n');
        var seen = 0;
        for (var i = 0; i < lines.Length; i++)
            for (var col = lines[i].IndexOf(token, StringComparison.Ordinal); col >= 0; col = lines[i].IndexOf(token, col + 1, StringComparison.Ordinal))
                if (++seen == occurrence) return (i + 1, col + 1);
        throw new ArgumentException($"'{token}' not found");
    }

    /// <summary>Asserts exactly one diagnostic, an error in the catalogue UI file at <paramref name="token"/> with the
    /// code and message text.</summary>
    static Diagnostic SingleError(string ui, string token, string code, string text, int occurrence = 1)
    {
        var d = Assert.Single(Diagnostics(ui));
        Assert.Equal((Severity.Error, UiFile, code), (d.Severity, d.File, d.Code));
        Assert.Equal(At(ui, token, occurrence), (d.Line, d.Col));
        Assert.Contains(text, d.Message);
        return d;
    }

    /// <summary>The catalogue UI file with page ProductList (userFilters sku, name, brand, category, status unless
    /// given) declaring <paramref name="views"/> (lines of the views block, unindented), and optional navigation.</summary>
    static string List(string views, string userFilters = "[sku, name, brand, category, status]", string? navigation = null)
    {
        var grid = userFilters == ""
            ? "    grid: { query: AllProducts, columns: [sku, name] }\n"
            : $"    grid:\n      query: AllProducts\n      columns: [sku, name]\n      userFilters: {userFilters}\n";
        var ui = "pages:\n  ProductList:\n    template: list\n" + grid + "    views:\n" +
                 string.Join("", views.Replace("\r\n", "\n").Split('\n').Select(l => "      " + l + "\n"));
        return navigation == null ? ui : ui + "navigation:\n  - label: Catalogue\n    items:\n" +
            string.Join("", navigation.Replace("\r\n", "\n").Split('\n').Select(l => "      - " + l + "\n"));
    }

    const string Drafts = "DraftProducts: { where: { status: Draft } }\nActiveProducts: { where: { status: Active } }";

    // ---- 4.2 views on list pages ----

    [Fact]
    public void Product_views_load()
    {
        using var m = new TempModel(List(Drafts));
        Assert.Empty(m.Load().Diagnostics);
        var build = MetamodelBuilder.Build(m.Dir);
        Assert.Equal(["DraftProducts", "ActiveProducts"], build.Ui.For("catalogue").FindPage("ProductList")!.Views.Select(v => v.Name));
    }

    [Fact]
    public void Existing_view_fixture_loads() => Assert.Empty(ModelLoader.Load(Base).Diagnostics);

    [Fact]
    public void Views_on_a_detail_page()
    {
        const string ui = """
            pages:
              ProductDetail:
                template: detail
                form:
                  entity: Product
                  sections:
                    - { title: Identity, fields: [sku, name] }
                views: { Drafts: { where: { status: Draft } } }
            """;
        var d = SingleError(ui, "views", Codes.UiPageShape, "views belong to a list page");
        Assert.Equal("page 'ProductDetail' is a detail page, and views belong to a list page; move 'views' to a list page or remove them", d.Message);
    }

    [Fact]
    public void View_name_casing()
    {
        var ui = List("draftProducts: { where: { status: Draft } }");
        var d = SingleError(ui, "draftProducts", Codes.NameCasing, "view names are PascalCase, e.g. DraftProducts");
        Assert.Equal("view names are PascalCase, e.g. DraftProducts; 'draftProducts' is not", d.Message);
    }

    [Fact]
    public void View_name_casing_on_a_detail_page_is_reported_too()
    {
        const string ui = """
            pages:
              ProductDetail:
                template: detail
                form: { entity: Product, sections: [{ title: Identity, fields: [sku] }] }
                views: { drafts: { where: { status: Draft } } }
            """;
        var diags = Diagnostics(ui);
        Assert.Equal([(Codes.NameCasing, At(ui, "drafts")), (Codes.UiPageShape, At(ui, "views"))],
            diags.Select(d => (d.Code, (d.Line, d.Col))).OrderBy(x => x.Code));
    }

    [Fact]
    public void Field_not_a_user_filter()
    {
        var ui = List("Cheap: { where: { field: price, op: lt, value: 100 } }");
        var d = SingleError(ui, "price", Codes.UiViewField,
            "Views of page 'ProductList' may use only its user filters sku, name, brand, category and status");
        Assert.Equal("view 'Cheap' of page 'ProductList' compares 'price', which is not a user filter of the page. " +
                     "Views of page 'ProductList' may use only its user filters sku, name, brand, category and status", d.Message);
    }

    [Fact]
    public void Misspelt_view_field()
    {
        var ui = List("Drafts: { where: { stauts: Draft } }");
        var d = SingleError(ui, "stauts", Codes.UiViewField, "did you mean 'status'?");
        Assert.Equal("view 'Drafts' of page 'ProductList' compares 'stauts', which is not a user filter of the page; did you mean 'status'? " +
                     "Views of page 'ProductList' may use only its user filters sku, name, brand, category and status", d.Message);
    }

    [Fact]
    public void View_with_a_field_error_gets_no_value_error()
    {
        var ui = List("Drafts: { where: { all: [ { stauts: Draft }, { status: Drafts } ] } }");
        SingleError(ui, "stauts", Codes.UiViewField, "did you mean 'status'?");
    }

    [Fact]
    public void Page_without_user_filters()
    {
        var ui = List("Drafts: { where: { status: Draft } }", userFilters: "");
        var d = SingleError(ui, "status", Codes.UiViewField, "declares no userFilters");
        Assert.Equal("view 'Drafts' of page 'ProductList' compares 'status', but page 'ProductList' declares no userFilters, " +
                     "and a view may use only the page's user filters; add 'status' to its userFilters", d.Message);
    }

    [Fact]
    public void Combined_condition()
    {
        var ui = List("""
            OpenTelevisions:
              where:
                all:
                  - { status: [Draft, Active] }
                  - { not: { field: name, op: contains, value: refurbished } }
            """);
        using var m = new TempModel(ui);
        Assert.Empty(m.Load().Diagnostics);
        var where = MetamodelBuilder.Build(m.Dir).Ui.For("catalogue").FindPage("ProductList")!.FindView("OpenTelevisions")!.Where;
        Assert.Equal(2, Assert.IsType<CondAll>(where).Items.Count);
    }

    [Fact]
    public void Any_and_not_are_walked()
    {
        var ui = List("X: { where: { any: [ { status: Draft }, { not: { field: sku, op: lt, value: a } } ] } }");
        SingleError(ui, "lt, value", Codes.UiViewOperator, "the operators for 'sku' are contains, startsWith, eq, ne and in");
    }

    [Fact]
    public void Operator_not_offered()
    {
        var ui = List("Act: { where: { field: status, op: contains, value: Act } }");
        var d = SingleError(ui, "contains", Codes.UiViewOperator, "eq, ne and in");
        Assert.Equal("view 'Act' of page 'ProductList' uses 'contains' on 'status', which the user filters of page 'ProductList' " +
                     "do not offer for this field; the operators for 'status' are eq, ne and in", d.Message);
    }

    [Fact]
    public void Reference_compared_with_an_id()
    {
        var ui = List("Lumina: { where: { field: brand, op: eq, value: 3 } }");
        var d = SingleError(ui, "eq", Codes.UiViewOperator, "a view cannot compare a reference with a record id");
        Assert.Contains("such as 'brand.name'", d.Message);
    }

    [Fact]
    public void Reference_compared_with_an_id_in_shorthand()
    {
        var ui = List("Lumina: { where: { brand: [3, 4] } }");
        SingleError(ui, "brand: [", Codes.UiViewOperator, "compares the reference 'brand' with 'in'");
    }

    [Fact]
    public void IsNull_on_a_required_field()
    {
        var ui = List("NoSku: { where: { field: sku, op: isNull } }");
        SingleError(ui, "isNull", Codes.UiViewOperator, "the operators for 'sku' are contains, startsWith, eq, ne and in");
    }

    [Fact]
    public void IsNull_on_a_required_reference()
    {
        var ui = List("NoBrand: { where: { field: brand, op: isNull } }");
        SingleError(ui, "isNull", Codes.UiViewOperator, "a required reference, which is never empty, so views offer no operators on it");
    }

    [Fact]
    public void Unknown_enum_value_in_a_view()
    {
        var ui = List("Drafts: { where: { status: Drafts } }");
        var d = SingleError(ui, "Drafts", Codes.ConditionValue, "Draft, Active, Discontinued", occurrence: 2);
        Assert.Equal("view 'Drafts' of page 'ProductList' compares 'status' with 'Drafts', which is not one of its values: " +
                     "Draft, Active, Discontinued; did you mean 'Draft'?", d.Message);
    }

    [Fact]
    public void Parameter_in_a_view()
    {
        var ui = List("Named: { where: { field: name, op: eq, value: { param: name } } }");
        var d = SingleError(ui, "param", Codes.QueryParamNotSupported, "views take no parameters");
        Assert.Equal("view 'Named' of page 'ProductList' uses { param: name } for 'name', but views take no parameters; write a value instead", d.Message);
    }

    [Fact]
    public void View_on_a_failed_user_filter_reports_only_the_user_filter()
    {
        var ui = List("Named: { where: { nmae: [Lumina] } }", userFilters: "[sku, nmae]");
        SingleError(ui, "nmae", Codes.UiFieldUnresolved, "did you mean 'name'?");
    }

    [Fact]
    public void View_on_a_reference_path_user_filter_loads()
    {
        var ui = List("Lumina: { where: { field: brand.name, op: startsWith, value: Lu } }", userFilters: "[sku, brand.name]");
        using var m = new TempModel(ui);
        Assert.Empty(m.Load().Diagnostics);
        var where = MetamodelBuilder.Build(m.Dir).Ui.For("catalogue").FindPage("ProductList")!.FindView("Lumina")!.Where;
        Assert.Equal(new CondCompare("brand.name", CondOp.StartsWith, "Lu"), where);
    }

    [Fact]
    public void Same_view_name_on_two_pages_loads()
    {
        var ui = List(Drafts) + "  Products:\n    template: list\n    grid: { query: ActiveProducts, userFilters: [status] }\n" +
                 "    views:\n      DraftProducts: { where: { status: Draft } }\n";
        Assert.Empty(Diagnostics(ui));
    }

    [Theory]
    [InlineData("Bad: { where: { stauts: Draft } }")]          // unknown path
    [InlineData("Bad: { where: { status: Drafts } }")]         // bad enum value
    [InlineData("Bad: { where: { field: brand, op: eq, value: 3 } }")]
    public void Invalid_view_loads_with_diagnostics_and_does_not_throw(string view)
    {
        using var m = new TempModel(List(view));
        var build = MetamodelBuilder.Build(m.Dir);
        Assert.True(build.HasErrors);
        Assert.Null(build.Model);
        Assert.All(build.Diagnostics, d => Assert.Equal(UiFile, d.File));
    }

    // ---- 4.3 navigation views ----

    [Fact]
    public void Page_and_view()
    {
        var ui = List(Drafts, navigation: "ProductList\n{ page: ProductList, view: DraftProducts }\n{ page: ProductList, view: ActiveProducts }");
        using var m = new TempModel(ui);
        var build = MetamodelBuilder.Build(m.Dir);
        Assert.Empty(build.Diagnostics);
        Assert.Equal([("ProductList", null), ("ProductList", "DraftProducts"), ("ProductList", "ActiveProducts")],
            build.Ui.For("catalogue").Navigation![0].Items.Select(i => (i.Page, i.View)));
    }

    [Fact]
    public void Misspelt_view_in_navigation()
    {
        var ui = List(Drafts, navigation: "ProductList\n{ page: ProductList, view: DraftProduct }");
        var d = SingleError(ui, "DraftProduct }", Codes.UiViewUnresolved, "did you mean 'DraftProducts'?");
        Assert.Equal("navigation item { page: ProductList, view: DraftProduct } names no view 'DraftProduct' of page 'ProductList'; " +
                     "did you mean 'DraftProducts'? Views: DraftProducts, ActiveProducts", d.Message);
    }

    [Fact]
    public void Unknown_view_in_navigation_lists_the_views()
    {
        var ui = List(Drafts, navigation: "{ page: ProductList, view: Archived }");
        SingleError(ui, "Archived", Codes.UiViewUnresolved, "names no view 'Archived' of page 'ProductList'. Views: DraftProducts, ActiveProducts");
    }

    [Fact]
    public void View_on_a_computed_list_page()
    {
        var ui = List(Drafts, navigation: "{ page: BrandList, view: Popular }");
        var d = SingleError(ui, "Popular", Codes.UiViewUnresolved, "page 'BrandList' declares no views");
        Assert.StartsWith("navigation item { page: BrandList, view: Popular } names view 'Popular', but page 'BrandList' declares no views; " +
                          "'BrandList' is a computed list page", d.Message);
    }

    [Fact]
    public void View_on_a_create_page()
    {
        var ui = List(Drafts, navigation: "{ page: ProductCreate, view: DraftProducts }");
        SingleError(ui, "DraftProducts }", Codes.UiViewUnresolved,
            "page 'ProductCreate' declares no views; 'ProductCreate' is a create page, and views belong to a list page");
    }

    [Fact]
    public void View_on_a_declared_list_page_without_views()
    {
        const string ui = """
            pages:
              ProductList:
                template: list
                grid: { query: AllProducts, userFilters: [status] }
            navigation:
              - label: Catalogue
                items: [{ page: ProductList, view: DraftProducts }]
            """;
        SingleError(ui, "DraftProducts", Codes.UiViewUnresolved, "page 'ProductList' declares no views; declare 'DraftProducts' under 'views'");
    }

    const string Manifest = "schemaVersion: 1\nname: backoffice\nlabel: Back office\nfeatures: [catalogue, orders]\n";
    const string OrdersApp = """
        entities:
          Order:
            fields:
              number: { type: string, required: true }
        """;

    [Fact]
    public void View_of_another_features_page()
    {
        var orders = "navigation:\n  - label: Orders\n    items: [OrderList, { page: Catalogue.ProductList, view: DraftProducts }]\n";
        using var m = new TempModel(List(Drafts), ("app.yaml", Manifest),
            ("features/orders/orders.app.yaml", OrdersApp), (OrdersUiFile, orders));
        var build = MetamodelBuilder.Build(m.Dir);
        Assert.Empty(build.Diagnostics);
        var item = build.Ui.For("orders").Navigation![0].Items[1];
        Assert.Equal(("catalogue", "ProductList", "DraftProducts"), (item.Feature, item.Page, item.View));
    }

    [Fact]
    public void Misspelt_view_of_another_features_page()
    {
        var orders = "navigation:\n  - label: Orders\n    items: [OrderList, { page: Catalogue.ProductList, view: DraftProduct }]\n";
        using var m = new TempModel(List(Drafts), ("app.yaml", Manifest),
            ("features/orders/orders.app.yaml", OrdersApp), (OrdersUiFile, orders));
        var d = Assert.Single(m.Load().Diagnostics);
        Assert.Equal((Codes.UiViewUnresolved, OrdersUiFile, At(orders, "DraftProduct")), (d.Code, d.File, (d.Line, d.Col)));
        Assert.Contains("names no view 'DraftProduct' of page 'ProductList'; did you mean 'DraftProducts'?", d.Message);
    }

    [Fact]
    public void No_report_when_the_target_features_ui_file_has_errors()
    {
        var catalogue = List(Drafts) + "  BrandList:\n    template: list\n    grid: { query: AllProducts }\n    parameters: {}\n";
        var orders = "navigation:\n  - label: Orders\n    items: [OrderList, { page: Catalogue.ProductList, view: Nope }]\n";
        using var m = new TempModel(catalogue, ("app.yaml", Manifest),
            ("features/orders/orders.app.yaml", OrdersApp), (OrdersUiFile, orders));
        var d = Assert.Single(m.Load().Diagnostics);
        Assert.Equal((Codes.UnknownKey, UiFile), (d.Code, d.File));
    }
}
