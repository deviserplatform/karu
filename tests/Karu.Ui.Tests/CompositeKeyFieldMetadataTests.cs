using Karu.Metamodel;
using Karu.Ui;

namespace Karu.Ui.Tests;

/// <summary>Add-composite-keys task 6.2: every part of a composite key is <c>key: true</c> and the first fields of the
/// create and detail forms, in key order (not declaration order). Models are built in code.</summary>
public class CompositeKeyFieldMetadataTests
{
    private const string S = "sales";

    private static FieldDef Text(string entity, string name, bool required = true, long? max = 40) =>
        new(name, FieldType.String, name, Label.ForField(S, entity, name), required: required, max: max);

    private static AppModel Model()
    {
        var order = new EntityDef(S, "Order", [Text("Order", "customer")]);
        var orderRef = new FieldDef("order", FieldType.Ref, "order_id", Label.ForField(S, "OrderLine", "order"), required: true,
            target: new ReferenceTarget("Sales.Order", Naming.Table(S, "Order"), KeyType: KeyType.Int));
        // Declared quantity-first, note in the middle, key parts last: the key order is product then order.
        var quantity = new FieldDef("quantity", FieldType.Int, "quantity", Label.ForField(S, "OrderLine", "quantity"), required: true);
        var line = new EntityDef(S, "OrderLine",
            [quantity, Text("OrderLine", "note", required: false), Text("OrderLine", "product"), orderRef],
            key: KeyDef.Composite([Text("OrderLine", "product"), orderRef]));
        return new AppModel("app", "App", [new FeatureDef(S, "Sales", [order, line])], new DataSourceDef("main", "sqlite", "app.db"));
    }

    private static UiPage Page(UiMetadata m, string name) => m.Pages.Single(p => p.Name == name);

    [Fact]
    public void Every_key_part_is_a_key_field_first_on_the_form_in_key_order()
    {
        var m = DefaultUi.Compute(Model());
        foreach (var page in new[] { "OrderLineCreate", "OrderLineDetail" })
        {
            var fields = Page(m, page).Fields!;
            Assert.Equal(["product", "order", "quantity", "note"], fields.Select(f => f.Field));
            Assert.Equal([true, true, null, null], fields.Select(f => f.Key));
            Assert.All(fields.Take(2), f => Assert.Equal(true, f.Required));
            Assert.Equal(["product", "order", "quantity", "note"], Page(m, page).Sections!.SelectMany(s => s.Fields));
        }
    }

    [Fact]
    public void A_single_key_entity_and_the_list_columns_carry_no_key_flag()
    {
        var m = DefaultUi.Compute(Model());
        Assert.All(Page(m, "OrderCreate").Fields!, f => Assert.Null(f.Key));
        Assert.All(Page(m, "OrderLineList").Columns!, c => Assert.Null(c.Key));
    }

    [Fact]
    public void A_composite_child_whose_key_holds_its_owner_shows_the_other_parts_only()
    {
        var details = new ChildCollectionDef("details", "Sales.OrderDetail", Label.ForField(S, "Order", "details"));
        var order = new EntityDef(S, "Order", [Text("Order", "customer")], isAggregate: true, children: [details]);
        var owner = new FieldDef("order", FieldType.Ref, "order_id", Label.ForField(S, "OrderDetail", "order"), required: true,
            target: new ReferenceTarget("Sales.Order", Naming.Table(S, "Order"), KeyType: KeyType.Int));
        var quantity = new FieldDef("quantity", FieldType.Int, "quantity", Label.ForField(S, "OrderDetail", "quantity"), required: true);
        var detail = new EntityDef(S, "OrderDetail", [owner, Text("OrderDetail", "product"), quantity],
            owner: new OwnerDef("Sales.Order", "details"), ownerField: owner, key: KeyDef.Composite([owner, Text("OrderDetail", "product")]));
        var model = new AppModel("app", "App", [new FeatureDef(S, "Sales", [order, detail])], new DataSourceDef("main", "sqlite", "app.db"));
        var grid = Assert.Single(Page(DefaultUi.Compute(model), "OrderDetail").Children!);
        Assert.Equal(["product", "quantity"], grid.Fields.Select(f => f.Field));
    }
}
