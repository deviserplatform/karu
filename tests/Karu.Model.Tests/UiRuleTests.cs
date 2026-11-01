using Karu.Metamodel.Ui;
using Karu.Model.Diagnostics;

namespace Karu.Model.Tests;

/// <summary>UI reference rules (add-ui-overrides group 5, design D3): one test per ui-overrides scenario. Each test
/// writes a temporary copy of the ui-catalogue fixture with its own catalogue.ui.yaml (and, where needed, its own
/// application file or a second feature).</summary>
public class UiRuleTests
{
    const string UiFile = "features/catalogue/catalogue.ui.yaml";
    const string AppFile = "features/catalogue/catalogue.app.yaml";
    static string Catalogue => Path.Combine(TestPaths.Fixtures, "ui-catalogue");

    /// <summary>A temporary model: the ui-catalogue fixture with <paramref name="ui"/> as the catalogue UI file and,
    /// optionally, other files (relative path to text).</summary>
    sealed class TempModel : IDisposable
    {
        public string Dir { get; } = Path.Combine(Path.GetTempPath(), "karu-ui-rules-" + Guid.NewGuid().ToString("N"));

        public TempModel(string? ui, params (string Path, string Text)[] files)
        {
            foreach (var file in Directory.GetFiles(Catalogue, "*", SearchOption.AllDirectories))
            {
                var rel = Path.GetRelativePath(Catalogue, file);
                if (rel is "expected.txt") continue;
                var to = Path.Combine(Dir, rel);
                Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                File.Copy(file, to);
            }
            var uiPath = Path.Combine(Dir, UiFile);
            if (ui == null) File.Delete(uiPath);
            else File.WriteAllText(uiPath, ui);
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

    /// <summary>1-based line and column of the <paramref name="occurrence"/>-th <paramref name="token"/> in the text.</summary>
    static (int Line, int Col) At(string text, string token, int occurrence = 1)
    {
        var lines = text.Replace("\r\n", "\n").Split('\n');
        var seen = 0;
        for (var i = 0; i < lines.Length; i++)
            for (var col = lines[i].IndexOf(token, StringComparison.Ordinal); col >= 0; col = lines[i].IndexOf(token, col + 1, StringComparison.Ordinal))
                if (++seen == occurrence) return (i + 1, col + 1);
        throw new ArgumentException($"'{token}' not found");
    }

    /// <summary>Asserts exactly one diagnostic, an error in the UI file at <paramref name="token"/> with the code and
    /// message text.</summary>
    static Diagnostic SingleError(string ui, string token, string code, string text, int occurrence = 1)
    {
        var d = Assert.Single(Diagnostics(ui));
        Assert.Equal((Severity.Error, UiFile, code), (d.Severity, d.File, d.Code));
        Assert.Equal(At(ui, token, occurrence), (d.Line, d.Col));
        Assert.Contains(text, d.Message);
        return d;
    }

    const string ProductList = """
        ProductList:
            template: list
            grid: { query: AllProducts }
        """;

    static string Pages(params string[] pages) =>
        "pages:\n" + string.Join("", pages.Select(p => string.Join("", p.Split('\n').Select(l => "  " + l + "\n"))));

    // ---- 5.1 shape and names ----

    [Fact]
    public void List_page_without_grid()
    {
        var ui = Pages("""
            ProductList:
              template: list
              form: { entity: Product }
            """);
        var d = SingleError(ui, "ProductList", Codes.UiPageShape, "a list page declares 'grid', not 'form'");
        Assert.Equal("page 'ProductList' is a list page, and a list page declares 'grid', not 'form'; replace 'form' with a 'grid' on a query", d.Message);
    }

    [Fact]
    public void Detail_page_with_grid()
    {
        var ui = Pages("""
            ProductDetail:
              template: detail
              grid: { query: AllProducts }
            """);
        SingleError(ui, "ProductDetail", Codes.UiPageShape, "a detail page declares 'form', not 'grid'");
    }

    [Fact]
    public void Detail_page_with_another_name()
    {
        var ui = Pages("""
            ProductCard:
              template: detail
              form: { entity: Product }
            """);
        var d = SingleError(ui, "ProductCard", Codes.UiPageName, "the detail page of 'Product' is named 'ProductDetail'");
        Assert.Equal("page 'ProductCard' is a detail page of 'Product', and the detail page of 'Product' is named 'ProductDetail'; rename the page", d.Message);
    }

    [Fact]
    public void Create_page_declared()
    {
        var ui = Pages("""
            ProductCreate:
              template: detail
              form: { entity: Product }
            """);
        var d = SingleError(ui, "ProductCreate", Codes.UiPageName, "the create page of 'Product' is computed and follows the sections of 'ProductDetail'");
        Assert.Equal("page 'ProductCreate' cannot be declared: the create page of 'Product' is computed and follows the sections of 'ProductDetail'; declare the sections there", d.Message);
    }

    [Fact]
    public void Default_list_name_on_another_entitys_query()
    {
        var ui = Pages("""
            BrandList:
              template: list
              grid: { query: AllProducts }
            """);
        var d = SingleError(ui, "BrandList", Codes.UiPageName, "overrides the list page of 'Brand' and needs a query from 'Brand'");
        Assert.Equal("page 'BrandList' overrides the list page of 'Brand' and needs a query from 'Brand', but query 'AllProducts' is from 'Product'", d.Message);
    }

    [Fact]
    public void Default_detail_name_as_a_list_page()
    {
        var ui = Pages("""
            ProductDetail:
              template: list
              grid: { query: AllProducts }
            """);
        SingleError(ui, "ProductDetail", Codes.UiPageName, "overrides the detail page of 'Product', so it must use template detail");
    }

    [Fact]
    public void Page_named_like_an_entity()
    {
        var ui = Pages("""
            Brand:
              template: list
              grid: { query: AllProducts }
            """);
        var d = SingleError(ui, "Brand", Codes.DuplicateElementName, "'Brand' is already an entity in this feature");
        Assert.Equal("'Brand' is already an entity in this feature; pages, entities and queries of a feature need unique names, so rename the page", d.Message);
    }

    [Fact]
    public void Page_named_like_a_query()
    {
        var ui = Pages("""
            AllProducts:
              template: list
              grid: { query: AllProducts }
            """);
        SingleError(ui, "AllProducts:", Codes.DuplicateElementName, "'AllProducts' is already a query in this feature");
    }

    [Fact]
    public void Page_name_must_be_PascalCase()
    {
        var ui = Pages("""
            cheapProducts:
              template: list
              grid: { query: AllProducts }
            """);
        var d = SingleError(ui, "cheapProducts", Codes.NameCasing, "must be PascalCase");
        Assert.Equal("page name 'cheapProducts' must be PascalCase, e.g. CheapProducts", d.Message);
    }

    [Theory]
    [InlineData("ProductDetail")]           // computed detail page
    [InlineData("{ page: ProductDetail }")]
    public void Detail_page_in_navigation(string item)
    {
        var ui = $"navigation:\n  - label: Catalogue\n    items: [ProductList, {item}]\n";
        var d = SingleError(ui, "ProductDetail", Codes.UiPageShape, "a detail page opens from a record and cannot be a navigation item");
        Assert.Equal("'ProductDetail' is a detail page; a detail page opens from a record and cannot be a navigation item. Link 'ProductList' instead", d.Message);
    }

    [Fact]
    public void Declared_detail_page_in_navigation()
    {
        var ui = Pages("""
            ProductDetail:
              template: detail
              form: { entity: Product }
            """) + "navigation:\n  - label: Catalogue\n    items: [ProductDetail]\n";
        SingleError(ui, "ProductDetail", Codes.UiPageShape, "cannot be a navigation item", occurrence: 2);
    }

    // ---- 5.2 references ----

    [Fact]
    public void Misspelt_query()
    {
        var ui = Pages("""
            ProductList:
              template: list
              grid: { query: AllProduct }
            """);
        var d = SingleError(ui, "AllProduct", Codes.UiReferenceUnresolved, "did you mean 'AllProducts'?");
        Assert.Equal("the grid of page 'ProductList' names query 'AllProduct', but feature 'Catalogue' has no query 'AllProduct'; did you mean 'AllProducts'?", d.Message);
    }

    [Fact]
    public void Entity_instead_of_query()
    {
        var ui = Pages("""
            ProductList:
              template: list
              grid: { query: Product }
            """);
        var d = SingleError(ui, "Product }", Codes.UiReferenceUnresolved, "which is an entity; a grid takes a query");
        Assert.Equal("the grid of page 'ProductList' names 'Product', which is an entity; a grid takes a query. Queries from 'Product': AllProducts, ActiveProducts", d.Message);
    }

    [Fact]
    public void Column_not_selected()
    {
        var ui = Pages("""
            ProductList:
              template: list
              grid: { query: AllProducts, columns: [sku, warrantyMonths] }
            """);
        var d = SingleError(ui, "warrantyMonths", Codes.UiFieldUnresolved, "sku, name, brand.name, category.name, price, status");
        Assert.Equal("column 'warrantyMonths' of page 'ProductList' is not selected by query 'AllProducts'. Select paths: sku, name, brand.name, category.name, price, status", d.Message);
    }

    [Fact]
    public void Reference_fields_as_user_filters_load()
    {
        var ui = Pages("""
            ProductList:
              template: list
              grid: { query: AllProducts, userFilters: [sku, name, brand, category, status, brand.name, category.parent] }
            """);
        Assert.Empty(Diagnostics(ui));
    }

    [Fact]
    public void Misspelt_user_filter()
    {
        var ui = Pages("""
            ProductList:
              template: list
              grid: { query: AllProducts, userFilters: [stauts] }
            """);
        var d = SingleError(ui, "stauts", Codes.UiFieldUnresolved, "'Product' has no field 'stauts'; did you mean 'status'?");
        Assert.Equal("the grid of page 'ProductList' uses 'stauts', but entity 'Product' has no field 'stauts'; did you mean 'status'?", d.Message);
    }

    [Fact]
    public void Misspelt_user_filter_segment_names_the_entity_searched()
    {
        var ui = Pages("""
            ProductList:
              template: list
              grid: { query: AllProducts, userFilters: [brand.nme] }
            """);
        SingleError(ui, "brand.nme", Codes.UiFieldUnresolved, "entity 'Brand' has no field 'nme'; did you mean 'name'?");
    }

    [Theory]
    [InlineData("id")]
    [InlineData("deletedAt")]
    [InlineData("brand.id")]
    public void Platform_field_as_a_user_filter(string filter)
    {
        var ui = Pages($$"""
            ProductList:
              template: list
              grid: { query: AllProducts, userFilters: [sku, {{filter}}] }
            """);
        var d = SingleError(ui, filter + "]", Codes.UiFieldUnresolved, "cannot be a user filter");
        Assert.Equal($"'{filter}' cannot be a user filter of page 'ProductList': id and deletedAt are managed by the platform; filter on a declared field instead", d.Message);
    }

    [Fact]
    public void Unknown_form_entity()
    {
        var ui = Pages("""
            ProdutDetail:
              template: detail
              form: { entity: Produt }
            """);
        var d = SingleError(ui, "Produt }", Codes.UiReferenceUnresolved, "did you mean 'Product'?");
        Assert.Equal("the form of page 'ProdutDetail' names entity 'Produt', but feature 'Catalogue' has no entity 'Produt'; did you mean 'Product'?", d.Message);
    }

    [Fact]
    public void Query_as_form_entity()
    {
        var ui = Pages("""
            ProductDetail:
              template: detail
              form: { entity: AllProducts }
            """);
        SingleError(ui, "AllProducts", Codes.UiReferenceUnresolved, "which is a query; a form takes an entity");
    }

    static string Detail(string sections) => Pages($$"""
        ProductDetail:
          template: detail
          form:
            entity: Product
            sections:
        {{sections}}
        """);

    [Fact]
    public void Unknown_section_field()
    {
        var ui = Detail("      - { title: Identity, fields: [sku, warranty] }");
        var d = SingleError(ui, "warranty", Codes.UiFieldUnresolved, "'Product' has no field 'warranty'");
        Assert.Equal("section 'Identity' of page 'ProductDetail' lists 'warranty', but entity 'Product' has no field 'warranty'; did you mean 'warrantyMonths'?", d.Message);
    }

    [Theory]
    [InlineData("id")]
    [InlineData("deletedAt")]
    public void Platform_field_in_a_section(string field)
    {
        var ui = Detail($"      - {{ title: Identity, fields: [sku, {field}] }}");
        SingleError(ui, field + "]", Codes.UiFieldUnresolved, $"'{field}' is provided by the platform and is not a declared field of 'Product'");
    }

    [Fact]
    public void Field_in_two_sections()
    {
        var ui = Detail("""
                  - { title: Identity, fields: [sku, price] }
                  - { title: Pricing, fields: [price, warrantyMonths] }
            """);
        var d = SingleError(ui, "price", Codes.UiFieldTwice, "'price' is already in section 'Identity'", occurrence: 2);
        Assert.Equal("'price' is already in section 'Identity' of page 'ProductDetail'; a field appears in one section only", d.Message);
    }

    [Fact]
    public void Unknown_navigation_item()
    {
        var ui = "navigation:\n  - label: Catalogue\n    items: [ProductList, Brnd]\n";
        var d = SingleError(ui, "Brnd", Codes.UiReferenceUnresolved, "did you mean 'Brand'?");
        Assert.Equal("navigation item 'Brnd' names no page or entity of feature 'Catalogue'; did you mean 'Brand'?", d.Message);
    }

    [Fact]
    public void Entity_as_a_page_item()
    {
        var ui = "navigation:\n  - label: Catalogue\n    items: [{ page: Brand }]\n";
        SingleError(ui, "Brand", Codes.UiReferenceUnresolved, "names entity 'Brand', not a page; write 'Brand' for its list page, or { page: BrandList }");
    }

    [Fact]
    public void Unknown_feature_qualifier()
    {
        var ui = "navigation:\n  - label: Catalogue\n    items: [Catalog.Brand]\n";
        SingleError(ui, "Catalog.Brand", Codes.UiReferenceUnresolved, "there is no feature 'Catalog'; did you mean 'Catalogue.Brand'?");
    }

    [Fact]
    public void Pages_entities_and_qualified_names_mixed_in_navigation()
    {
        var ui = Pages(ProductList) +
                 "navigation:\n  - label: Catalogue\n    items: [ProductList, Brand, { page: CategoryList }, Catalogue.Brand, { page: Catalogue.ProductCreate }]\n";
        using var m = new TempModel(ui);
        var build = MetamodelBuilder.Build(m.Dir);
        Assert.Empty(build.Diagnostics);
        var items = Assert.Single(build.Ui.For("catalogue").Navigation!).Items;
        Assert.Equal(["ProductList", "BrandList", "CategoryList", "BrandList", "ProductCreate"], items.Select(i => i.Page));
        Assert.All(items, i => Assert.Equal("catalogue", i.Feature));
    }

    [Fact]
    public void Catalogue_and_defaults_omitted_fixtures_stay_valid()
    {
        Assert.Empty(ModelLoader.Load(Catalogue).Diagnostics);
        Assert.Empty(ModelLoader.Load(Path.Combine(TestPaths.Fixtures, "ui-defaults-omitted")).Diagnostics);
    }

    // ---- other features ----

    const string Manifest = "schemaVersion: 1\nname: backoffice\nlabel: Back office\nfeatures: [catalogue, orders]\n";
    const string OrdersApp = """
        entities:
          Order:
            fields:
              number: { type: string, required: true }
              product: { ref: Catalogue.Product }
        queries:
          AllOrders:
            from: Order
            select: [number, product.name]
        """;

    [Fact]
    public void Qualified_references_into_another_feature_load()
    {
        var orders = Pages("""
            ProductOverview:
              template: list
              grid: { query: Catalogue.AllProducts, userFilters: [brand] }
            """) + "navigation:\n  - label: Orders\n    items: [OrderList, Catalogue.Brand, Catalogue.ProductList, { page: Catalogue.BrandList }]\n";
        using var m = new TempModel(Pages(ProductList), ("app.yaml", Manifest),
            ("features/orders/orders.app.yaml", OrdersApp), ("features/orders/orders.ui.yaml", orders));
        var build = MetamodelBuilder.Build(m.Dir);
        Assert.Empty(build.Diagnostics);
        var ui = build.Ui.For("orders");
        Assert.Equal("Catalogue.AllProducts", ui.Pages[0].Grid!.Query);
        Assert.Equal([("orders", "OrderList"), ("catalogue", "BrandList"), ("catalogue", "ProductList"), ("catalogue", "BrandList")],
            ui.Navigation![0].Items.Select(i => (i.Feature, i.Page)));
    }

    [Fact]
    public void Unqualified_query_of_another_feature_suggests_the_qualified_name()
    {
        var orders = Pages("""
            ProductOverview:
              template: list
              grid: { query: AllProducts }
            """);
        using var m = new TempModel(null, ("app.yaml", Manifest),
            ("features/orders/orders.app.yaml", OrdersApp), ("features/orders/orders.ui.yaml", orders));
        var d = Assert.Single(m.Load().Diagnostics);
        Assert.Equal(Codes.UiReferenceUnresolved, d.Code);
        Assert.Contains("'AllProducts' is a query of feature 'Catalogue', so write 'Catalogue.AllProducts'", d.Message);
    }

    [Fact]
    public void Detail_page_on_another_features_entity()
    {
        var orders = Pages("""
            ProductDetail:
              template: detail
              form: { entity: Catalogue.Product }
            """);
        using var m = new TempModel(null, ("app.yaml", Manifest),
            ("features/orders/orders.app.yaml", OrdersApp), ("features/orders/orders.ui.yaml", orders));
        var d = Assert.Single(m.Load().Diagnostics);
        Assert.Equal((Codes.UiPageName, "features/orders/orders.ui.yaml", 2, 3), (d.Code, d.File, d.Line, d.Col));
        Assert.Contains("a detail page shows an entity of its own feature", d.Message);
    }

    // ---- 5.3 UI checks wait for a valid application file ----

    const string BrokenCatalogueApp = """
        entities:
          Product:
            fields:
              sku: { type: string, required: true }
              name: { type: string, required: true }
          Brand:
            fields:
              name: { type: string, required: true }
        queries:
          AllProducts:
            from: Product
            select: [sku, nme]
        """;

    [Fact]
    public void Broken_query_reports_only_the_application_file_error()
    {
        var ui = Pages("""
            ProductList:
              template: list
              grid: { query: AllProducts, columns: [sku] }
            """) + "navigation:\n  - label: Catalogue\n    items: [ProductList, Brnd]\n";
        var d = Assert.Single(Diagnostics(ui, (AppFile, BrokenCatalogueApp)));
        Assert.Equal((AppFile, Codes.QueryPathUnresolved), (d.File, d.Code));
    }

    [Fact]
    public void Ui_file_with_a_schema_error_gets_no_reference_checks()
    {
        var ui = Pages("""
            ProductList:
              template: list
              grid: { query: AllProduct }
              parameters: {}
            """);
        var d = Assert.Single(Diagnostics(ui));
        Assert.Equal(Codes.UnknownKey, d.Code);
    }

    [Fact]
    public void References_into_a_feature_with_application_errors_are_not_reported()
    {
        var orders = Pages("""
            ProductOverview:
              template: list
              grid: { query: Catalogue.AllProduct }
            """) + "navigation:\n  - label: Orders\n    items: [OrderList, Catalogue.Brnd]\n";
        using var m = new TempModel(null, ("app.yaml", Manifest), (AppFile, BrokenCatalogueApp),
            ("features/orders/orders.app.yaml", OrdersApp), ("features/orders/orders.ui.yaml", orders));
        var diags = m.Load().Diagnostics;
        Assert.All(diags, d => Assert.Equal(AppFile, d.File));
        Assert.Contains(diags, d => d.Code == Codes.QueryPathUnresolved);
        Assert.Null(MetamodelBuilder.Build(m.Dir).Model);
    }
}
