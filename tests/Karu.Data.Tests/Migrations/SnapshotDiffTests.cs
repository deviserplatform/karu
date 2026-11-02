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
    public void Field_added_is_an_alter_of_the_entity()
    {
        var old = ModelSnapshot.Parse(ModelSnapshot.From([SnapshotTests.Product()]).ToJson());
        var product = SnapshotTests.Product(F("ean"));
        var r = SnapshotDiff.Compare(old, ModelSnapshot.From([product]));
        Assert.Empty(r.Unsupported);
        Assert.Empty(r.NewEntities);
        Assert.Equal(["Catalogue.Product"], r.AlteredEntities);
        var alter = Assert.IsType<AlterTable>(Assert.Single(r.Operations));
        Assert.Same(product, alter.Entity);
        var add = Assert.IsType<AddColumn>(Assert.Single(alter.Columns));
        Assert.Equal("ean", add.Field.Name);
        Assert.Equal(new FillReview(Conversions.ValueForExistingRows), add.Fill);
        Assert.Equal(["Catalogue.Product.ean: value for existing rows"], r.Review);
    }

    [Fact]
    public void Field_removed_and_changed_are_alters_and_entity_removed_is_unsupported()
    {
        var old = ModelSnapshot.Parse(ModelSnapshot.From([SnapshotTests.Product(F("ean"))]).ToJson());
        var removed = SnapshotDiff.Compare(old, ModelSnapshot.From([SnapshotTests.Product()]));
        Assert.Empty(removed.Unsupported);
        var drop = Assert.IsType<DropColumn>(Assert.Single(Assert.IsType<AlterTable>(Assert.Single(removed.Operations)).Columns));
        Assert.Equal("ean", drop.Old.Name);
        Assert.Equal(["Catalogue.Product.ean: dropped; its data is lost"], removed.Warnings);

        var changed = SnapshotDiff.Compare(old, ModelSnapshot.From([SnapshotTests.Product(F("ean", FieldType.Int))]));
        Assert.Empty(changed.Unsupported);
        var alter = Assert.IsType<AlterColumn>(Assert.Single(Assert.IsType<AlterTable>(Assert.Single(changed.Operations)).Columns));
        Assert.Equal(new Conversion(ConversionKind.Review, "string to int"), alter.Conversion);
        Assert.Equal(["Catalogue.Product.ean: string to int"], changed.Review);

        var gone = SnapshotDiff.Compare(old, ModelSnapshot.Empty);
        Assert.Equal(["Catalogue.Product: entity removed"], gone.Unsupported);
        Assert.Empty(gone.Operations);
    }

    private static FieldDef Ref(string name, string entity, bool required = true) =>
        new(name, FieldType.Ref, Naming.ReferenceColumn(name), Label.ForField("catalogue", "X", name), required,
            target: new ReferenceTarget($"Catalogue.{entity}", Naming.Table("catalogue", entity)));

    private static EntityDef E(string name, params FieldDef[] fields) => new("catalogue", name, fields);

    private static EntityDef Brand() => E("Brand", F("name"));
    private static EntityDef Category() => E("Category", F("name"), Ref("parent", "Category", required: false));
    private static EntityDef CatalogueProduct() =>
        E("Product", F("sku"), Ref("brand", "Brand"), Ref("category", "Category"));

    private static IEnumerable<string> CreatedTables(SnapshotDiffResult r) =>
        r.Operations.OfType<CreateTable>().Select(c => c.Entity.Table);

    [Fact]
    public void Catalogue_tables_are_created_in_reference_order()
    {
        var r = SnapshotDiff.Compare(ModelSnapshot.Empty, ModelSnapshot.From([CatalogueProduct(), Brand(), Category()]));
        Assert.Empty(r.Unsupported);
        Assert.Equal(["catalogue_brand", "catalogue_category", "catalogue_product"], CreatedTables(r));
        Assert.Equal(["Catalogue.Brand", "Catalogue.Category", "Catalogue.Product"], r.NewEntities);
        Assert.Equal("create_brand_and_category_and_product", ScriptWriter.DefaultName(r.NewEntities));
    }

    [Fact]
    public void Independent_tables_keep_declaration_order_and_self_reference_is_allowed()
    {
        var r = SnapshotDiff.Compare(ModelSnapshot.Empty, ModelSnapshot.From([Category(), Brand()]));
        Assert.Empty(r.Unsupported);
        Assert.Equal(["catalogue_category", "catalogue_brand"], CreatedTables(r));
    }

    [Fact]
    public void Reference_to_an_existing_table_adds_no_ordering_edge()
    {
        var old = ModelSnapshot.From([Brand()]);
        var r = SnapshotDiff.Compare(old, ModelSnapshot.From([Brand(), E("Shelf", Ref("brand", "Brand")), E("Aisle", F("name"))]));
        Assert.Empty(r.Unsupported);
        Assert.Equal(["catalogue_shelf", "catalogue_aisle"], CreatedTables(r));
    }

    [Fact]
    public void Reference_cycle_between_new_tables_is_unsupported()
    {
        var a = E("A", Ref("b", "B"));
        var b = E("B", Ref("a", "A"));
        var r = SnapshotDiff.Compare(ModelSnapshot.Empty, ModelSnapshot.From([a, b, Brand()]));
        Assert.Equal(["Catalogue.A, Catalogue.B: reference cycle"], r.Unsupported);

        // Plan refuses before it touches the provider or the folder, so neither is needed here.
        var plan = ScriptWriter.Plan(null!, "unused", ModelSnapshot.Empty, ModelSnapshot.From([a, b]));
        Assert.Null(plan.Script);
        Assert.Contains(plan.Unsupported, u => u.Contains("Catalogue.A") && u.Contains("Catalogue.B") && u.Contains("reference cycle"));
    }

    [Fact]
    public void Enum_changed_to_reference_is_a_review_alter_after_the_new_table()
    {
        var enumCategory = new FieldDef("category", FieldType.Enum, "category", Label.ForField("catalogue", "Product", "category"),
            required: true, enumValues: ["Audio", "Phones"]);
        var old = ModelSnapshot.From([E("Product", F("sku"), enumCategory)]);
        var r = SnapshotDiff.Compare(ModelSnapshot.Parse(old.ToJson()), ModelSnapshot.From([E("Product", F("sku"), Ref("category", "Category")), Category()]));
        Assert.Empty(r.Unsupported);
        Assert.Equal(["catalogue_category"], CreatedTables(r));
        var alter = Assert.IsType<AlterTable>(r.Operations[^1]);
        var change = Assert.IsType<AlterColumn>(Assert.Single(alter.Columns));
        Assert.Equal(("category", "category_id"), (change.Old.Column, change.Field.Column));
        Assert.Equal(ConversionKind.Review, change.Conversion.Kind);
        Assert.Equal(["Catalogue.Product.category: enum to ref"], r.Review);
        Assert.Equal("Catalogue.Product: change category (enum to ref)", alter.Summary);
    }

    [Fact]
    public void New_entity_operations_are_table_then_unique_then_reference_indexes()
    {
        var product = E("Product",
            new FieldDef("sku", FieldType.String, "sku", Label.ForField("catalogue", "Product", "sku"), required: true, unique: true),
            Ref("brand", "Brand"));
        Assert.Equal(
        [
            new CreateTable(product),
            new CreateUniqueIndex("catalogue_product", "sku"),
            new CreateIndex("catalogue_product", "brand_id"),
        ], SchemaOperation.ForNewEntity(product));
    }
}
