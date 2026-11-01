using System.Text.Json.Nodes;
using Karu.Metamodel;
using Karu.Metamodel.Ui;
using Karu.Ui;
using Xunit.Abstractions;

namespace Karu.Ui.Tests;

/// <summary>Views in list metadata, view navigation items and the start route on a view (design D8, ui-metadata
/// "Views in list metadata", "View navigation items", "Navigation", "Metadata for the signed-in user"). Models are built
/// in code; every view holds only what the view rules allow (user-filter fields and their operators).</summary>
public class ViewUiTests(ITestOutputHelper output)
{
    private const string C = Pilot.C;
    private static readonly string[] States = ["Draft", "Active", "Discontinued"];

    /// <summary>The views of design D11: <c>{ status: State }</c> per state, in lifecycle order.</summary>
    private static ViewDef[] ProductViews() =>
        [.. States.Select(s => new ViewDef($"{s}Products", new CondCompare("status", CondOp.Eq, s)))];

    private static NavItemDef ViewItem(string view) => new(C, "ProductList") { View = view };

    /// <summary>The D11 navigation: ProductList, its three views, Brand, Category.</summary>
    private static NavGroupDef[] ProductNav() =>
    [
        new("Catalogue",
        [
            new(C, "ProductList"), ViewItem("DraftProducts"), ViewItem("ActiveProducts"), ViewItem("DiscontinuedProducts"),
            new(C, "BrandList"), new(C, "CategoryList"),
        ]),
    ];

    /// <summary>The pilot UI file with <paramref name="views"/> on ProductList and the given navigation.</summary>
    private static UiOverrides Ui(IReadOnlyList<ViewDef>? views = null, IReadOnlyList<NavGroupDef>? navigation = null)
    {
        var ui = Pilot.Ui(navigation: navigation ?? ProductNav());
        var catalogue = ui.For(C);
        var pages = catalogue.Pages.Select(p => p.Name == "ProductList" ? p with { Views = views ?? ProductViews() } : p).ToList();
        return new UiOverrides([catalogue with { Pages = pages }]);
    }

    private static UiMetadata Compute(UiOverrides ui, params string[] roles) =>
        roles.Length == 0 ? EffectiveUi.Compute(Pilot.Model(), ui) : EffectiveUi.Compute(Pilot.Model(), ui, Pilot.Caller(roles));

    private static JsonArray JsonItems(UiMetadata m) =>
        JsonNode.Parse(m.ToJson())!["navigation"]!.AsArray().Single()!["items"]!.AsArray();

    [Fact]
    public void Product_views_in_metadata()
    {
        var m = Compute(Ui());
        var page = Pilot.JsonPage(m, "ProductList");
        output.WriteLine(page["views"]!.ToJsonString());
        var views = page["views"]!.AsArray();
        Assert.Equal(["DraftProducts", "ActiveProducts", "DiscontinuedProducts"], views.Select(v => (string?)v!["name"]));
        Assert.Equal(
            """{"name":"DraftProducts","label":{"key":"catalogue.pages.ProductList.views.DraftProducts","text":"Draft products"},"where":{"field":"status","op":"eq","value":"Draft"}}""",
            views[0]!.ToJsonString());
        Assert.Equal(new UiLabel("catalogue.pages.ProductList.views.DiscontinuedProducts", "Discontinued products"),
            Pilot.Page(m, "ProductList").Views![2].Label);
    }

    [Fact]
    public void No_views()
    {
        var m = Compute(Ui());
        Assert.False(Pilot.JsonPage(m, "BrandList").ContainsKey("views"));
        Assert.False(Pilot.JsonPage(m, "ProductDetail").ContainsKey("views"));
        Assert.Null(Pilot.Page(m, "BrandList").Views);

        // A list page that declares none carries no views key, and its metadata is the one without views.
        var none = Compute(Pilot.Ui());
        Assert.False(Pilot.JsonPage(none, "ProductList").ContainsKey("views"));
        Assert.DoesNotContain("\"views\"", none.ToJson());
        Assert.DoesNotContain("\"view\"", none.ToJson());
        Assert.Equal(none.ToJson(), Compute(Ui(views: [], navigation: Pilot.Ui().For(C).Navigation)).ToJson());
    }

