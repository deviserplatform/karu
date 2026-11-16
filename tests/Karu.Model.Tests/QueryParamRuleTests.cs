using Karu.Model.Diagnostics;

namespace Karu.Model.Tests;

/// <summary>Parameter declarations and their use in <c>where</c> (add-sql-queries group 3, design D6, KARU325 and the\n/// KARU323 refusals elsewhere). Each query-param-* fixture holds one failing case; its expected.txt pins the full set\n/// (ModelLoaderTests), these tests pin the wording and the position.</summary>
public class QueryParamRuleTests
{
    const string App = JobFixtures.Catalogue;

    static Diagnostic One(string fixture, string token, string code = Codes.QueryParam, int occurrence = 1) =>
        JobFixtures.Single(fixture, code, App, token, occurrence);

    [Fact]
    public void Valid_parameters_load_with_no_diagnostics() => Assert.Empty(JobFixtures.Load("query-param-valid"));

    [Fact]
    public void Undeclared_parameter_suggests_the_declared_one() =>
        Assert.Equal("query 'Q' declares no parameter 'maxPrise'; did you mean 'maxPrice'?", One("query-param-undeclared", "maxPrise").Message);

    [Fact]
    public void Undeclared_parameter_without_params_says_to_declare_it() =>
        Assert.Equal("query 'CheapProducts' declares no parameter 'minPrice'; declare it under params",
            One("query-param-value", "minPrice }").Message);

    [Fact]
    public void Parameter_cannot_be_the_list_of_in()
    {
        var d = One("query-param-in-list", "param: minPrice");
        Assert.Equal("query 'Q' compares 'price' with { param: minPrice } as the list of 'in', but a parameter holds one value, so it cannot be the list of 'in'; use eq", d.Message);
    }

    [Fact]
    public void Parameter_of_the_wrong_type_names_both_types() =>
        Assert.Equal("query 'Q' compares 'price' with the parameter 'since', but 'price' is of type decimal and the parameter 'since' is of type date",
            One("query-param-wrong-type", "since }").Message);

    [Fact]
    public void Enum_field_takes_no_parameter_and_the_message_names_the_alternatives() =>
        Assert.Equal("query 'Q' compares the enum field 'status' with the parameter 'state', but enum fields take no parameter yet; use a view or a user filter",
            One("query-param-enum-field", "state }").Message);

    [Fact]
    public void Reference_parameter_on_another_entity_names_both_targets() =>
        Assert.Equal("query 'Q' compares 'brand' with the parameter 'brand', but 'brand' refers to Catalogue.Brand and the parameter 'brand' to Catalogue.Category",
            One("query-param-ref-other-entity", "brand }").Message);

    [Fact]
    public void Both_type_and_ref_is_reported_at_the_parameter() =>
        Assert.Equal("query 'Q' declares parameter 'brand' with both type and ref; a parameter declares either type or ref",
            One("query-param-both", "brand: { type").Message);

    [Fact]
    public void Neither_type_nor_ref_is_reported_at_the_parameter() =>
        Assert.Equal("query 'Q' declares parameter 'brand' with neither type nor ref; a parameter declares either type or ref",
            One("query-param-neither", "brand: { required").Message);

    [Fact]
    public void Unused_parameter_is_reported_at_its_key() =>
        Assert.Equal("query 'Q' declares the parameter 'maxPrice' but does not use it; use it in where as { param: maxPrice } or remove it",
            One("query-param-unused", "maxPrice: {").Message);

    [Fact]
    public void Unknown_ref_has_did_you_mean() =>
        Assert.Equal("query 'Q' parameter 'brand' refers to 'Brnd', but no entity 'Brnd' exists in feature 'Catalogue'; did you mean 'Brand'?",
            One("query-param-ref-unknown", "Brnd").Message);

    [Fact]
    public void Contains_with_an_int_parameter_is_refused() =>
        Assert.Equal("query 'Q' compares 'name' with the parameter 'text', but 'name' is of type string and the parameter 'text' is of type int",
            One("query-param-contains-int", "text }").Message);

    [Fact]
    public void Lt_with_a_bool_parameter_is_refused() =>
        Assert.Equal("query 'Q': 'lt' does not apply to bool fields such as 'active'; use eq, ne or in",
            One("query-param-lt-bool", "lt", Codes.ConditionValue).Message);

    [Fact]
    public void A_sql_querys_params_get_the_same_declaration_checks()
    {
        var d = JobFixtures.Load("query-param-sql-declarations");
        Assert.Equal([Codes.QueryParam, Codes.QueryParam], d.Select(x => x.Code));
        Assert.Equal("query 'BrandSummary' declares parameter 'brand' with both type and ref; a parameter declares either type or ref", d[0].Message);
        Assert.Equal((App, JobFixtures.At("query-param-sql-declarations", App, "brand: { type")), (d[0].File, (d[0].Line, d[0].Col)));
        Assert.Contains("did you mean 'Brand'?", d[1].Message);
        Assert.Equal(JobFixtures.At("query-param-sql-declarations", App, "Brnd"), (d[1].Line, d[1].Col));
    }

    [Fact]
    public void A_sql_query_is_not_checked_for_unused_parameters_here()
    {
        // BrandSummary declares minPrice, brand and owner but has no where: its use is in the .sql files (group 4).
        Assert.DoesNotContain(JobFixtures.Load("query-param-sql-declarations"), d => d.Message.Contains("does not use it"));
        Assert.DoesNotContain(JobFixtures.Load("query-param-job-sql"), d => d.Code == Codes.QueryParam);
    }

    [Fact]
    public void Approval_conditions_take_no_parameters()
    {
        using var m = new ApprovalFixture().Edit("rule: any", "rule: any\n        when: { field: price, op: eq, value: { param: threshold } }");
        var d = Assert.Single(m.Load().Diagnostics, x => x.Code == Codes.QueryParamNotSupported);
        Assert.Equal("approval 'ProductApproval' uses { param: threshold } for 'price', but approval conditions take no parameters", d.Message);
    }
}
