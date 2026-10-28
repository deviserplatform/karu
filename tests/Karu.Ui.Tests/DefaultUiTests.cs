using System.Text.Json.Nodes;
using Karu.Metamodel;
using Karu.Ui;

namespace Karu.Ui.Tests;

public class DefaultUiTests
{
    private static FieldDef F(string name, FieldType t, bool req = false, decimal? min = null, decimal? max = null,
        string[]? values = null, int scale = 2)
    {
        var labels = values?.Select(v => Label.ForEnumValue("catalogue", "Product", name, v)).ToArray();
        return new FieldDef(name, t, Naming.Column(name), Label.ForField("catalogue", "Product", name),
            required: req, min: min, max: max, enumValues: values, enumLabels: labels, scale: scale);
    }

    private static AppModel Model(bool ean = false)
    {
        var fields = new List<FieldDef>
        {
            F("sku", FieldType.String, req: true, max: 32),
            F("name", FieldType.String, req: true, max: 120),
            F("brand", FieldType.String, max: 60),
            F("category", FieldType.Enum, req: true, values: ["Televisions", "Audio", "Phones", "Laptops", "Tablets", "Accessories"]),
            F("price", FieldType.Decimal, req: true, min: 0.00m),
            F("warrantyMonths", FieldType.Int, min: 0, max: 120),
        };
        if (ean) fields.Add(F("ean", FieldType.String, max: 13));
        var product = new EntityDef("catalogue", "Product", fields);
        return new AppModel("backoffice", "Backoffice", [new FeatureDef("catalogue", "Catalogue", [product])],
            new DataSourceDef("main", "sqlite", "backoffice.db"));
    }

    private static UiPage Page(UiMetadata m, string name) => m.Pages.Single(p => p.Name == name);

    [Fact]
    public void Pages_for_Product()
    {
        var m = DefaultUi.Compute(Model());
        var list = Page(m, "ProductList");
        var create = Page(m, "ProductCreate");
        Assert.Equal(("list", "catalogue/product", true), (list.Template, list.Route, list.IsDefault));
        Assert.Equal(("form", "catalogue/product/new", true), (create.Template, create.Route, create.IsDefault));
        Assert.Equal("/api/data/catalogue/Product", list.DataEndpoint);
        Assert.Equal("Products", list.Title.Text);
        Assert.Equal("catalogue.pages.ProductList", list.Title.Key);
        Assert.Equal("New product", create.Title.Text);
    }

    [Fact]
    public void Product_list_columns()
    {
        var list = Page(DefaultUi.Compute(Model()), "ProductList");
        Assert.Equal(["sku", "name", "brand", "category", "price", "warrantyMonths"], list.Columns!.Select(c => c.Field));
        Assert.All(list.Columns!, c => Assert.True(c.Sortable));
        Assert.Equal(new UiSort("id", "asc"), list.DefaultSort);
        var action = Assert.Single(list.Actions!);
        Assert.Equal(("create", "ProductCreate", "New product"), (action.Name, action.Page, action.Label.Text));
    }

    [Fact]
    public void Product_form_fields()
    {
        var create = Page(DefaultUi.Compute(Model()), "ProductCreate");
        var sku = create.Fields!.Single(f => f.Field == "sku");
        Assert.True(sku.Required);
        Assert.Equal(32, sku.MaxLength);
        var price = create.Fields!.Single(f => f.Field == "price");
        Assert.Equal("decimal", price.Type);
        Assert.Equal("0", price.Min);
        Assert.Equal(2, price.Scale);
        var warranty = create.Fields!.Single(f => f.Field == "warrantyMonths");
        Assert.Equal(0L, warranty.Min);
        Assert.Equal(120L, warranty.Max);
        var category = create.Fields!.Single(f => f.Field == "category");
        Assert.Equal(6, category.Values!.Count);
        Assert.All(category.Values!, v => Assert.False(string.IsNullOrEmpty(v.Label.Text)));
        Assert.Equal("Televisions", category.Values![0].Value);
    }

    [Fact]
    public void Pilot_navigation()
    {
        var m = DefaultUi.Compute(Model());
        var group = Assert.Single(m.Navigation);
        Assert.Equal("Catalogue", group.Label.Text);
        var item = Assert.Single(group.Items);
        Assert.Equal(("Products", "ProductList"), (item.Label.Text, item.Page));
        Assert.Equal("catalogue/product", m.StartRoute);
    }

    [Fact]
    public void Envelope_labels_are_key_text_objects()
    {
        var m = DefaultUi.Compute(Model());
        Assert.Equal("backoffice", m.App.Name);
        var json = JsonNode.Parse(m.ToJson())!;
        void Check(JsonNode? n)
        {
            if (n is JsonObject o)
            {
                foreach (var (k, v) in o)
                {
                    if (k is "label" or "title") Assert.True(v is JsonObject lo && lo["key"] is not null && lo["text"] is not null, k);
                    Check(v);
                }
            }
            else if (n is JsonArray a) foreach (var x in a) Check(x);
        }
        Check(json);
        Assert.Equal(new[] { "app", "modelCommit", "startRoute", "navigation", "pages" }.Order(),
            json.AsObject().Select(p => p.Key).Order());
    }

    [Fact]
    public void New_field_appears_last()
    {
        var m = DefaultUi.Compute(Model(ean: true));
        Assert.Equal("ean", Page(m, "ProductList").Columns!.Last().Field);
        var ean = Page(m, "ProductCreate").Fields!.Last();
        Assert.Equal("ean", ean.Field);
        Assert.Equal(13, ean.MaxLength);
    }

    [Fact]
    public void Serialises_to_golden_json()
    {
        var actual = JsonNode.Parse(DefaultUi.Compute(Model()).ToJson())!;
        var path = Path.Combine(AppContext.BaseDirectory, "golden", "product-metadata.json");
        var expected = JsonNode.Parse(File.ReadAllText(path))!;
        Assert.True(JsonNode.DeepEquals(expected, actual), actual.ToJsonString(new() { WriteIndented = true }));
    }
}
