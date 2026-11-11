using Karu.Metamodel;
using Karu.Model.Diagnostics;

namespace Karu.Model.Tests;

/// <summary>Task 4.2, entity side: <c>rowFilter</c> names a rowFilter contract for that entity of its own feature
/// (KARU909, design D4). The rf-* fixtures copy row-filter-valid with one change each; their expected.txt pins the full set.</summary>
public class RowFilterRuleTests
{
    const string App = ExtFixture.App;
    const string Prefix = "rowFilter must name a rowFilter contract for Product in this feature; ";

    [Fact]
    public void Valid_row_filter_fixtures_load_with_no_diagnostics()
    {
        Assert.Empty(ModelLoader.Load(ExtFixture.Dir("row-filter-valid")).Diagnostics);
        Assert.Empty(ModelLoader.Load(ExtFixture.Dir("rf-valid-qualified-entity")).Diagnostics);
    }

    [Fact]
    public void Wrong_kind_is_KARU909_at_the_name() =>
        Diag.Exact("rf-wrong-kind", new Want(App, 6, 16, Codes.RowFilterTarget, Prefix + "'PremiumNeedsWarranty' is a rule."));

    [Fact]
    public void Unknown_contract_is_KARU909_with_did_you_mean_and_the_unused_filter_warns() =>
        Diag.Exact("rf-unknown-contract",
            new Want(App, 6, 16, Codes.RowFilterTarget, Prefix + "'ProductsForRol' names no contract (did you mean 'ProductsForRole'?)."),
            new Want(App, 8, 3, Codes.UnusedContract, "Row filter ProductsForRole is not named by any entity's rowFilter.", Severity.Warning));

    [Fact]
    public void Unknown_contract_without_a_close_name_has_no_hint() =>
        Diag.Exact("rf-unknown-contract-no-hint",
            new Want(App, 6, 16, Codes.RowFilterTarget, Prefix + "'Hidden' names no contract."),
            new Want(App, 8, 3, Codes.UnusedContract, "Row filter ProductsForRole is not named by any entity's rowFilter.", Severity.Warning));

    [Fact]
    public void Filter_for_another_entity_is_KARU909_and_names_that_entity() =>
        Diag.Exact("rf-other-entity", new Want(App, 8, 16, Codes.RowFilterTarget, Prefix + "'BrandsOnly' filters Brand."));

    [Fact]
    public void Child_entity_with_a_rowFilter_is_KARU909() =>
        Diag.Exact("rf-child-entity", new Want(App, 12, 16, Codes.RowFilterTarget,
            "CustomerAddress is a child entity; its rows are reached through Customer and cannot have a rowFilter."));

    [Fact]
    public void Entity_naming_a_filter_of_another_features_entity_reports_only_the_contract()
    {
        // KARU901 at the contract's entity; no second KARU909 on top.
        var d = Assert.Single(ModelLoader.Load(ExtFixture.Dir("rf-other-feature")).Diagnostics);
        Assert.Equal(Codes.ContractShape, d.Code);
    }

    [Fact]
    public void Filter_without_entity_adds_no_KARU909_to_the_entity_that_names_it()
    {
        var d = Assert.Single(ModelLoader.Load(ExtFixture.Dir("rf-no-entity")).Diagnostics);
        Assert.Equal(Codes.ContractShape, d.Code);
    }
}
