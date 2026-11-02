using Karu.Model.Diagnostics;

namespace Karu.Model.Tests;

/// <summary>Tasks 3.2 and 3.4: computed fields (KARU902, KARU903), computed <c>sets</c> targets (KARU808) and paths
/// that end on a field that is not stored (KARU907), design D4.</summary>
public class ComputedFieldRuleTests
{
    const string App = ExtFixture.App;
    const string ComputedType = "a computed field's type is string, int, decimal, bool, date or datetime";
    const string NotStored = "'label' is calculated on read and has no column; only stored fields can be used in queries, conditions, user filters and views";

    [Fact]
    public void Output_type_differs() =>
        ExtFixture.Single("ext-computed-output-differs", App, 9, 49, Codes.ComputedTarget,
            "calculation 'IsPremium' returns bool, but field 'premium' is string");

    [Fact]
    public void Misspelt_calculation_has_a_did_you_mean()
    {
        var d = ExtFixture.Load("ext-computed-misspelt");
        Assert.Equal(2, d.Count);
        ExtFixture.Is(d.Single(x => x.Severity == Severity.Error), App, 9, 47, Codes.ComputedTarget,
            "field 'premium' is computed by 'IsPremum', which feature 'catalogue' does not declare; did you mean 'IsPremium'?");
        Assert.Equal(Codes.UnusedContract, d.Single(x => x.Severity == Severity.Warning).Code);
    }

    [Fact]
    public void Computed_by_a_rule()
    {
        var d = ExtFixture.Load("ext-computed-by-rule");
        Assert.Equal(2, d.Count);
        ExtFixture.Is(d.Single(x => x.Severity == Severity.Error), App, 9, 47, Codes.ComputedTarget,
            "field 'premium' is computed by 'PremiumNeedsWarranty', which is a rule; computed names a calculation");
    }

    [Fact]
    public void Calculation_on_another_entity() =>
        ExtFixture.Single("ext-computed-other-entity", App, 16, 40, Codes.ComputedTarget,
            "field 'premium' of 'Brand' is computed by 'IsPremium', whose input is 'Catalogue.Product'");

    [Fact]
    public void Required_computed_field() =>
        ExtFixture.Single("ext-computed-required", App, 9, 72, Codes.ComputedShape,
            "a computed field declares only type, computed, stored, precision, scale and renamedFrom (stored fields only); remove 'required'");

    [Fact]
    public void Stored_without_computed() =>
        ExtFixture.Single("ext-stored-without-computed", App, 7, 65, Codes.ComputedShape,
            "'stored' needs 'computed': only computed fields are stored");

    [Fact]
    public void Computed_command_input() =>
        ExtFixture.Single("ext-computed-command-input", App, 16, 34, Codes.ComputedShape,
            "'computed' applies to entity fields only, not to command inputs");

    [Fact]
    public void Computed_reference_field() =>
        ExtFixture.Single("ext-computed-ref", App, 4, 25, Codes.ComputedShape, ComputedType);

    [Fact]
    public void Computed_enum_field() =>
        ExtFixture.Single("ext-computed-enum", App, 4, 31, Codes.ComputedShape, ComputedType);

    [Fact]
    public void RenamedFrom_on_a_field_that_is_not_stored() =>
        ExtFixture.Single("ext-computed-renamed-not-stored", App, 4, 63, Codes.ComputedShape,
            "renamedFrom applies to stored fields; 'label' is calculated on read and has no column");

    [Fact]
    public void RenamedFrom_on_a_stored_field_loads()
    {
        Assert.Empty(ExtFixture.Load("ext-computed-renamed-stored"));
        Assert.Equal("luxury", ExtFixture.Build("ext-computed-renamed-stored").FindEntity("Catalogue.Product")!.Field("premium")!.RenamedFrom);
    }

    // ---- 3.4 ----

    [Theory]
    [InlineData("ext-query-select-not-stored", App, 16, 19)]
    [InlineData("ext-query-where-not-stored", App, 17, 14)]
    [InlineData("ext-query-orderby-not-stored", App, 17, 15)]
    [InlineData("ext-readonlywhen-not-stored", App, 12, 21)]
    [InlineData("ext-availablewhen-not-stored", App, 17, 22)]
    [InlineData("ext-userfilter-not-stored", ExtFixture.Ui, 7, 26)]
    // A grid column is a select path of its query, which reports it; the UI checks skip a feature with app errors.
    [InlineData("ext-grid-column-not-stored", App, 16, 19)]
    // A view compares only user filters; the user filter reports it, and a view on a failed user filter is skipped.
    [InlineData("ext-view-where-not-stored", ExtFixture.Ui, 7, 26)]
    public void Path_to_a_field_that_is_not_stored(string fixture, string file, int line, int col) =>
        ExtFixture.Single(fixture, file, line, col, Codes.NotStoredInQuery, NotStored);

    [Fact]
    public void Sets_target_that_is_computed() =>
        ExtFixture.Single("ext-sets-computed", App, 16, 13, Codes.SetsTarget,
            "sets target 'label' is computed; computed fields are calculated, not set");

    [Fact]
    public void Stored_computed_field_is_accepted_in_queries_conditions_filters_columns_and_views()
    {
        Assert.Empty(ExtFixture.Load("ext-stored-in-queries"));
        var build = MetamodelBuilder.Build(ExtFixture.Dir("ext-stored-in-queries"));
        Assert.False(build.HasErrors);
        var query = build.Model!.Features[0].Queries.Single(q => q.Name == "AllProducts");
        Assert.Equal(["sku", "premium"], query.Select);
        Assert.NotNull(query.Where);
        Assert.Equal("premium", Assert.Single(query.OrderBy).Path);
        Assert.NotNull(build.Model.FindEntity("Catalogue.Product")!.ReadonlyWhen);
        Assert.NotNull(build.Model.FindCommand("catalogue", "DecideProduct")!.AvailableWhen);
    }
}
