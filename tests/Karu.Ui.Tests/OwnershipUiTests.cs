using Karu.Metamodel;
using Karu.Metamodel.Ui;
using Karu.Ui;

namespace Karu.Ui.Tests;

/// <summary>add-record-ownership group 3 (record-ownership "Owner field in UI metadata", design D6): the owner field is
/// read-only on the detail page and absent from the create page, like a state field.</summary>
public class OwnershipUiTests
{
    private const string C = Pilot.C;

    private static AppModel Model()
    {
        var customer = new EntityDef(C, "Customer",
        [
            Pilot.F(C, "Customer", "owner", FieldType.String, max: 300, readOnly: true),
            Pilot.F(C, "Customer", "name", FieldType.String, req: true, max: 120),
        ])
        { Ownership = new OwnershipDef("owner", null, ["Support"]) };
        return new AppModel("shop", "Shop", [new FeatureDef(C, "Catalogue", [customer], [])], new DataSourceDef("main", "sqlite", "shop.db"));
    }

    [Fact]
    public void The_owner_field_is_read_only_on_the_detail_page_and_absent_from_the_create_page()
    {
        var metadata = EffectiveUi.Compute(Model(), new UiOverrides([]));
        var detail = Pilot.Page(metadata, "CustomerDetail");
        Assert.Equal(["owner", "name"], detail.Fields!.Select(f => f.Field));
        Assert.True(detail.Fields![0].ReadOnly);
        Assert.Null(detail.Fields![1].ReadOnly);
        var create = Pilot.Page(metadata, "CustomerCreate");
        Assert.Equal(["name"], create.Fields!.Select(f => f.Field));
        Assert.Equal(["name"], Assert.Single(create.Sections!).Fields);
    }
}
