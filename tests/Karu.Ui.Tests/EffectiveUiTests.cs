using System.Text.Json.Nodes;
using Karu.Metamodel;
using Karu.Metamodel.Ui;
using Karu.Ui;
using Xunit.Abstractions;

namespace Karu.Ui.Tests;

/// <summary>The effective UI (defaults merged with UI overrides) for the pilot catalogue, built in code: one test per
/// ui-metadata scenario.</summary>
public class EffectiveUiTests(ITestOutputHelper output)
{
    private const string C = "catalogue";
    private static readonly string[] Select = ["sku", "name", "brand.name", "category.name", "price", "status"];

    private static FieldDef F(string feature, string entity, string name, FieldType t, bool req = false,
        decimal? min = null, decimal? max = null, string[]? values = null, string? target = null)
    {
        var labels = values?.Select(v => Label.ForEnumValue(feature, entity, name, v)).ToArray();
        var refTarget = target == null ? null : new ReferenceTarget($"{Naming.PascalCase(feature)}.{target}", Naming.Table(feature, target));
        return new FieldDef(name, t, t == FieldType.Ref ? Naming.ReferenceColumn(name) : Naming.Column(name),
            Label.ForField(feature, entity, name), required: req, min: min, max: max, enumValues: values,
            enumLabels: labels, target: refTarget);
    }

    /// <summary>The sample catalogue with its AllProducts query; optionally Product.ean and a second feature sales.</summary>
    private static AppModel Model(bool ean = false, bool sales = false)
    {
        var fields = new List<FieldDef>
        {
            F(C, "Product", "sku", FieldType.String, req: true, max: 32),
            F(C, "Product", "name", FieldType.String, req: true, max: 200),
            F(C, "Product", "brand", FieldType.Ref, req: true, target: "Brand"),
            F(C, "Product", "category", FieldType.Ref, req: true, target: "Category"),
            F(C, "Product", "price", FieldType.Decimal, req: true, min: 0m),
            F(C, "Product", "warrantyMonths", FieldType.Int, req: true, min: 0, max: 120),
            F(C, "Product", "status", FieldType.Enum, req: true, values: ["Draft", "Active", "Discontinued"]),
        };
        if (ean) fields.Add(F(C, "Product", "ean", FieldType.String, max: 13));
        var product = new EntityDef(C, "Product", fields);
        var brand = new EntityDef(C, "Brand", [F(C, "Brand", "name", FieldType.String, req: true, max: 100)]);
        var category = new EntityDef(C, "Category",
        [
            F(C, "Category", "name", FieldType.String, req: true, max: 100),
            F(C, "Category", "parent", FieldType.Ref, target: "Category"),
        ]);
        var all = new QueryDef("AllProducts", C, "Catalogue.Product", Select, null, [new OrderDef("name")]);
        var features = new List<FeatureDef> { new(C, "Catalogue", [product, brand, category], [all]) };
        if (sales)
            features.Add(new FeatureDef("sales", "Sales", [new EntityDef("sales", "Customer", [F("sales", "Customer", "name", FieldType.String, req: true)])]));
        return new AppModel("backoffice", "Backoffice", features, new DataSourceDef("main", "sqlite", "backoffice.db"));
    }

    private static PageDef ProductList() => new("ProductList", C, PageTemplate.List,
        new GridDef("Catalogue.AllProducts", Select, ["sku", "name", "brand", "category", "status"]), null);

    private static PageDef ProductDetail() => new("ProductDetail", C, PageTemplate.Detail, null,
        new FormDef("Catalogue.Product",
        [
            new SectionDef("Identity", ["sku", "name", "brand", "category"]),
            new SectionDef("Pricing and warranty", ["price", "warrantyMonths"], SectionLayout.Stacked),
        ]));

    /// <summary>The sample UI file of design D11, plus optional extra pages and other navigation.</summary>
    private static UiOverrides Ui(IReadOnlyList<PageDef>? extra = null, IReadOnlyList<NavGroupDef>? navigation = null) =>
        new([new FeatureUi(C, [ProductList(), ProductDetail(), .. extra ?? []],
            navigation ?? [new NavGroupDef("Catalogue", [new(C, "ProductList"), new(C, "BrandList"), new(C, "CategoryList")])])]);

    private static UiMetadata Effective(bool ean = false) => EffectiveUi.Compute(Model(ean), Ui());

    private static UiPage Page(UiMetadata m, string name) => m.Pages.Single(p => p.Name == name);

    private static string Json(object? value) => System.Text.Json.JsonSerializer.Serialize(value, UiMetadata.JsonOptions);

