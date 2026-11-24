using Karu.Metamodel;
using Karu.Metamodel.Ui;
using Karu.Ui;

namespace Karu.Ui.Tests;

public sealed class RelatedGridUiTests
{
    [Theory]
    [InlineData("Customer", true)]
    [InlineData("Warehouse", false)]
    public void Detail_tables_follow_source_permissions_and_do_not_appear_on_create(string role, bool visible)
    {
        var order = new EntityDef("sales", "Order", [new FieldDef("name", FieldType.String, "name", new Label("name", "Name"))])
        { Permissions = new(["Customer", "Warehouse"], ["Customer"], [], []) };
        var payment = new EntityDef("sales", "Payment", [new FieldDef("outcome", FieldType.String, "outcome", new Label("outcome", "Outcome"))])
        { Permissions = new(["Customer"], [], [], []) };
        var query = new QueryDef("Payments", "sales", "Sales.Payment", ["id", "outcome"], null, []);
        var model = new AppModel("shop", "Shop", [new FeatureDef("sales", "Sales", [order, payment], [query])], new DataSourceDef("default", "sqlite", "shop.db"))
        { Roles = ["Customer", "Warehouse"] };
        var page = new PageDef("OrderDetail", "sales", PageTemplate.Detail, null, new FormDef("Sales.Order", []))
        { Related = [new RelatedGridDef("Payments", "Sales.Payments", "orderId", ["outcome"])] };
        var ui = new UiOverrides([new FeatureUi("sales", [page], null)]);
        var result = EffectiveUi.Compute(model, ui, new Caller("user", new HashSet<string> { role }));
        var detail = result.Pages.Single(p => p.Name == "OrderDetail");
        Assert.Equal(visible, detail.Related is not null);
        if (visible)
        {
            var block = Assert.Single(detail.Related!);
            Assert.Equal("/api/query/sales/Payments", block.DataEndpoint);
            Assert.Equal("orderId", block.Parameter);
            Assert.Equal("Payments", block.Title.Text);
            Assert.Equal("outcome", Assert.Single(block.Columns).Field);
            Assert.Null(result.Pages.Single(p => p.Name == "OrderCreate").Related);
        }
    }
}
