using System.Text.Json.Nodes;
using Karu.Metamodel;
using Karu.Ui;

namespace Karu.Ui.Tests;

public class DefaultUiTests
{
    private static string Here([System.Runtime.CompilerServices.CallerFilePath] string p = "") => p;

    private static FieldDef F(string entity, string name, FieldType t, bool req = false, decimal? min = null,
        decimal? max = null, string[]? values = null, int scale = 2, string? target = null)
    {
        var labels = values?.Select(v => Label.ForEnumValue("catalogue", entity, name, v)).ToArray();
        var refTarget = target == null ? null : new ReferenceTarget($"Catalogue.{target}", Naming.Table("catalogue", target));
        return new FieldDef(name, t, t == FieldType.Ref ? Naming.ReferenceColumn(name) : Naming.Column(name),
            Label.ForField("catalogue", entity, name), required: req, min: min, max: max, enumValues: values,
            enumLabels: labels, scale: scale, target: refTarget);
    }

    /// <summary>The sample catalogue (samples/backoffice) built in code: Product first, then Brand and Category.</summary>
    private static AppModel Model(bool ean = false)
    {
        var fields = new List<FieldDef>
        {
            F("Product", "sku", FieldType.String, req: true, max: 32),
            F("Product", "name", FieldType.String, req: true, max: 200),
            F("Product", "brand", FieldType.Ref, req: true, target: "Brand"),
            F("Product", "category", FieldType.Ref, req: true, target: "Category"),
            F("Product", "price", FieldType.Decimal, req: true, min: 0.00m),
            F("Product", "warrantyMonths", FieldType.Int, req: true, min: 0, max: 120),
            F("Product", "status", FieldType.Enum, req: true, values: ["Draft", "Active", "Discontinued"]),
        };
        if (ean) fields.Add(F("Product", "ean", FieldType.String, max: 13));
        var product = new EntityDef("catalogue", "Product", fields);
        var brand = new EntityDef("catalogue", "Brand", [F("Brand", "name", FieldType.String, req: true, max: 100)]);
        var category = new EntityDef("catalogue", "Category",
        [
            F("Category", "name", FieldType.String, req: true, max: 100),
            F("Category", "parent", FieldType.Ref, target: "Category"),
        ]);
        return new AppModel("backoffice", "Backoffice", [new FeatureDef("catalogue", "Catalogue", [product, brand, category])],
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
        var detail = Page(m, "ProductDetail");
        Assert.Equal(("detail", "catalogue/product/:id", true), (detail.Template, detail.Route, detail.IsDefault));
        Assert.Equal(("catalogue/Product", "/api/data/catalogue/Product"), (detail.Entity, detail.DataEndpoint));
        Assert.Equal(("catalogue/Product", "/api/data/catalogue/Product"), (create.Entity, create.DataEndpoint));
        Assert.Equal(("catalogue.pages.ProductDetail", "Product"), (detail.Title.Key, detail.Title.Text));
        Assert.Equal("ProductList", detail.ListPage);
    }

    [Fact]
    public void Pages_are_ordered_list_create_detail_per_entity()
    {
        var m = DefaultUi.Compute(Model());
        Assert.Equal(["ProductList", "ProductCreate", "ProductDetail", "BrandList", "BrandCreate", "BrandDetail",
            "CategoryList", "CategoryCreate", "CategoryDetail"], m.Pages.Select(p => p.Name));
    }

    [Fact]
    public void Default_single_section()
    {
        var m = DefaultUi.Compute(Model());
        foreach (var name in new[] { "BrandCreate", "BrandDetail" })
        {
            var section = Assert.Single(Page(m, name).Sections!);
            Assert.Null(section.Title);
            Assert.Equal(["name"], section.Fields);
        }
        var product = Assert.Single(Page(m, "ProductDetail").Sections!);
        Assert.Equal(["sku", "name", "brand", "category", "price", "warrantyMonths", "status"], product.Fields);
        Assert.Equal(System.Text.Json.JsonSerializer.Serialize(Page(m, "ProductCreate").Fields, UiMetadata.JsonOptions),
            System.Text.Json.JsonSerializer.Serialize(Page(m, "ProductDetail").Fields, UiMetadata.JsonOptions));
    }

    [Fact]
    public void Product_list_columns()
    {
        var list = Page(DefaultUi.Compute(Model()), "ProductList");
        Assert.Equal(["sku", "name", "brand", "category", "price", "warrantyMonths", "status"], list.Columns!.Select(c => c.Field));
        Assert.Equal("ref", list.Columns!.Single(c => c.Field == "brand").Type);
        Assert.All(list.Columns!, c => Assert.True(c.Sortable));
        Assert.Equal(new UiSort("id", "asc"), list.DefaultSort);
        var action = Assert.Single(list.Actions!);
        Assert.Equal(("create", "ProductCreate", "New product"), (action.Name, action.Page, action.Label.Text));
        Assert.Equal("ProductDetail", list.DetailPage);
        Assert.Null(list.Query);
        Assert.Null(list.Filters);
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
        Assert.Equal(("ref", (bool?)true, "/api/lookup/catalogue/Category"), (category.Type, category.Required, category.Lookup));
        var status = create.Fields!.Single(f => f.Field == "status");
        Assert.Equal(["Draft", "Active", "Discontinued"], status.Values!.Select(v => v.Value));
        Assert.All(status.Values!, v => Assert.False(string.IsNullOrEmpty(v.Label.Text)));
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
        Assert.Equal("ean", Page(m, "ProductDetail").Fields!.Last().Field);
        Assert.Equal("ean", Page(m, "ProductDetail").Sections!.Single().Fields.Last());
    }

    [Fact]
    public void Serialises_to_golden_json()
    {
        var actual = JsonNode.Parse(DefaultUi.Compute(Model()).ToJson())!;
        var path = Path.Combine(AppContext.BaseDirectory, "golden", "product-metadata.json");
        if (Environment.GetEnvironmentVariable("KARU_UPDATE_GOLDEN") == "1")
        {
            var source = Path.Combine(Path.GetDirectoryName(Here())!, "golden", "product-metadata.json");
            File.WriteAllText(source, actual.ToJsonString(new() { WriteIndented = true }) + "\n");
            File.WriteAllText(path, actual.ToJsonString(new() { WriteIndented = true }) + "\n");
        }
        var expected = JsonNode.Parse(File.ReadAllText(path))!;
        Assert.True(JsonNode.DeepEquals(expected, actual), actual.ToJsonString(new() { WriteIndented = true }));
    }
}
