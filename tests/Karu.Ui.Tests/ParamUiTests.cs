using System.Text.Json.Nodes;
using Karu.Metamodel;
using Karu.Metamodel.Ui;

namespace Karu.Ui.Tests;

/// <summary>Parameters in list metadata (add-sql-queries group 9, ui-metadata "Parameters in list metadata"), on
/// code-built models.</summary>
public class ParamUiTests
{
    static UiMetadata For(params string[] roles) => EffectiveUi.Compute(ReportModel.Model(), ReportModel.Ui(), Pilot.Caller(roles));

    [Fact]
    public void Product_list_parameter()
    {
        var page = Pilot.JsonPage(For("Manager"), "ProductList");
        var param = Assert.Single(page["params"]!.AsArray());
        Assert.Equal("""{"field":"maxPrice","label":{"key":"catalogue.queries.AllProducts.params.maxPrice","text":"Max price"},"type":"decimal"}""",
            param!.ToJsonString());
        Assert.False(param.AsObject().ContainsKey("required"));
        Assert.False(param.AsObject().ContainsKey("scale"));
    }

    [Fact]
    public void Reference_parameter_lookup_needs_read_on_the_target()
    {
        // Manager and Sales read Brand; Warehouse reads Product but not Brand.
        var manager = Assert.Single(Pilot.JsonPage(For("Manager"), "ProductsOfBrandList")["params"]!.AsArray());
        Assert.Equal("""{"field":"brand","label":{"key":"catalogue.queries.ProductsOfBrand.params.brand","text":"Brand"},"type":"ref","required":true,"lookup":"/api/lookup/catalogue/Brand","targetLabel":{"key":"catalogue.Brand","text":"Brand"}}""",
            manager!.ToJsonString());

        var warehouse = Assert.Single(Pilot.JsonPage(For("Warehouse"), "ProductsOfBrandList")["params"]!.AsArray());
        Assert.Equal("""{"field":"brand","label":{"key":"catalogue.queries.ProductsOfBrand.params.brand","text":"Brand"},"type":"ref","required":true,"targetLabel":{"key":"catalogue.Brand","text":"Brand"}}""",
            warehouse!.ToJsonString());
        Assert.Equal("/api/lookup/catalogue/Brand", Assert.Single(Pilot.Page(For("Sales"), "ProductsOfBrandList").Params!).Lookup);
    }

    [Fact]
    public void Reference_parameter_carries_the_target_label_not_its_own()
    {
        // A parameter labelled Supplier that points to Brand: the invalid-id message names the target (D9), as the server does.
        var model = ReportModel.Model();
        var feature = model.Features.Single();
        var ofBrand = feature.Queries[1];
        var supplier = new FieldDef("brand", FieldType.Ref, "brand_id", new Label("catalogue.queries.ProductsOfBrand.params.brand", "Supplier"),
            target: ofBrand.Params[0].Field.Target);
        ofBrand = ofBrand with { Params = [new QueryParamDef("brand", supplier, true)] };
        model = model with { Features = [feature with { Queries = [feature.Queries[0], ofBrand] }] };
        foreach (var role in new[] { "Manager", "Warehouse" }) // Warehouse has no lookup, and still gets the label
        {
            var page = Pilot.JsonPage(EffectiveUi.Compute(model, ReportModel.Ui(), Pilot.Caller(role)), "ProductsOfBrandList");
            var param = Assert.Single(page["params"]!.AsArray())!.AsObject();
            Assert.Equal("Supplier", param["label"]!["text"]!.GetValue<string>());
            Assert.Equal("""{"key":"catalogue.Brand","text":"Brand"}""", param["targetLabel"]!.ToJsonString());
        }
    }

    [Fact]
    public void Only_reference_parameters_have_a_target_label()
    {
        var scalar = Assert.Single(Pilot.Page(For("Manager"), "ProductList").Params!);
        Assert.Null(scalar.TargetLabel);
        var report = Assert.Single(Pilot.Page(For("Manager"), "BrandSummaryReport").Params!);
        Assert.Null(report.TargetLabel);
        Assert.False(Pilot.JsonPage(For("Manager"), "ProductList")["params"]!.AsArray()[0]!.AsObject().ContainsKey("targetLabel"));
    }

    [Fact]
    public void Parameters_keep_declaration_order()
    {
        var model = ReportModel.Model();
        var feature = model.Features.Single();
        var all = feature.Queries[0];
        var two = all with { Params = [.. all.Params, new QueryParamDef("flag", new FieldDef("flag", FieldType.Bool, "flag", new Label("catalogue.queries.AllProducts.params.flag", "Flag")), true)] };
        model = model with { Features = [feature with { Queries = [two, feature.Queries[1]] }] };
        var page = Pilot.Page(EffectiveUi.Compute(model, ReportModel.Ui(), Pilot.Caller("Manager")), "ProductList");
        Assert.Equal(["maxPrice", "flag"], page.Params!.Select(p => p.Field));
        Assert.Equal([(bool?)null, true], page.Params!.Select(p => p.Required));
    }

    [Fact]
    public void No_parameters_means_no_params_key()
    {
        var m = EffectiveUi.Compute(Pilot.Model(), Pilot.Ui(), Pilot.Caller("Manager"));
        foreach (var name in new[] { "ProductList", "ProductDetail", "BrandList", "BrandDetail" })
        {
            Assert.Null(Pilot.Page(m, name).Params);
            Assert.False(Pilot.JsonPage(m, name).ContainsKey("params"));
        }
        var withParams = For("Manager");
        Assert.False(Pilot.JsonPage(withParams, "BrandList").ContainsKey("params"));
        Assert.False(Pilot.JsonPage(withParams, "ProductDetail").ContainsKey("params"));
        Assert.DoesNotContain("\"maxRows\"", m.ToJson());
        Assert.DoesNotContain("\"params\"", m.ToJson());
    }

    [Fact]
    public void A_list_page_keeps_its_other_keys_when_it_has_parameters()
    {
        var plain = Pilot.JsonPage(EffectiveUi.Compute(Pilot.Model(), Pilot.Ui(), Pilot.Caller("Manager")), "ProductList");
        var withParams = Pilot.JsonPage(For("Manager"), "ProductList");
        withParams.Remove("params");
        Assert.Equal(plain.ToJsonString(), withParams.ToJsonString());
    }
}
