using Karu.Metamodel;
using Karu.Model.Diagnostics;

namespace Karu.Model.Tests;

/// <summary>add-yaml-row-filters group 1, model side (design D1, spec "Row filters written in YAML"): the metamodel of a
/// YAML row filter and each KARU909 shape problem at its place. The yrf-* fixtures' expected.txt pin the full set.</summary>
public class RowFilterYamlTests
{
    const string App = ExtFixture.App;

    static EntityDef Product(string fixture)
    {
        var result = MetamodelBuilder.Build(ExtFixture.Dir(fixture));
        Assert.True(result.Model != null, string.Join("\n", result.Diagnostics));
        return result.Model!.FindEntity("Catalogue.Product")!;
    }

    [Fact]
    public void Visible_products_build_a_condition_with_staff_roles_and_no_contract()
    {
        Assert.Empty(ModelLoader.Load(ExtFixture.Dir("yrf-valid")).Diagnostics);
        var product = Product("yrf-valid");
        Assert.Null(product.RowFilter);
        var filter = Assert.IsType<RowFilterDef>(product.RowFilterWhere);
        var condition = Assert.IsType<CondCompare>(filter.Condition);
        Assert.Equal(("status", CondOp.Eq, "Active"), (condition.Path, condition.Op, condition.Value));
        Assert.Equal(["CatalogueManager", "Admin"], filter.Staff);
    }

    [Fact]
    public void Without_staff_the_list_is_empty_and_a_reference_path_is_allowed()
    {
        Assert.Empty(ModelLoader.Load(ExtFixture.Dir("yrf-valid-no-staff")).Diagnostics);
        var filter = Product("yrf-valid-no-staff").RowFilterWhere!;
        Assert.Empty(filter.Staff);
        var all = Assert.IsType<CondAll>(filter.Condition);
        Assert.Equal(["status", "brand.country"], all.Items.Cast<CondCompare>().Select(c => c.Path));
    }

    [Fact]
    public void A_contract_row_filter_has_no_YAML_filter()
    {
        var product = MetamodelBuilder.Build(ExtFixture.Dir("row-filter-valid")).Model!.FindEntity("Catalogue.Product")!;
        Assert.Equal("Catalogue.ProductsForRole", product.RowFilter);
        Assert.Null(product.RowFilterWhere);
    }

    [Fact]
    public void Unknown_staff_role_is_KARU909_at_the_role_with_a_suggestion() =>
        Diag.Exact("yrf-unknown-staff", new Want(App, 10, 15, Codes.RowFilterTarget,
            "role 'Manger' in the staff roles of the rowFilter of 'Product' is not declared in app.yaml; did you mean 'Manager'? Declared roles: Manager, Admin"));

    [Fact]
    public void Staff_in_a_model_without_roles_says_to_declare_them() =>
        Diag.Exact("yrf-staff-no-roles", new Want(App, 10, 15, Codes.RowFilterTarget,
            "role 'Manager' in the staff roles of the rowFilter of 'Product' is not declared in app.yaml; app.yaml declares no roles, so add 'roles: [Manager]' to app.yaml"));

    [Fact]
    public void A_param_in_where_is_KARU909_at_the_param_name() =>
        Diag.Exact("yrf-param", new Want(App, 9, 19, Codes.RowFilterTarget,
            "the rowFilter of Product uses { param: status } for 'status', but a row filter takes no parameters; write a value instead"));

    [Fact]
    public void An_unknown_path_in_where_is_KARU909_with_a_suggestion() =>
        Diag.Exact("yrf-bad-path", new Want(App, 9, 9, Codes.RowFilterTarget,
            "the rowFilter of Product uses 'stauts', but entity 'Product' has no field 'stauts'; did you mean 'status'?"));

    [Fact]
    public void A_value_that_does_not_fit_the_field_is_KARU909() =>
        Diag.Exact("yrf-bad-value", new Want(App, 9, 17, Codes.RowFilterTarget,
            "the rowFilter of Product compares 'status' with 'Retired', which is not one of its values: Draft, Active, Discontinued"));

    [Fact]
    public void A_child_entity_with_the_map_form_is_KARU909_at_the_key() =>
        Diag.Exact("yrf-child-entity", new Want(App, 13, 5, Codes.RowFilterTarget,
            "CustomerAddress is a child entity; its rows are reached through Customer and cannot have a rowFilter."));

    [Fact]
    public void The_map_form_is_no_contract_use_and_KARU908_still_warns_for_an_unused_contract()
    {
        using var scratch = new Diag.Scratch("yrf-valid", "catalogue", text => text + "\ncontracts:\n  ProductsForRole: { kind: rowFilter, entity: Product }\n");
        var d = Assert.Single(scratch.Load());
        Assert.Equal((Codes.UnusedContract, Severity.Warning), (d.Code, d.Severity));
        Assert.Equal("Row filter ProductsForRole is not named by any entity's rowFilter.", d.Message);
    }

    [Theory]
    [InlineData("rowFilter:\n      where:\n        status: Active\n      staff: [CatalogueManager, Admin]", "rowFilter:\n      where:\n        status: Active\n      extra: 1")]
    [InlineData("rowFilter:\n      where:\n        status: Active\n      staff: [CatalogueManager, Admin]", "rowFilter:\n      staff: [Admin]")]
    [InlineData("rowFilter:\n      where:\n        status: Active\n      staff: [CatalogueManager, Admin]", "rowFilter:\n      where:\n        status: Active\n      staff: Admin")]
    public void Schema_refuses_a_map_without_where_with_unknown_keys_or_a_staff_that_is_no_list(string valid, string broken)
    {
        using var scratch = new Diag.Scratch("yrf-valid", "catalogue", text => text.Replace(valid, broken));
        Assert.Contains(scratch.Load(), d => d.Severity == Severity.Error);
    }

    [Fact]
    public void The_string_form_keeps_its_schema_messages()
    {
        using var scratch = new Diag.Scratch("row-filter-valid", "catalogue", text => text.Replace("rowFilter: ProductsForRole", "rowFilter: productsForRole"));
        var d = Assert.Single(scratch.Load());
        Assert.Contains("rowFilter", d.Message);
        Assert.DoesNotContain("exactly one allowed form", d.Message);
    }
}
