using Karu.Metamodel;
using Karu.Metamodel.Ui;
using Karu.Ui;

namespace Karu.Ui.Tests;

/// <summary>add-reference-snapshot group 4 (reference-snapshots "Order line metadata", design D8): a snapshot field is
/// read-only on the detail page and in child grids and absent from the create page, like the owner field.</summary>
public class SnapshotUiTests
{
    private static FieldDef Snapshot(string entity, string name, string path, FieldDef source, bool required = true) =>
        new FieldDef(name, source.Type, Naming.Column(name), Label.ForField("sales", entity, name), required: required, max: source.Max,
            precision: source.Precision, scale: source.Scale, readOnly: true)
        { Snapshot = new SnapshotDef(path, path[..path.IndexOf('.')], source) };

    private static AppModel Model()
    {
        var sku = new FieldDef("sku", FieldType.String, "sku", Label.ForField("catalogue", "Product", "sku"), required: true, max: 40);
        var price = new FieldDef("price", FieldType.Decimal, "price", Label.ForField("catalogue", "Product", "price"), required: true, precision: 12, scale: 2);
        var customerName = new FieldDef("name", FieldType.String, "name", Label.ForField("sales", "Customer", "name"), required: true, max: 100);
        var product = new EntityDef("catalogue", "Product", [sku, price]);
        var customer = new EntityDef("sales", "Customer", [customerName]);
        ReferenceTarget To(string qualified, string feature, string name) => new(qualified, Naming.Table(feature, name));
        var order = new EntityDef("sales", "Order",
            [new FieldDef("number", FieldType.String, "number", Label.ForField("sales", "Order", "number"), required: true)], isAggregate: true,
            children: [new ChildCollectionDef("lines", "Sales.OrderLine", Label.ForField("sales", "Order", "lines"))]);
        var line = new EntityDef("sales", "OrderLine",
        [
            new FieldDef("product", FieldType.Ref, "product_id", Label.ForField("sales", "OrderLine", "product"), required: true, target: To("Catalogue.Product", "catalogue", "Product")),
            new FieldDef("quantity", FieldType.Int, "quantity", Label.ForField("sales", "OrderLine", "quantity"), required: true),
            Snapshot("OrderLine", "sku", "product.sku", sku),
            Snapshot("OrderLine", "unitPrice", "product.price", price),
        ], owner: new OwnerDef("Sales.Order", "lines"), ownerField: FieldDef.ForOwner("sales", "OrderLine", "Order", To("Sales.Order", "sales", "Order")));
        var invoice = new EntityDef("sales", "Invoice",
        [
            new FieldDef("customer", FieldType.Ref, "customer_id", Label.ForField("sales", "Invoice", "customer"), target: To("Sales.Customer", "sales", "Customer")),
            Snapshot("Invoice", "customerName", "customer.name", customerName, required: false),
        ]);
        return new AppModel("shop", "Shop", [new FeatureDef("catalogue", "Catalogue", [product]), new FeatureDef("sales", "Sales", [customer, order, line, invoice])],
            new DataSourceDef("main", "sqlite", "shop.db"));
    }

    [Fact]
    public void Order_line_metadata()
    {
        var metadata = EffectiveUi.Compute(Model(), UiOverrides.Empty);
        foreach (var name in new[] { "OrderDetail", "OrderCreate" })
        {
            var lines = Assert.Single(Pilot.Page(metadata, name).Children!);
            Assert.Equal(["product", "quantity", "sku", "unitPrice"], lines.Fields.Select(f => f.Field));
            Assert.Equal([null, null, true, true], lines.Fields.Select(f => f.ReadOnly));
        }
    }

    [Fact]
    public void A_root_snapshot_is_read_only_on_the_detail_page_and_absent_from_the_create_page()
    {
        var metadata = EffectiveUi.Compute(Model(), UiOverrides.Empty);
        var detail = Pilot.Page(metadata, "InvoiceDetail");
        Assert.Equal(["customer", "customerName"], detail.Fields!.Select(f => f.Field));
        Assert.Equal([null, true], detail.Fields!.Select(f => f.ReadOnly));
        var create = Pilot.Page(metadata, "InvoiceCreate");
        Assert.Equal(["customer"], create.Fields!.Select(f => f.Field));
    }
}