    // ---- values ----

    private static FieldDef F(string name, FieldType t, bool req = false, string[]? values = null, string? target = null) =>
        Pilot.F(C, "Product", name, t, req: req, values: values, target: target);

    /// <summary>A product with a date, a datetime and an optional reference, all of them user filters.</summary>
    private static AppModel ValuesModel()
    {
        var product = new EntityDef(C, "Product",
        [
            F("sku", FieldType.String, req: true),
            F("price", FieldType.Decimal, req: true),
            F("stock", FieldType.Int, req: true),
            F("status", FieldType.Enum, req: true, values: States),
            F("releasedOn", FieldType.Date),
            F("checkedAt", FieldType.DateTime),
            F("featured", FieldType.Bool, req: true),
            F("brand", FieldType.Ref, target: "Brand"),
        ]);
        var brand = new EntityDef(C, "Brand", [F("name", FieldType.String, req: true)]);
        var all = new QueryDef("AllProducts", C, "Catalogue.Product", ["sku", "price", "status"], null, [new OrderDef("sku")]);
        return new AppModel("backoffice", "Backoffice", [new FeatureDef(C, "Catalogue", [product, brand], [all])],
            new DataSourceDef("main", "sqlite", "backoffice.db"));
    }

    private static JsonObject ValuesWhere(ConditionDef where)
    {
        var page = new PageDef("ProductList", C, PageTemplate.List,
            new GridDef("Catalogue.AllProducts", ["sku", "price", "status"],
                ["sku", "price", "stock", "status", "releasedOn", "checkedAt", "featured", "brand"]), null)
        {
            Views = [new ViewDef("Probe", where)],
        };
        var m = EffectiveUi.Compute(ValuesModel(), new UiOverrides([new FeatureUi(C, [page], null)]));
        return Pilot.JsonPage(m, "ProductList")["views"]!.AsArray().Single()!["where"]!.AsObject();
    }

    [Fact]
    public void View_values_in_metadata()
    {
        // The spec's Pricey: { all: [ { field: price, op: ge, value: 1000 }, { status: [Draft, Active] } ] }.
        var pricey = ValuesWhere(new CondAll(
        [
            new CondCompare("price", CondOp.Ge, 1000m),
            new CondCompare("status", CondOp.In, new List<object> { "Draft", "Active" }),
        ]));
        Assert.Equal(
            """{"all":[{"field":"price","op":"ge","value":"1000"},{"field":"status","op":"in","value":["Draft","Active"]}]}""",
            pricey.ToJsonString());

        var mixed = ValuesWhere(new CondAny(
        [
            new CondCompare("brand", CondOp.IsNull, null),
            new CondNot(new CondCompare("releasedOn", CondOp.Lt, new DateOnly(2026, 1, 31))),
            new CondCompare("checkedAt", CondOp.Ge, new DateTime(2026, 1, 31, 9, 30, 0, DateTimeKind.Utc)),
            new CondCompare("stock", CondOp.Gt, 5L),
            new CondCompare("featured", CondOp.Eq, true),
            new CondCompare("price", CondOp.Lt, 19.50m),
        ]));
        output.WriteLine(mixed.ToJsonString());
        Assert.Equal(
            """{"any":[{"field":"brand","op":"isNull"},{"not":{"field":"releasedOn","op":"lt","value":"2026-01-31"}},""" +
            """{"field":"checkedAt","op":"ge","value":"2026-01-31T09:30:00Z"},{"field":"stock","op":"gt","value":5},""" +
            """{"field":"featured","op":"eq","value":true},{"field":"price","op":"lt","value":"19.5"}]}""",
            mixed.ToJsonString());
        Assert.False(mixed["any"]![0]!.AsObject().ContainsKey("value"));
    }

    [Fact]
    public void Datetime_value_keeps_fractional_seconds_in_utc()
    {
        var where = ValuesWhere(new CondCompare("checkedAt", CondOp.Lt, new DateTime(2026, 1, 31, 9, 30, 0, 250, DateTimeKind.Utc)));
        Assert.Equal("2026-01-31T09:30:00.25Z", (string?)where["value"]);
    }