    [Fact]
    public void Overridden_product_list()
    {
        var m = Effective();
        var list = Page(m, "ProductList");
        Assert.Equal(("catalogue/product", "Products", "catalogue.pages.ProductList", false),
            (list.Route, list.Title.Text, list.Title.Key, list.IsDefault));
        Assert.True(Page(m, "BrandList").IsDefault);
        Assert.True(Page(m, "ProductCreate").IsDefault);
    }

    [Fact]
    public void New_list_page()
    {
        var cheap = new PageDef("CheapProductList", C, PageTemplate.List, new GridDef("Catalogue.AllProducts", Select, []), null);
        var m = EffectiveUi.Compute(Model(), Ui(extra: [cheap]));
        var page = Page(m, "CheapProductList");
        Assert.Equal(("catalogue/cheap-product-list", "Cheap product list", "catalogue.pages.CheapProductList", false),
            (page.Route, page.Title.Text, page.Title.Key, page.IsDefault));
        Assert.Equal("/api/list/catalogue/CheapProductList", page.DataEndpoint);
        Assert.Equal("ProductDetail", page.DetailPage);
        Assert.Null(page.Filters);
        Assert.Equal("CheapProductList", m.Pages[^1].Name);
    }

    [Fact]
    public void Product_list_on_AllProducts()
    {
        var list = Page(Effective(), "ProductList");
        Assert.Equal(("list", "Catalogue.AllProducts", "/api/list/catalogue/ProductList"), (list.Template, list.Query, list.DataEndpoint));
        Assert.Equal("catalogue/Product", list.Entity);
        Assert.Equal(Select, list.Columns!.Select(c => c.Field));
        Assert.All(list.Columns!, c => Assert.True(c.Sortable));
        Assert.Equal("string", list.Columns!.Single(c => c.Field == "brand.name").Type);
        Assert.Equal(("decimal", 2), (list.Columns!.Single(c => c.Field == "price").Type, list.Columns!.Single(c => c.Field == "price").Scale));
        Assert.Equal(3, list.Columns!.Single(c => c.Field == "status").Values!.Count);
        var action = Assert.Single(list.Actions!);
        Assert.Equal(("create", "ProductCreate", "New product"), (action.Name, action.Page, action.Label.Text));
        Assert.Equal("ProductDetail", list.DetailPage);
        Assert.Null(list.DefaultSort);
        var json = JsonNode.Parse(Effective().ToJson())!["pages"]!.AsArray().Single(p => (string?)p!["name"] == "ProductList")!.AsObject();
        Assert.False(json.ContainsKey("defaultSort"));
    }

    [Fact]
    public void Brand_name_column_label()
    {
        var list = Page(Effective(), "ProductList");
        var column = list.Columns!.Single(c => c.Field == "brand.name");
        Assert.Equal(new UiLabel("catalogue.Product.brand.name", "Brand name"), column.Label);
        Assert.Equal(new UiLabel("catalogue.Product.category.name", "Category name"), list.Columns!.Single(c => c.Field == "category.name").Label);
        Assert.Equal(new UiLabel("catalogue.Product.sku", "Sku"), list.Columns!.Single(c => c.Field == "sku").Label);
    }

    [Fact]
    public void Path_label_lowers_every_word_after_the_first()
    {
        var model = Model();
        var query = new QueryDef("Categories", C, "Catalogue.Category", ["parent.name"], null, []);
        model = model with { Features = [model.Features[0] with { Queries = [.. model.Features[0].Queries, query] }] };
        var page = new PageDef("ParentList", C, PageTemplate.List, new GridDef("Catalogue.Categories", ["parent.name"], ["parent"]), null);
        var list = Page(EffectiveUi.Compute(model, new UiOverrides([new FeatureUi(C, [page], null)])), "ParentList");
        Assert.Equal(new UiLabel("catalogue.Category.parent.name", "Parent name"), list.Columns!.Single().Label);
        var parent = Assert.Single(list.Filters!);
        Assert.Equal(["eq", "isNull"], parent.Ops!);
        Assert.Equal("CategoryDetail", list.DetailPage);
    }

    [Fact]
    public void Product_list_filters()
    {
        var filters = Page(Effective(), "ProductList").Filters!;
        Assert.Equal(["sku", "name", "brand", "category", "status"], filters.Select(f => f.Field));
        Assert.Equal(["contains", "startsWith", "eq", "ne"], filters[0].Ops!);
        var brand = filters.Single(f => f.Field == "brand");
        Assert.Equal(("ref", "/api/lookup/catalogue/Brand"), (brand.Type, brand.Lookup));
        Assert.Equal(["eq"], brand.Ops!);
        Assert.Equal("Brand", brand.Label.Text);
        var status = filters.Single(f => f.Field == "status");
        Assert.Equal(["Draft", "Active", "Discontinued"], status.Values!.Select(v => v.Value));
        Assert.Equal(["eq", "ne"], status.Ops!);
        Assert.All(filters, f => Assert.Null(f.Sortable));
        Assert.All(filters, f => Assert.Null(f.Required));
    }

