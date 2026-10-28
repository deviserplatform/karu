using Karu.Metamodel;

namespace Karu.Metamodel.Tests;

public class MetamodelTests
{
    private static FieldDef Warranty() =>
        new("warrantyMonths", FieldType.Int, Naming.Column("warrantyMonths"), Label.ForField("catalogue", "Product", "warrantyMonths"));

    [Fact]
    public void IdIsFirstAndReadOnly()
    {
        var e = new EntityDef("catalogue", "Product", [Warranty()]);
        Assert.Equal("id", e.Fields[0].Name);
        Assert.Equal(FieldType.Id, e.Fields[0].Type);
        Assert.True(e.Fields[0].ReadOnly);
        Assert.Equal("warrantyMonths", e.Fields[1].Name);
        Assert.Equal("Catalogue.Product", e.QualifiedName);
        Assert.Equal("catalogue_product", e.Table);
    }

    [Fact]
    public void FieldDefaults()
    {
        var f = Warranty();
        Assert.False(f.Required);
        Assert.False(f.Unique);
        Assert.Equal(15, f.Precision);
        Assert.Equal(2, f.Scale);
        Assert.Equal("warranty_months", f.Column);
    }

    [Fact]
    public void UnsafeTableNameThrows() =>
        Assert.Throws<ArgumentException>(() => new EntityDef("catalogue", "Prod\"uct; drop", [Warranty()]));

    [Fact]
    public void UnsafeColumnNameThrows() =>
        Assert.Throws<ArgumentException>(() => new FieldDef("x", FieldType.Int, "x; drop table", new Label("a", "A")));

    [Fact]
    public void ReservedTablePrefixThrows()
    {
        var ex = Assert.Throws<ArgumentException>(() => new EntityDef("karu", "Migrations", []));
        Assert.Contains("karu_", ex.Message);
    }

    [Fact]
    public void DeclaringIdThrows() =>
        Assert.Throws<ArgumentException>(() => new EntityDef("catalogue", "Product",
            [new FieldDef("id", FieldType.Int, "id", new Label("k", "Id"))]));

    [Fact]
    public void LabelKeys()
    {
        Assert.Equal(new Label("catalogue.Product.warrantyMonths", "Warranty months"), Warranty().Label);
        Assert.Equal(new Label("catalogue.Product", "Product"), Label.ForEntity("catalogue", "Product"));
        Assert.Equal(new Label("catalogue.Product.category.Televisions", "Televisions"),
            Label.ForEnumValue("catalogue", "Product", "category", "Televisions"));
    }

    [Fact]
    public void AppModelFindsEntity()
    {
        var e = new EntityDef("catalogue", "Product", [Warranty()]);
        var app = new AppModel("backoffice", "Back office", [new FeatureDef("catalogue", "Catalogue", [e])],
            new DataSourceDef("default", "sqlite", "data/backoffice.db"));
        Assert.Same(e, app.FindEntity("Catalogue.Product"));
    }
}
