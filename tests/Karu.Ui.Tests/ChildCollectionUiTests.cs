using Karu.Metamodel;
using Karu.Metamodel.Ui;
using Karu.Ui;

namespace Karu.Ui.Tests;

public class ChildCollectionUiTests
{
    private static FieldDef Text(string entity, string name, bool computed = false) => new(name, FieldType.String,
        Naming.Column(name), Label.ForField("customers", entity, name), required: !computed,
        computed: computed ? "Customers.FormatAddress" : null);

    private static AppModel Model()
    {
        var customer = new EntityDef("customers", "Customer", [Text("Customer", "name")], isAggregate: true,
            children: [new ChildCollectionDef("addresses", "Customers.CustomerAddress", Label.ForField("customers", "Customer", "addresses"))]);
        var owner = FieldDef.ForOwner("customers", "CustomerAddress", "Customer",
            new ReferenceTarget("Customers.Customer", Naming.Table("customers", "Customer")));
        var address = new EntityDef("customers", "CustomerAddress", [Text("CustomerAddress", "label"), Text("CustomerAddress", "formatted", computed: true)], owner: new OwnerDef("Customers.Customer", "addresses"), ownerField: owner);
        var product = new EntityDef("catalogue", "Product", [new FieldDef("name", FieldType.String, "name", Label.ForField("catalogue", "Product", "name"))]);
        return new AppModel("backoffice", "Backoffice", [
            new FeatureDef("customers", "Customers", [customer, address]),
            new FeatureDef("catalogue", "Catalogue", [product]),
        ], new DataSourceDef("main", "sqlite", "backoffice.db"));
    }

    [Fact]
    public void Child_entity_has_no_pages_or_default_navigation_item()
    {
        var metadata = EffectiveUi.Compute(Model(), UiOverrides.Empty);
        Assert.DoesNotContain(metadata.Pages, p => p.Name.StartsWith("CustomerAddress", StringComparison.Ordinal));
        var group = metadata.Navigation.Single(g => g.Label.Key == "customers.label");
        Assert.Equal(["CustomerList"], group.Items.Select(i => i.Page));
    }

    [Fact]
    public void Root_detail_and_create_have_child_fields_without_owner_and_computed_readonly()
    {
        var metadata = EffectiveUi.Compute(Model(), UiOverrides.Empty);
        foreach (var name in new[] { "CustomerDetail", "CustomerCreate" })
        {
            var collection = Assert.Single(metadata.Pages.Single(p => p.Name == name).Children!);
            Assert.Equal(("addresses", "customers.Customer.addresses", "Addresses", "customers/CustomerAddress"),
                (collection.Name, collection.Label.Key, collection.Label.Text, collection.Entity));
            Assert.Equal(["label", "formatted"], collection.Fields.Select(f => f.Field));
            Assert.True(collection.Fields.Single(f => f.Field == "formatted").ReadOnly);
            Assert.DoesNotContain(collection.Fields, f => f.Field == "customer");
            var json = System.Text.Json.JsonSerializer.Serialize(collection, UiMetadata.JsonOptions);
            Assert.Equal("{\"name\":\"addresses\",\"label\":{\"key\":\"customers.Customer.addresses\",\"text\":\"Addresses\"},\"entity\":\"customers/CustomerAddress\",\"fields\":[{\"field\":\"label\",\"label\":{\"key\":\"customers.CustomerAddress.label\",\"text\":\"Label\"},\"type\":\"string\",\"required\":true},{\"field\":\"formatted\",\"label\":{\"key\":\"customers.CustomerAddress.formatted\",\"text\":\"Formatted\"},\"type\":\"string\",\"readOnly\":true}]}", json);
        }
    }

    [Fact]
    public void Declared_root_detail_keeps_children()
    {
        var model = Model();
        var detail = new PageDef("CustomerDetail", "customers", PageTemplate.Detail, null,
            new FormDef("Customers.Customer", [new SectionDef("Main", ["name"])]));
        var ui = new UiOverrides([new FeatureUi("customers", [detail], null)]);
        var page = EffectiveUi.Compute(model, ui).Pages.Single(p => p.Name == "CustomerDetail");
        Assert.Single(page.Children!);
    }

    [Fact]
    public void Non_aggregate_entity_has_no_children_metadata()
    {
        var product = EffectiveUi.Compute(Model(), UiOverrides.Empty).Pages.Single(p => p.Name == "ProductDetail");
        Assert.Null(product.Children);
        Assert.DoesNotContain("children", System.Text.Json.JsonSerializer.Serialize(product, UiMetadata.JsonOptions));
    }
}
