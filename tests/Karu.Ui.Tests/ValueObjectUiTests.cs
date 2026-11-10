using Karu.Metamodel;
using Karu.Metamodel.Ui;
using Karu.Ui;

namespace Karu.Ui.Tests;

public class ValueObjectUiTests
{
    private static FieldDef Scalar(string entity, string name, FieldType type, bool required = false, decimal? max = null) =>
        new(name, type, Naming.Column(name), Label.ForField("customers", entity, name), required: required, max: max);

    private static (AppModel Model, UiOverrides Ui) Build(bool declaredGrid = false)
    {
        const string feature = "customers";
        var address = new ValueObjectDef(feature, "Address", [
            Scalar("Address", "line1", FieldType.String, true, 120),
            Scalar("Address", "line2", FieldType.String, false, 120),
            Scalar("Address", "city", FieldType.String, true, 80),
        ]);
        var customer = new EntityDef(feature, "Customer", [
            Scalar("Customer", "name", FieldType.String, true),
            FieldDef.ForValue("billing", Label.ForField(feature, "Customer", "billing"), address, required: true),
        ]);
        var query = new QueryDef("CustomersByCity", "customers", customer.QualifiedName, ["name", "billing.city"], null, [new OrderDef("billing.city")]);
        var model = new AppModel("backoffice", "Backoffice", [new FeatureDef(feature, "Customers", [customer], [query])
            { ValueObjects = [address] }], new DataSourceDef("main", "sqlite", "backoffice.db"));
        var page = declaredGrid
            ? new PageDef("ByCity", feature, PageTemplate.List, new GridDef("Customers.CustomersByCity", ["billing.city"], ["billing.city"]), null)
            : null;
        return (model, new UiOverrides([new FeatureUi(feature, page == null ? [] : [page], null)]));
    }

    [Fact]
    public void Form_value_field_has_ordered_part_labels_and_combined_rules()
    {
        var (model, ui) = Build();
        var metadata = EffectiveUi.Compute(model, ui);
        var billing = metadata.Pages.Single(p => p.Name == "CustomerCreate").Fields!.Single(f => f.Field == "billing");
        Assert.Equal("value", billing.Type);
        Assert.True(billing.Required);
        Assert.Equal(["line1", "line2", "city"], billing.Fields!.Select(f => f.Field));
        var firstPart = billing.Fields![0];
        Assert.Equal("customers.Address.line1", firstPart.Label.Key);
        Assert.Equal(("string", (bool?)true, 120), (firstPart.Type, firstPart.Required, firstPart.MaxLength));
        Assert.Null(billing.Fields[1].Required);
        Assert.DoesNotContain("billing", metadata.Pages.Single(p => p.Name == "CustomerList").Columns!.Select(c => c.Field));
    }

    [Fact]
    public void Declared_grid_columns_and_filters_resolve_value_parts()
    {
        var (model, ui) = Build(declaredGrid: true);
        var page = EffectiveUi.Compute(model, ui).Pages.Single(p => p.Name == "ByCity");
        var firstColumn = page.Columns![0];
        Assert.Equal("billing.city", firstColumn.Field);
        Assert.Equal(("customers.Customer.billing.city", "Billing city"), (firstColumn.Label.Key, firstColumn.Label.Text));
        var filters = page.Filters!;
        Assert.Equal("billing.city", Assert.Single(filters).Field);
        Assert.Contains("contains", filters[0].Ops!);
        Assert.DoesNotContain("isNull", filters[0].Ops!);
        var billing = EffectiveUi.Compute(Build().Model, Build().Ui).Pages.Single(p => p.Name == "CustomerCreate").Fields!.Single(f => f.Field == "billing");
        var json = System.Text.Json.JsonSerializer.Serialize(billing, UiMetadata.JsonOptions);
        Assert.Equal("{\"field\":\"billing\",\"label\":{\"key\":\"customers.Customer.billing\",\"text\":\"Billing\"},\"type\":\"value\",\"required\":true,\"fields\":[{\"field\":\"line1\",\"label\":{\"key\":\"customers.Address.line1\",\"text\":\"Line1\"},\"type\":\"string\",\"required\":true,\"maxLength\":120},{\"field\":\"line2\",\"label\":{\"key\":\"customers.Address.line2\",\"text\":\"Line2\"},\"type\":\"string\",\"maxLength\":120},{\"field\":\"city\",\"label\":{\"key\":\"customers.Address.city\",\"text\":\"City\"},\"type\":\"string\",\"required\":true,\"maxLength\":80}]}", json);
    }
}
