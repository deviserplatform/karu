using Karu.Data.Migrations;
using Karu.Data.Schema;
using Karu.Metamodel;

namespace Karu.Data.Tests.Migrations;

public class SnapshotDiffTests
{
    private static FieldDef F(string name, FieldType type = FieldType.String) =>
        new(name, type, Naming.Column(name), Label.ForField("catalogue", "Product", name), required: true);

    [Fact]
    public void Empty_to_product_creates_table_and_unique_indexes()
    {
        var product = SnapshotTests.Product();
        var r = SnapshotDiff.Compare(ModelSnapshot.Empty, ModelSnapshot.From([product]));
        Assert.Empty(r.Unsupported);
        Assert.Equal(["Catalogue.Product"], r.NewEntities);
        Assert.Equal(SchemaOperation.ForNewEntity(product), r.Operations);
    }

    [Fact]
    public void No_change_is_empty()
    {
        var s = ModelSnapshot.From([SnapshotTests.Product()]);
        var r = SnapshotDiff.Compare(ModelSnapshot.Parse(s.ToJson()), s);
        Assert.False(r.HasChanges);
    }

    [Fact]
    public void Field_added_is_unsupported_and_named()
    {
        var old = ModelSnapshot.From([SnapshotTests.Product()]);
        var r = SnapshotDiff.Compare(old, ModelSnapshot.From([SnapshotTests.Product(F("ean"))]));
        Assert.Contains(r.Unsupported, u => u.StartsWith("Catalogue.Product.ean"));
        Assert.Empty(r.Operations);
    }

    [Fact]
    public void Field_removed_changed_and_entity_removed_are_unsupported()
    {
        var old = ModelSnapshot.From([SnapshotTests.Product(F("ean"))]);
        var removed = SnapshotDiff.Compare(old, ModelSnapshot.From([SnapshotTests.Product()]));
        Assert.Contains(removed.Unsupported, u => u.StartsWith("Catalogue.Product.ean"));

        var changed = SnapshotDiff.Compare(old, ModelSnapshot.From([SnapshotTests.Product(F("ean", FieldType.Int))]));
        Assert.Contains(changed.Unsupported, u => u.StartsWith("Catalogue.Product.ean"));

        var gone = SnapshotDiff.Compare(old, ModelSnapshot.Empty);
        Assert.Contains(gone.Unsupported, u => u.StartsWith("Catalogue.Product"));
    }
}
