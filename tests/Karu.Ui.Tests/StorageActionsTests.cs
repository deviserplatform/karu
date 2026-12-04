using Karu.Metamodel;
using Karu.Metamodel.Ui;
using Karu.Ui;

namespace Karu.Ui.Tests;

/// <summary>Add-storage-mapping 8.2 (ui-metadata "Employee pages", "No create page for a read-only entity", "Customer
/// pages"): the actions and pages of mapped entities with a code-built model of read-only Employee, delete-disabled
/// Customer and soft-deletable Product, for an unrestricted caller.</summary>
public class StorageActionsTests
{
    private static EntityDef Mapped(string name, string table, EntityStorage storage) =>
        new("sales", name, [new FieldDef("name", FieldType.String, "name_col", new Label($"sales.{name}.name", "Name"), required: true, max: 40)],
            storage: storage, table: table, id: FieldDef.ForMappedId(table + "_id"));

    private static EntityStorage Storage(bool readOnly = false, DeleteMode delete = DeleteMode.Soft, SoftDeleteDef? soft = null) =>
        new(StorageMode.Mapped, null, KeyGeneration.Identity, null, soft ?? SoftDeleteDef.None, delete, readOnly, [], null);

    private static UiMetadata Compute() => EffectiveUi.Compute(
        new AppModel("legacy", "Legacy", [new FeatureDef("sales", "Sales",
        [
            Mapped("Customer", "Customers", Storage(delete: DeleteMode.Disabled)),
            Mapped("Employee", "employees", Storage(readOnly: true, delete: DeleteMode.Disabled)),
            Mapped("Product", "products", Storage(delete: DeleteMode.Soft, soft: new SoftDeleteDef(SoftDeleteKind.Flag, "is_deleted", null))),
        ])], new DataSourceDef("default", "sqlite", "unused.db")), UiOverrides.Empty);

    private static UiPage Page(UiMetadata m, string name) => m.Pages.Single(p => p.Name == name);

    private static string[] Names(UiPage page) => [.. page.RecordActions?.Select(a => a.Name) ?? []];

    [Fact]
    public void Employee_pages()
    {
        var m = Compute();
        Assert.Null(Page(m, "EmployeeList").Actions);
        Assert.Empty(Names(Page(m, "EmployeeList")));
        Assert.Empty(Names(Page(m, "EmployeeDetail")));
        Assert.Null(Page(m, "EmployeeDetail").Actions);
    }

    [Fact]
    public void No_create_page_for_a_read_only_entity()
    {
        var m = Compute();
        Assert.DoesNotContain(m.Pages, p => p.Name == "EmployeeCreate");
        Assert.Contains(m.Pages, p => p.Name == "EmployeeList");
        Assert.Contains(m.Pages, p => p.Name == "EmployeeDetail");
        Assert.Contains(m.Pages, p => p.Name == "CustomerCreate");
        Assert.Contains(m.Pages, p => p.Name == "ProductCreate");
    }

    [Fact]
    public void Customer_pages()
    {
        var m = Compute();
        Assert.Equal(["update"], Names(Page(m, "CustomerDetail")));
        Assert.Equal(["update"], Names(Page(m, "CustomerList")));
        Assert.Equal("create", Assert.Single(Page(m, "CustomerList").Actions!).Name);
    }

    [Fact]
    public void A_soft_deletable_mapped_product_keeps_update_and_delete()
    {
        var m = Compute();
        Assert.Equal(["update", "delete"], Names(Page(m, "ProductDetail")));
        Assert.Equal("create", Assert.Single(Page(m, "ProductList").Actions!).Name);
    }
}