    [Fact]
    public void No_user_filters()
    {
        var m = Effective();
        Assert.Null(Page(m, "BrandList").Filters);
        var json = JsonNode.Parse(m.ToJson())!["pages"]!.AsArray().Single(p => (string?)p!["name"] == "BrandList")!.AsObject();
        Assert.False(json.ContainsKey("filters"));
        Assert.False(json.ContainsKey("query"));
        Assert.Equal("BrandDetail", (string?)json["detailPage"]);
    }

    [Fact]
    public void Default_brand_detail()
    {
        var detail = Page(Effective(), "BrandDetail");
        Assert.Equal(("detail", "catalogue/brand/:id", "/api/data/catalogue/Brand", "BrandList", true),
            (detail.Template, detail.Route, detail.DataEndpoint, detail.ListPage, detail.IsDefault));
        Assert.Equal("catalogue/Brand", detail.Entity);
        var section = Assert.Single(detail.Sections!);
        Assert.Null(section.Title);
        Assert.Equal(["name"], section.Fields);
    }

    [Fact]
    public void Product_detail_sections()
    {
        var m = Effective();
        var detail = Page(m, "ProductDetail");
        Assert.Equal(("catalogue/product/:id", "Product", false, "ProductList"), (detail.Route, detail.Title.Text, detail.IsDefault, detail.ListPage));
        Assert.Equal("/api/data/catalogue/Product", detail.DataEndpoint);
        Assert.Equal([new UiLabel("catalogue.pages.ProductDetail.sections.1", "Identity"),
            new UiLabel("catalogue.pages.ProductDetail.sections.2", "Pricing and warranty"), null], detail.Sections!.Select(s => s.Title));
        Assert.Equal(["sku,name,brand,category", "price,warrantyMonths", "status"], detail.Sections!.Select(s => string.Join(",", s.Fields)));
        Assert.Equal(["grid", "stacked", "grid"], detail.Sections!.Select(s => s.Layout));
        Assert.Equal(["sku", "name", "brand", "category", "price", "warrantyMonths", "status"], detail.Fields!.Select(f => f.Field));
        var create = Page(m, "ProductCreate");
        Assert.Equal(detail.Sections!.Select(s => (s.Title, string.Join(",", s.Fields), s.Layout)), create.Sections!.Select(s => (s.Title, string.Join(",", s.Fields), s.Layout)));
        Assert.Equal(Json(detail.Fields), Json(create.Fields));
        Assert.Equal("/api/lookup/catalogue/Brand", detail.Fields!.Single(f => f.Field == "brand").Lookup);
    }

    [Fact]
    public void Section_field_order_follows_sections()
    {
        var form = new FormDef("Catalogue.Product", [new SectionDef("Money", ["price", "sku"])]);
        var m = EffectiveUi.Compute(Model(), new UiOverrides([new FeatureUi(C, [new PageDef("ProductDetail", C, PageTemplate.Detail, null, form)], null)]));
        Assert.Equal(["price", "sku", "name", "brand", "category", "warrantyMonths", "status"], Page(m, "ProductCreate").Fields!.Select(f => f.Field));
        Assert.Equal(2, Page(m, "ProductDetail").Sections!.Count);
    }

    [Fact]
    public void Entity_item_label()
    {
        var m = Effective();
        var group = Assert.Single(m.Navigation);
        Assert.Equal(new UiLabel("catalogue.navigation.1", "Catalogue"), group.Label);
        var brand = group.Items.Single(i => i.Page == "BrandList");
        Assert.Equal(new UiLabel("catalogue.pages.BrandList", "Brands"), brand.Label);
        Assert.Equal([("Products", "ProductList"), ("Brands", "BrandList"), ("Categories", "CategoryList")], group.Items.Select(i => (i.Label.Text, i.Page)));
        Assert.Equal("catalogue/product", m.StartRoute);
    }

    [Fact]
    public void Declared_navigation_replaces_only_its_features_group()
    {
        var m = EffectiveUi.Compute(Model(sales: true), Ui(navigation: [new NavGroupDef("Products", [new(C, "ProductList")])]));
        Assert.Equal([("Products", "catalogue.navigation.1", "ProductList"), ("Sales", "sales.label", "CustomerList")],
            m.Navigation.Select(g => (g.Label.Text, g.Label.Key, string.Join(",", g.Items.Select(i => i.Page)))));
        Assert.Equal("catalogue/brand", Page(m, "BrandList").Route);
        Assert.Equal("sales/customer/:id", Page(m, "CustomerDetail").Route);
    }

