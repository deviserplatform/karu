namespace Karu.Metamodel.Tests;

/// <summary>add-reference-snapshot group 1: the path walk shared by row filters, the builder (snapshots) and the
/// runtime, and the snapshot metadata of a field.</summary>
public sealed class FieldPathsTests
{
    static FieldDef Text(string name, bool required = true) => new(name, FieldType.String, Naming.Column(name), new Label(name, name), required: required);

    static readonly ValueObjectDef Address = new("customers", "Address", [Text("city")]);
    static readonly EntityDef Category = new("catalogue", "Category", [Text("taxClass")]);
    static readonly EntityDef Product = new("catalogue", "Product",
    [
        Text("sku"),
        new FieldDef("category", FieldType.Ref, "category_id", new Label("category", "Category"), target: new ReferenceTarget("Catalogue.Category", Category.Table)),
        FieldDef.ForValue("origin", new Label("origin", "Origin"), Address),
    ]);
    static readonly EntityDef Line = new("sales", "Line",
    [
        new FieldDef("product", FieldType.Ref, "product_id", new Label("product", "Product"), required: true, target: new ReferenceTarget("Catalogue.Product", Product.Table)),
    ]);

    static EntityDef? Find(string name) => name switch { "Catalogue.Product" => Product, "Catalogue.Category" => Category, _ => null };

    static string? Names(string path) => FieldPaths.Steps(Find, Line, path) is { } steps ? string.Join(",", steps.Select(s => s.Name)) : null;

    [Theory]
    [InlineData("product", "product")]
    [InlineData("product.sku", "product,sku")]
    [InlineData("product.category.taxClass", "product,category,taxClass")]
    [InlineData("product.origin.city", "product,origin,city")]
    [InlineData("product.origin", "product,origin")]
    [InlineData("product.deletedAt", "product,deletedAt")]
    [InlineData("product.skew", null)]
    [InlineData("product.sku.name", null)]
    [InlineData("product.origin.city.x", null)]
    [InlineData("product.deletedAt.x", null)]
    [InlineData("product.origin.street", null)]
    public void Steps_follow_references_and_one_value_part(string path, string? expected) => Assert.Equal(expected, Names(path));

    [Fact]
    public void Field_of_is_the_last_step()
    {
        Assert.Equal("taxClass", FieldPaths.FieldOf(Find, Line, "product.category.taxClass")!.Name);
        Assert.Null(FieldPaths.FieldOf(Find, Line, "product.nothing"));
    }

    [Fact]
    public void Snapshot_target_path()
    {
        var snapshot = new SnapshotDef("product.category.taxClass", "product", Text("taxClass"));
        Assert.Equal("category.taxClass", snapshot.TargetPath);
        var field = Text("taxClass") with { Snapshot = snapshot };
        Assert.True(field.IsSnapshot);
        Assert.False(Text("x").IsSnapshot);
    }
}
