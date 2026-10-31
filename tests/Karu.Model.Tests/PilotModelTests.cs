using System.Runtime.CompilerServices;
using Karu.Metamodel;
using Karu.Metamodel.Ui;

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
        Assert.Equal(
            [new DataSourceDef("default", "sqlite", "data/backoffice.db"), new DataSourceDef("postgres", "postgresql", null, "KARU_POSTGRES_CONNECTION")],
            app.DataSources);

        Assert.Equal(["Catalogue.Product", "Catalogue.Brand", "Catalogue.Category"], app.Entities.Select(e => e.QualifiedName));
        var product = app.Entities.First();
        Assert.Equal("Catalogue.Product", product.QualifiedName);
        Assert.Equal("catalogue_product", product.Table);
        Assert.Equal(["id", "deletedAt", "sku", "name", "brand", "category", "price", "warrantyMonths", "status"], product.Fields.Select(f => f.Name));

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

        var status = product.Field("status")!;
        Assert.Equal((FieldType.Enum, true), (status.Type, status.Required));
        Assert.Equal(["Draft", "Active", "Discontinued"], status.EnumValues);
        Assert.Equal("catalogue.Product.status.Draft", status.EnumLabels[0].Key);
    }

    [Fact]
    public void Pilot_reference_targets()
    {
        var app = MetamodelBuilder.Build(Pilot).Model!;
        var product = app.Entities.Single(e => e.Name == "Product");
        var brand = product.Field("brand")!;
        Assert.Equal((FieldType.Ref, true, "brand_id", "Catalogue.Brand", "catalogue_brand"),
            (brand.Type, brand.Required, brand.Column, brand.Target!.QualifiedName, brand.Target.Table));
        var category = product.Field("category")!;
        Assert.Equal((FieldType.Ref, true, "Catalogue.Category"), (category.Type, category.Required, category.Target!.QualifiedName));
        var parent = app.Entities.Single(e => e.Name == "Category").Field("parent")!;
        Assert.Equal((FieldType.Ref, false, "Catalogue.Category"), (parent.Type, parent.Required, parent.Target!.QualifiedName));
        Assert.Equal("name", app.Entities.Single(e => e.Name == "Brand").DisplayField.Name);
    }

    [Fact]
    public void Pilot_queries()
    {
        var app = MetamodelBuilder.Build(Pilot).Model!;
        var feature = Assert.Single(app.Features);
        Assert.Equal("catalogue", feature.Name);
        Assert.Equal(["AllProducts", "ActiveProducts"], feature.Queries.Select(q => q.Name));
        Assert.All(feature.Queries, q => Assert.Equal("Catalogue.Product", q.From));
        string[] select = ["sku", "name", "brand.name", "category.name", "price", "status"];
        Assert.All(feature.Queries, q => Assert.Equal(select, q.Select));
        Assert.All(feature.Queries, q => Assert.Equal("name", Assert.Single(q.OrderBy).Path));
        Assert.Null(feature.Queries[0].Where);
        Assert.Equal(new CondCompare("status", CondOp.Eq, "Active"), feature.Queries[1].Where);
        Assert.Same(feature.Queries[1], app.FindQuery("catalogue", "ActiveProducts"));
    }

    // metamodel "Sample overrides built" (design D11)
    [Fact]
    public void Pilot_ui_overrides_are_built()
    {
        Assert.True(File.Exists(Path.Combine(Pilot, "features", "catalogue", "catalogue.ui.yaml")));
        var build = MetamodelBuilder.Build(Pilot);
        Assert.Empty(build.Diagnostics);

        var ui = Assert.Single(build.Ui.Features);
        Assert.Same(ui, build.Ui.For("catalogue"));
        Assert.Equal(["ProductList", "ProductDetail"], ui.Pages.Select(p => p.Name));

        var list = ui.Pages[0];
        Assert.Equal((PageTemplate.List, "Catalogue.AllProducts"), (list.Template, list.Grid!.Query));
        Assert.Equal(["sku", "name", "brand.name", "category.name", "price", "status"], list.Grid.Columns);
        Assert.Equal(["sku", "name", "brand", "category", "status"], list.Grid.UserFilters);

        var detail = ui.Pages[1];
        Assert.Equal((PageTemplate.Detail, "Catalogue.Product"), (detail.Template, detail.Form!.Entity));
        Assert.Equal(["Identity", "Pricing and warranty"], detail.Form.Sections.Select(s => s.Title));
        Assert.Equal(["sku", "name", "brand", "category"], detail.Form.Sections[0].Fields);
        Assert.Equal(["price", "warrantyMonths"], detail.Form.Sections[1].Fields);

        var group = Assert.Single(ui.Navigation!);
        Assert.Equal("Catalogue", group.Label);
        Assert.Equal(
            [new NavItemDef("catalogue", "ProductList"), new NavItemDef("catalogue", "BrandList"), new NavItemDef("catalogue", "CategoryList")],
            group.Items);
    }
}