    // ---- navigation ----

    [Fact]
    public void Draft_products_item()
    {
        var m = Compute(Ui());
        var items = Assert.Single(m.Navigation).Items;
        Assert.Equal(["Products", "Draft products", "Active products", "Discontinued products", "Brands", "Categories"],
            items.Select(i => i.Label.Text));
        Assert.Equal(new UiNavItem(new UiLabel("catalogue.pages.ProductList.views.DraftProducts", "Draft products"), "ProductList")
            { View = "DraftProducts" }, items[1]);
        var json = JsonItems(m);
        output.WriteLine(json[1]!.ToJsonString());
        Assert.Equal(
            """{"label":{"key":"catalogue.pages.ProductList.views.DraftProducts","text":"Draft products"},"page":"ProductList","view":"DraftProducts"}""",
            json[1]!.ToJsonString());
        Assert.False(json[0]!.AsObject().ContainsKey("view"));
        Assert.False(json[4]!.AsObject().ContainsKey("view"));
        Assert.Equal("catalogue/product", m.StartRoute);
    }

    [Fact]
    public void Start_on_a_view()
    {
        var nav = new[] { new NavGroupDef("Catalogue", [ViewItem("DraftProducts"), new(C, "ProductList"), new(C, "BrandList")]) };
        var m = Compute(Ui(navigation: nav));
        Assert.Equal("catalogue/product?view=DraftProducts", m.StartRoute);
        Assert.Equal("catalogue/product?view=DraftProducts", EffectiveUi.ComputeFeature(Pilot.Model(), Ui(navigation: nav), C).StartRoute);
        Assert.Equal("catalogue/product?view=DraftProducts", (string?)JsonNode.Parse(m.ToJson())!["startRoute"]);
    }

    [Fact]
    public void Start_route_on_a_view_follows_the_callers_items()
    {
        var nav = new[]
        {
            new NavGroupDef("Products", [ViewItem("ActiveProducts")]),
            new NavGroupDef("Setup", [new(C, "BrandList")]),
        };
        Assert.Equal("catalogue/product?view=ActiveProducts", Compute(Ui(navigation: nav), "Warehouse").StartRoute);
        Assert.Equal("", Compute(Ui(navigation: nav), "Finance").StartRoute);
    }

    [Fact]
    public void Warehouse_metadata()
    {
        var m = Compute(Ui(), "Warehouse");
        Assert.Equal(["ProductList", "ProductDetail"], m.Pages.Select(p => p.Name));
        var group = Assert.Single(m.Navigation);
        Assert.Equal(["Products", "Draft products", "Active products", "Discontinued products"], group.Items.Select(i => i.Label.Text));
        Assert.Equal([null, "DraftProducts", "ActiveProducts", "DiscontinuedProducts"], group.Items.Select(i => i.View));
        Assert.Equal(["DraftProducts", "ActiveProducts", "DiscontinuedProducts"], Pilot.Page(m, "ProductList").Views!.Select(v => v.Name));
        Assert.Null(Pilot.Page(m, "ProductList").Actions);
        Assert.Equal("catalogue/product", m.StartRoute);
    }

    [Fact]
    public void Items_of_an_unreadable_page_are_dropped_with_their_views()
    {
        // Finance reads no catalogue entity: no pages, no items, no views.
        var finance = Compute(Ui(), "Finance");
        Assert.Empty(finance.Pages);
        Assert.Empty(finance.Navigation);
        Assert.DoesNotContain("\"view\"", finance.ToJson());

        // Sales reads everything, so it keeps every item.
        Assert.Equal(6, Assert.Single(Compute(Ui(), "Sales").Navigation).Items.Count);
    }

    [Fact]
    public void Same_metadata_for_the_same_roles_with_views()
    {
        var model = Pilot.Model();
        var a = EffectiveUi.Compute(model, Ui(), new Caller("manager.dev", new HashSet<string> { "Manager", "Sales" }));
        var b = EffectiveUi.Compute(model, Ui(), new Caller("other.dev", new HashSet<string> { "Sales", "Manager" }));
        Assert.Equal(a.ToJson(), b.ToJson());
    }
}
