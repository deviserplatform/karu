using Karu.Metamodel;
using Karu.Model.Diagnostics;

namespace Karu.Model.Tests;

/// <summary>Report grids on sql queries (add-sql-queries group 9, design D12; ui-overrides "Grid columns are selected
/// paths" and "Report grids on sql queries"). Each case loads its own report-* fixture folder.</summary>
public class ReportGridRuleTests
{
    const string UiFile = "features/catalogue/catalogue.ui.yaml";

    static LoadedModel Load(string fixture) => ModelLoader.Load(Path.Combine(TestPaths.Fixtures, fixture));

    static Diagnostic Single(string fixture)
    {
        var d = Assert.Single(Load(fixture).Diagnostics);
        Assert.Equal((Severity.Error, UiFile), (d.Severity, d.File));
        return d;
    }

    [Fact]
    public void Report_page_loads_with_no_errors_and_no_warnings()
    {
        Assert.Empty(Load("report-page").Diagnostics);
        var build = MetamodelBuilder.Build(Path.Combine(TestPaths.Fixtures, "report-page"));
        Assert.NotNull(build.Model);
        var page = build.Ui.For("catalogue").FindPage("BrandSummaryReport")!;
        Assert.Equal("Catalogue.BrandSummary", page.Grid!.Query);
        Assert.Equal(["brand", "products", "averagePrice"], page.Grid.Columns);
        Assert.Empty(page.Grid.UserFilters);
        Assert.Empty(page.Views);
    }

    [Fact]
    public void Report_grid_without_columns_shows_every_column_of_the_sql_query_in_order()
    {
        var path = Path.Combine(TestPaths.Fixtures, "report-default-columns");
        Assert.Empty(ModelLoader.Load(path).Diagnostics);
        var build = MetamodelBuilder.Build(path);
        Assert.Equal(["brand", "products", "averagePrice"], build.Ui.For("catalogue").FindPage("BrandSummaryReport")!.Grid!.Columns);
        // A YAML query keeps defaulting to its select paths.
        Assert.Equal(["name", "brand.name", "price"], build.Ui.For("catalogue").FindPage("ProductList")!.Grid!.Columns);
    }

    [Fact]
    public void Column_a_sql_query_does_not_declare()
    {
        var d = Single("report-column-unknown");
        Assert.Equal((Codes.UiFieldUnresolved, 7, 51), (d.Code, d.Line, d.Col));
        Assert.Equal("column 'revenue' of page 'BrandSummaryReport' is not a column of sql query 'BrandSummary'. Columns: brand, products, averagePrice", d.Message);
    }

    [Fact]
    public void User_filters_on_a_report()
    {
        var d = Single("report-user-filters");
        Assert.Equal((Codes.UiReportGrid, 7, 76), (d.Code, d.Line, d.Col));
        Assert.Equal("the grid of page 'BrandSummaryReport' is on sql query 'BrandSummary', and a sql query takes no user filters; filter it with a parameter", d.Message);
    }

    [Fact]
    public void Views_on_a_report()
    {
        var d = Single("report-views");
        Assert.Equal((Codes.UiReportGrid, 8, 5), (d.Code, d.Line, d.Col));
        Assert.Equal("page 'BrandSummaryReport' is a report on sql query 'BrandSummary', and a report page has no views; remove 'views'", d.Message);
    }

    [Fact]
    public void Entity_list_page_on_a_sql_query()
    {
        var d = Single("report-entity-list-name");
        Assert.Equal((Codes.UiReportGrid, 5, 3), (d.Code, d.Line, d.Col));
        Assert.Equal("page 'BrandList' is the list page of 'Brand', which needs a YAML query from 'Brand', but query 'BrandSummary' is a sql query; a sql query needs a page of its own name", d.Message);
    }

    [Fact]
    public void Report_codes_are_the_ones_the_spec_names() => Assert.Equal("KARU411", Codes.UiReportGrid);
}
