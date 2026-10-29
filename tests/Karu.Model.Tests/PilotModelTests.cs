using System.Runtime.CompilerServices;
using Karu.Metamodel;

namespace Karu.Model.Tests;

public class PilotModelTests
{
    static string Here([CallerFilePath] string p = "") => Path.GetDirectoryName(p)!;
    static readonly string Pilot = Path.GetFullPath(Path.Combine(Here(), "..", "..", "samples", "backoffice"));

    [Fact]
    public void Pilot_model_loads_with_no_diagnostics()
    {
        Assert.Empty(ModelLoader.Load(Pilot).Diagnostics);
    }

    [Fact]
    public void Pilot_metamodel_has_Catalogue_Product_as_specified()
    {
        var result = MetamodelBuilder.Build(Pilot);
        Assert.Empty(result.Diagnostics);
        var app = result.Model!;
        Assert.Equal("backoffice", app.Name);
        Assert.Equal("Back office", app.Label);
        Assert.Equal(new DataSourceDef("default", "sqlite", "data/backoffice.db"), app.DataSource);

        var product = Assert.Single(app.Entities);
        Assert.Equal("Catalogue.Product", product.QualifiedName);
        Assert.Equal("catalogue_product", product.Table);
        Assert.Equal(["id", "deletedAt", "sku", "name", "brand", "category", "price", "warrantyMonths"], product.Fields.Select(f => f.Name));

        var id = product.Fields[0];
        Assert.Equal(FieldType.Id, id.Type);
        Assert.True(id.ReadOnly);

        // soft-delete "Product fields": deletedAt second, datetime, not required, read-only, column deleted_at
        var deletedAt = product.Fields[1];
        Assert.Equal(("deletedAt", FieldType.DateTime, false, true, "deleted_at"),
            (deletedAt.Name, deletedAt.Type, deletedAt.Required, deletedAt.ReadOnly, deletedAt.Column));
        Assert.Same(product.DeletedAt, deletedAt);

        var price = product.Field("price")!;
        Assert.Equal((FieldType.Decimal, 12, 2, 0m), (price.Type, price.Precision, price.Scale, price.Min));
        var warranty = product.Field("warrantyMonths")!;
        Assert.Equal("warranty_months", warranty.Column);
        Assert.Equal(new Label("catalogue.Product.warrantyMonths", "Warranty months"), warranty.Label);
        Assert.Equal(120m, warranty.Max);

        var category = product.Field("category")!;
        Assert.Equal(["Phones", "Laptops", "Tablets", "Televisions", "Audio", "Accessories"], category.EnumValues);
        Assert.Equal("catalogue.Product.category.Phones", category.EnumLabels[0].Key);
    }
}
