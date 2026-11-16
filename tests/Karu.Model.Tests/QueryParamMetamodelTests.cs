using Karu.Metamodel;

namespace Karu.Model.Tests;

/// <summary>The built metamodel of parameters (add-sql-queries group 3, design D6): <c>QueryDef.Params</c> and\n/// <see cref="ParamRef"/> values in <c>where</c>, built from the query-param-valid fixture.</summary>
public class QueryParamMetamodelTests
{
    static AppModel Model()
    {
        var result = MetamodelBuilder.Build(JobFixtures.Dir("query-param-valid"));
        Assert.Empty(result.Diagnostics);
        return result.Model!;
    }

    [Fact]
    public void Reference_parameter_is_a_synthetic_ref_field_with_the_target()
    {
        var query = Model().FindQuery("catalogue", "ProductsOfBrand")!;
        var p = Assert.Single(query.Params);
        Assert.Equal("brand", p.Name);
        Assert.True(p.Required);
        Assert.Equal(FieldType.Ref, p.Field.Type);
        Assert.Equal(new ReferenceTarget("Catalogue.Brand", "catalogue_brand"), p.Field.Target);
        Assert.Equal("brand_id", p.Field.Column);
        Assert.Equal(new Label("catalogue.queries.ProductsOfBrand.params.brand", "Brand"), p.Field.Label);
        Assert.Same(p, query.FindParam("brand"));
        Assert.Null(query.FindParam("nope"));
        Assert.Equal(new CondCompare("brand", CondOp.Eq, new ParamRef("brand")), query.Where);
    }

    [Fact]
    public void Parameters_keep_declaration_order_types_and_optionality()
    {
        var query = Model().FindQuery("catalogue", "AllProducts")!;
        Assert.Equal(["maxPrice", "text", "minStock", "since", "onlyActive", "productId"], query.Params.Select(p => p.Name));
        Assert.Equal([FieldType.Decimal, FieldType.String, FieldType.Int, FieldType.Date, FieldType.Bool, FieldType.Int],
            query.Params.Select(p => p.Field.Type));
        Assert.All(query.Params, p => Assert.False(p.Required));
        var max = query.FindParam("maxPrice")!;
        Assert.Equal(new Label("catalogue.queries.AllProducts.params.maxPrice", "Max price"), max.Field.Label);
        Assert.Equal("max_price", max.Field.Column);
        Assert.Null(max.Field.Target);
    }

    [Fact]
    public void Where_holds_parameter_references_not_literals()
    {
        var all = Assert.IsType<CondAll>(Model().FindQuery("catalogue", "AllProducts")!.Where);
        Assert.Equal(
        [
            new CondCompare("price", CondOp.Le, new ParamRef("maxPrice")),
            new CondCompare("brand.name", CondOp.Contains, new ParamRef("text")),
            new CondCompare("stock", CondOp.Ge, new ParamRef("minStock")),
            new CondCompare("releasedOn", CondOp.Ge, new ParamRef("since")),
            new CondCompare("active", CondOp.Eq, new ParamRef("onlyActive")),
            new CondCompare("id", CondOp.Eq, new ParamRef("productId")),
        ], all.Items);
    }

    [Fact]
    public void A_query_without_params_has_none()
    {
        var plain = Model().FindQuery("catalogue", "PlainProducts")!;
        Assert.Empty(plain.Params);
        Assert.Null(plain.Where);
    }

    [Fact]
    public void A_model_with_a_parameter_error_is_not_built()
    {
        var result = MetamodelBuilder.Build(JobFixtures.Dir("query-param-undeclared"));
        Assert.Null(result.Model);
        Assert.Single(result.Diagnostics);
    }
}
