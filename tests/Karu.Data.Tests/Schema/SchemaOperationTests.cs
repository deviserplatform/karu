using Karu.Data.Schema;
using Karu.Data.Tests.Migrations;
using Karu.Metamodel;

namespace Karu.Data.Tests.Schema;

public class SchemaOperationTests
{
    [Fact]
    public void ForNewEntity_returns_the_same_operations_as_before()
    {
        var product = SnapshotTests.Product();
        Assert.Equal(
            [new CreateTable(product), new CreateUniqueIndex("catalogue_product", "sku")],
            SchemaOperation.ForNewEntity(product));
    }

    [Fact]
    public void ForNewEntity_with_a_reference_puts_unique_then_reference_indexes_after_the_table()
    {
        var product = SnapshotTests.Product(SnapshotTests.Ref("brand", "Catalogue.Brand", "catalogue_brand"));
        Assert.Equal(
            [
                new CreateTable(product),
                new CreateUniqueIndex("catalogue_product", "sku"),
                new CreateIndex("catalogue_product", "brand_id"),
            ],
            SchemaOperation.ForNewEntity(product));
    }

    [Fact]
    public void Indexes_is_the_index_part_of_ForNewEntity()
    {
        foreach (var product in new[]
                 {
                     SnapshotTests.Product(),
                     SnapshotTests.Product(SnapshotTests.Ref("brand", "Catalogue.Brand", "catalogue_brand")),
                 })
        {
            Assert.Equal(SchemaOperation.ForNewEntity(product).Skip(1), SchemaOperation.Indexes(product));
            Assert.DoesNotContain(SchemaOperation.Indexes(product), op => op is CreateTable);
        }
    }

    [Fact]
    public void AlterTable_compares_its_lists_by_value()
    {
        var product = SnapshotTests.Product();
        var old = product.Field("warrantyMonths")!;
        AlterTable Build() => new(product, "Catalogue.Product: change warrantyMonths",
            [new AlterColumn(old, old, new Conversion(ConversionKind.Same)), new AddColumn(old, new FillNull())],
            ["ux_catalogue_product_sku"], [("ix_a", "ix_b")],
            [new CreateUniqueIndex("catalogue_product", "sku")]);
        Assert.Equal(Build(), Build());
        Assert.Equal(Build().GetHashCode(), Build().GetHashCode());
        Assert.NotEqual(Build(), Build() with { DroppedIndexes = [] });
        Assert.IsAssignableFrom<SchemaOperation>(Build());
    }

    [Fact]
    public void AlterColumn_is_a_rename_when_the_column_name_changes()
    {
        FieldDef F(string name) => new(name, FieldType.Int, Naming.Column(name), new Label(name, name));
        var same = new Conversion(ConversionKind.Same);
        Assert.True(new AlterColumn(F("warrantyMonths"), F("warrantyPeriod"), same).IsRename);
        Assert.False(new AlterColumn(F("warrantyMonths"), F("warrantyMonths"), same).IsRename);
    }

    [Fact]
    public void Fills_compare_by_value()
    {
        Assert.Equal(new FillNull(), new FillNull());
        Assert.Equal(new FillValue("A"), new FillValue("A"));
        Assert.Equal(new FillReview("value for existing rows"), new FillReview("value for existing rows"));
        Assert.NotEqual<ColumnFill>(new FillValue("A"), new FillReview("A"));
    }
}
