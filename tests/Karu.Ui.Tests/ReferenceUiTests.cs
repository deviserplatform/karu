using System.Text.Json.Nodes;
using Karu.Metamodel;
using Karu.Ui;

namespace Karu.Ui.Tests;

/// <summary>Default UI for the pilot catalogue (Product, Brand, Category with references), built in code.</summary>
public class ReferenceUiTests
{
    private static FieldDef F(string feature, string entity, string name, FieldType t, bool req = false,
        decimal? min = null, decimal? max = null, string[]? values = null, string? target = null)
    {
        var labels = values?.Select(v => Label.ForEnumValue(feature, entity, name, v)).ToArray();
        var refTarget = target == null ? null : new ReferenceTarget($"{Naming.PascalCase(feature)}.{target}", Naming.Table(feature, target));
        return new FieldDef(name, t, t == FieldType.Ref ? Naming.ReferenceColumn(name) : Naming.Column(name),
            Label.ForField(feature, entity, name), required: req, min: min, max: max, enumValues: values,
            enumLabels: labels, target: refTarget);
    }

    internal static AppModel Model()
    {
        const string c = "catalogue";
        var product = new EntityDef(c, "Product",
        [
            F(c, "Product", "sku", FieldType.String, req: true, max: 32),
            F(c, "Product", "name", FieldType.String, req: true, max: 200),
            F(c, "Product", "brand", FieldType.Ref, req: true, target: "Brand"),
            F(c, "Product", "category", FieldType.Ref, req: true, target: "Category"),
            F(c, "Product", "price", FieldType.Decimal, req: true, min: 0m),
            F(c, "Product", "warrantyMonths", FieldType.Int, req: true, min: 0, max: 120),
            F(c, "Product", "status", FieldType.Enum, req: true, values: ["Draft", "Active", "Discontinued"]),
        ]);
        var brand = new EntityDef(c, "Brand", [F(c, "Brand", "name", FieldType.String, req: true, max: 100)]);
        var category = new EntityDef(c, "Category",
        [
            F(c, "Category", "name", FieldType.String, req: true, max: 100),
            F(c, "Category", "parent", FieldType.Ref, target: "Category"),
        ]);
        return new AppModel("backoffice", "Backoffice",
            [new FeatureDef(c, "Catalogue", [product, brand, category])],
            new DataSourceDef("main", "sqlite", "backoffice.db"));
    }

    private static UiPage Page(UiMetadata m, string name) => m.Pages.Single(p => p.Name == name);

    [Fact]
    public void Product_list_columns()
    {
        var list = Page(DefaultUi.Compute(Model()), "ProductList");
        Assert.Equal(["sku", "name", "brand", "category", "price", "warrantyMonths", "status"], list.Columns!.Select(c => c.Field));
        Assert.All(list.Columns!, c => Assert.True(c.Sortable));
        var brand = list.Columns!.Single(c => c.Field == "brand");
        Assert.Equal("ref", brand.Type);
        Assert.Null(brand.Lookup);
        var action = Assert.Single(list.Actions!);
        Assert.Equal(("create", "ProductCreate"), (action.Name, action.Page));
    }

    [Fact]
    public void Product_form_fields()
    {
        var create = Page(DefaultUi.Compute(Model()), "ProductCreate");
        var sku = create.Fields!.Single(f => f.Field == "sku");
        Assert.Equal((true, 32), (sku.Required, sku.MaxLength));
        var price = create.Fields!.Single(f => f.Field == "price");
        Assert.Equal(("decimal", "0", 2), (price.Type, price.Min, price.Scale));
        var category = create.Fields!.Single(f => f.Field == "category");
        Assert.Equal(("ref", true, "/api/lookup/catalogue/Category"), (category.Type, category.Required, category.Lookup));
        Assert.Equal("/api/lookup/catalogue/Brand", create.Fields!.Single(f => f.Field == "brand").Lookup);
        var status = create.Fields!.Single(f => f.Field == "status");
        Assert.Equal(["Draft", "Active", "Discontinued"], status.Values!.Select(v => v.Value));
        Assert.All(status.Values!, v => Assert.False(string.IsNullOrEmpty(v.Label.Text)));
    }

    [Fact]
    public void Self_reference_form_field_is_optional_lookup()
    {
        var parent = Page(DefaultUi.Compute(Model()), "CategoryCreate").Fields!.Single(f => f.Field == "parent");
        Assert.Equal(("ref", (bool?)null, "/api/lookup/catalogue/Category"), (parent.Type, parent.Required, parent.Lookup));
    }

    [Fact]
    public void Ref_json_shape()
    {
        var json = JsonNode.Parse(DefaultUi.Compute(Model()).ToJson())!;
        var pages = json["pages"]!.AsArray();
        var column = pages.Single(p => (string?)p!["name"] == "ProductList")!["columns"]!.AsArray()
            .Single(c => (string?)c!["field"] == "brand")!;
        var field = pages.Single(p => (string?)p!["name"] == "ProductCreate")!["fields"]!.AsArray()
            .Single(c => (string?)c!["field"] == "category")!;
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse("""
            {"field":"brand","label":{"key":"catalogue.Product.brand","text":"Brand"},"type":"ref","sortable":true}
            """), column), column.ToJsonString());
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse("""
            {"field":"category","label":{"key":"catalogue.Product.category","text":"Category"},"type":"ref","required":true,"lookup":"/api/lookup/catalogue/Category"}
            """), field), field.ToJsonString());
    }

    [Fact]
    public void Lookup_uses_target_feature_folder()
    {
        const string o = "order-management";
        var customer = new EntityDef(o, "Customer", [F(o, "Customer", "name", FieldType.String)]);
        var order = new EntityDef("sales", "Order",
            [new FieldDef("customer", FieldType.Ref, "customer_id", Label.ForField("sales", "Order", "customer"),
                target: new ReferenceTarget("OrderManagement.Customer", Naming.Table(o, "Customer")))]);
        var model = new AppModel("app", "App",
            [new FeatureDef("sales", "Sales", [order]), new FeatureDef(o, "OrderManagement", [customer])],
            new DataSourceDef("main", "sqlite", "app.db"));
        var field = Page(DefaultUi.Compute(model), "OrderCreate").Fields!.Single();
        Assert.Equal("/api/lookup/order-management/Customer", field.Lookup);
    }

    [Fact]
    public void Pilot_navigation()
    {
        var m = DefaultUi.Compute(Model());
        var group = Assert.Single(m.Navigation);
        Assert.Equal("Catalogue", group.Label.Text);
        Assert.Equal([("Products", "ProductList"), ("Brands", "BrandList"), ("Categories", "CategoryList")],
            group.Items.Select(i => (i.Label.Text, i.Page)));
        Assert.Equal("catalogue/product", m.StartRoute);
    }

    [Fact]
    public void No_page_contains_platform_fields()
    {
        var m = DefaultUi.Compute(Model());
        Assert.Equal(9, m.Pages.Count);
        foreach (var page in m.Pages)
        {
            var names = (page.Columns ?? page.Fields!).Select(f => f.Field).ToList();
            Assert.DoesNotContain("deletedAt", names);
            Assert.DoesNotContain("id", names);
        }
        Assert.DoesNotContain("deletedAt", m.ToJson());
    }
}