    [Fact]
    public void Start_route_is_the_first_items_route()
    {
        var nav = new NavGroupDef("Setup", [new(C, "CategoryList"), new(C, "ProductList")]);
        var m = EffectiveUi.Compute(Model(), Ui(navigation: [nav]));
        Assert.Equal("catalogue/category", m.StartRoute);
        Assert.Equal("", EffectiveUi.Compute(new AppModel("x", "X", [], new DataSourceDef("main", "sqlite", "x.db")), UiOverrides.Empty).StartRoute);
    }

    [Fact]
    public void New_field_with_overrides()
    {
        var m = Effective(ean: true);
        foreach (var name in new[] { "ProductDetail", "ProductCreate" })
        {
            var page = Page(m, name);
            var last = page.Sections![^1];
            Assert.Null(last.Title);
            Assert.Equal(["status", "ean"], last.Fields);
            Assert.Equal("ean", page.Fields!.Last().Field);
        }
        Assert.Equal(Select, Page(m, "ProductList").Columns!.Select(c => c.Field));
    }

    [Fact]
    public void Page_order_with_overrides()
    {
        var cheap = new PageDef("CheapProductList", C, PageTemplate.List, new GridDef("Catalogue.AllProducts", Select, []), null);
        var m = EffectiveUi.Compute(Model(sales: true), Ui(extra: [cheap]));
        Assert.Equal(["ProductList", "ProductCreate", "ProductDetail", "BrandList", "BrandCreate", "BrandDetail",
            "CategoryList", "CategoryCreate", "CategoryDetail", "CheapProductList", "CustomerList", "CustomerCreate", "CustomerDetail"],
            m.Pages.Select(p => p.Name));
    }

    [Fact]
    public void Empty_overrides_equal_the_default_ui()
    {
        Assert.Equal(DefaultUi.Compute(Model()).ToJson(), EffectiveUi.Compute(Model(), UiOverrides.Empty).ToJson());
    }

    [Fact]
    public void Compute_feature_restricts_pages_and_navigation()
    {
        var model = Model(sales: true);
        var sales = EffectiveUi.ComputeFeature(model, Ui(), "sales");
        Assert.Equal(["CustomerList", "CustomerCreate", "CustomerDetail"], sales.Pages.Select(p => p.Name));
        Assert.Equal(["Sales"], sales.Navigation.Select(g => g.Label.Text));
        Assert.Equal("sales/customer", sales.StartRoute);
        var catalogue = EffectiveUi.ComputeFeature(model, Ui(), C);
        Assert.False(Page(catalogue, "ProductList").IsDefault);
        Assert.True(Page(catalogue, "BrandList").IsDefault);
        Assert.DoesNotContain(catalogue.Pages, p => p.Name.StartsWith("Customer"));
        Assert.Equal(["catalogue.navigation.1"], catalogue.Navigation.Select(g => g.Label.Key));
        var error = Assert.Throws<ArgumentException>(() => EffectiveUi.ComputeFeature(model, Ui(), "orders"));
        Assert.Contains("orders", error.Message);
    }

    [Fact]
    public void Serialized_pages_shape()
    {
        var pages = JsonNode.Parse(Effective().ToJson())!["pages"]!.AsArray();
        JsonObject Get(string name) => pages.Single(p => (string?)p!["name"] == name)!.AsObject();
        var list = Get("ProductList");
        var detail = Get("ProductDetail");
        var brandCreate = Get("BrandCreate");
        foreach (var (name, node) in new[] { ("ProductList", list), ("ProductDetail", detail), ("BrandCreate", brandCreate) })
            output.WriteLine($"{name}: {node.ToJsonString()}");
        Assert.Equal(["name", "template", "route", "title", "isDefault", "entity", "dataEndpoint", "columns", "actions", "query", "detailPage", "filters", "recordActions"],
            list.Select(p => p.Key));
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse("""
            {"field":"brand","label":{"key":"catalogue.Product.brand","text":"Brand"},"type":"ref","lookup":"/api/lookup/catalogue/Brand","ops":["eq"]}
            """), list["filters"]![2]), list["filters"]![2]!.ToJsonString());
        Assert.Equal(["name", "template", "route", "title", "isDefault", "entity", "dataEndpoint", "fields", "sections", "listPage", "recordActions"],
            detail.Select(p => p.Key));
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse("""[{"fields":["name"],"layout":"grid"}]"""), brandCreate["sections"]), brandCreate["sections"]!.ToJsonString());
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse("""{"title":{"key":"catalogue.pages.ProductDetail.sections.1","text":"Identity"},"fields":["sku","name","brand","category"],"layout":"grid"}"""),
            detail["sections"]![0]));
    }
}
