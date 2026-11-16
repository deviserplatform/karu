using System.Text.Json.Nodes;
using Karu.Metamodel;
using Karu.Metamodel.Ui;

namespace Karu.Ui.Tests;

/// <summary>Report pages in metadata (add-sql-queries group 9, ui-metadata "Report pages in metadata" and "Who sees a
/// report page"), on code-built models.</summary>
public class ReportUiTests
{
    const string C = Pilot.C;

    static UiMetadata For(params string[] roles) => EffectiveUi.Compute(ReportModel.Model(), ReportModel.Ui(), Pilot.Caller(roles));

    [Fact]
    public void Sample_report_page()
    {
        var page = Pilot.JsonPage(For("Manager"), "BrandSummaryReport");
        const string expected = """
            {"name":"BrandSummaryReport","template":"report","route":"catalogue/brand-summary-report",
             "title":{"key":"catalogue.pages.BrandSummaryReport","text":"Brand summary report"},"isDefault":false,
             "dataEndpoint":"/api/list/catalogue/BrandSummaryReport",
             "columns":[
               {"field":"brand","label":{"key":"catalogue.queries.BrandSummary.columns.brand","text":"Brand"},"type":"string"},
               {"field":"products","label":{"key":"catalogue.queries.BrandSummary.columns.products","text":"Products"},"type":"int"},
               {"field":"averagePrice","label":{"key":"catalogue.queries.BrandSummary.columns.averagePrice","text":"Average price"},"type":"decimal","scale":2}],
             "query":"Catalogue.BrandSummary",
             "params":[{"field":"minPrice","label":{"key":"catalogue.queries.BrandSummary.params.minPrice","text":"Min price"},"type":"decimal","required":true}],
             "maxRows":1000}
            """;
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(expected), page), page.ToJsonString());
        // None of these keys may be present, not even as null.
        foreach (var key in new[] { "entity", "actions", "detailPage", "recordActions", "filters", "views", "defaultSort", "fields", "sections", "listPage" })
            Assert.False(page.ContainsKey(key), key);
        Assert.All(page["columns"]!.AsArray(), c => Assert.False(c!.AsObject().ContainsKey("sortable")));
    }

    [Fact]
    public void Report_page_has_the_declared_route_and_title_and_the_query_maxRows()
    {
        var model = ReportModel.Model(sql: ReportModel.BrandSummary(maxRows: 50));
        var ui = new UiOverrides([new FeatureUi(C, [ReportModel.ReportPage("Sales")], null)]);
        var page = EffectiveUi.Compute(model, ui, Pilot.Caller("Manager")).Pages.Single(p => p.Name == "Sales");
        Assert.Equal(("report", "catalogue/sales", 50, "/api/list/catalogue/Sales"), (page.Template, page.Route, page.MaxRows, page.DataEndpoint));
        Assert.Equal(new UiLabel("catalogue.pages.Sales", "Sales"), page.Title);
        Assert.Equal("Catalogue.BrandSummary", page.Query);
    }

    [Fact]
    public void Report_page_without_parameters_has_no_params_key()
    {
        var sql = ReportModel.BrandSummary(withParams: false);
        var page = Pilot.JsonPage(EffectiveUi.Compute(ReportModel.Model(sql: sql), ReportModel.Ui(), Pilot.Caller("Manager")), "BrandSummaryReport");
        Assert.False(page.ContainsKey("params"));
        Assert.Equal(1000, (int)page["maxRows"]!);
    }

    [Fact]
    public void Report_hidden_from_a_caller_without_a_role_of_the_permission()
    {
        // Sales reads Product and Brand, but BrandSummary is Manager only.
        var sales = For("Sales");
        Assert.DoesNotContain(sales.Pages, p => p.Name == "BrandSummaryReport");
        Assert.DoesNotContain(sales.Navigation.SelectMany(g => g.Items), i => i.Page == "BrandSummaryReport");
        Assert.Contains(sales.Pages, p => p.Name == "ProductList");
        Assert.Contains(For("Manager").Pages, p => p.Name == "BrandSummaryReport");
        var item = For("Manager").Navigation.SelectMany(g => g.Items).Single(i => i.Page == "BrandSummaryReport");
        Assert.Equal(new UiLabel("catalogue.pages.BrandSummaryReport", "Brand summary report"), item.Label);
    }

    [Fact]
    public void Report_is_visible_to_any_role_the_permission_lists()
    {
        var model = ReportModel.Model(sql: ReportModel.BrandSummary(roles: ["Finance"]));
        // Finance reads no entity at all, yet sees the report.
        var m = EffectiveUi.Compute(model, ReportModel.Ui(), Pilot.Caller("Finance"));
        Assert.Equal(["BrandSummaryReport"], m.Pages.Select(p => p.Name));
        Assert.Equal("catalogue/brand-summary-report", m.StartRoute);
        Assert.DoesNotContain(EffectiveUi.Compute(model, ReportModel.Ui(), Pilot.Caller("Manager")).Pages, p => p.Name == "BrandSummaryReport");
    }

    [Fact]
    public void Everyone_sees_the_report_when_access_checks_are_off()
    {
        var m = EffectiveUi.Compute(ReportModel.Model(roles: false), ReportModel.Ui(), Pilot.Caller());
        Assert.Contains(m.Pages, p => p.Name == "BrandSummaryReport");
        Assert.Contains(EffectiveUi.Compute(ReportModel.Model(), ReportModel.Ui()).Pages, p => p.Name == "BrandSummaryReport");
    }

    [Fact]
    public void Navigation_group_holding_only_a_hidden_report_is_dropped_and_the_start_route_is_unchanged()
    {
        var nav = new[]
        {
            new NavGroupDef("Reports", [new(C, "BrandSummaryReport")]),
            new NavGroupDef("Products", [new(C, "ProductList")]),
        };
        var ui = ReportModel.Ui(nav);
        var sales = EffectiveUi.Compute(ReportModel.Model(), ui, Pilot.Caller("Sales"));
        var group = Assert.Single(sales.Navigation);
        Assert.Equal(new UiLabel("catalogue.navigation.2", "Products"), group.Label);
        Assert.Equal("catalogue/product", sales.StartRoute);
        var manager = EffectiveUi.Compute(ReportModel.Model(), ui, Pilot.Caller("Manager"));
        Assert.Equal(2, manager.Navigation.Count);
        Assert.Equal("catalogue/brand-summary-report", manager.StartRoute);
    }

    [Fact]
    public void Start_route_is_unchanged_by_a_report_placed_last()
    {
        Assert.Equal("catalogue/product", For("Manager").StartRoute);
        Assert.Equal("catalogue/product", For("Sales").StartRoute);
    }

    [Fact]
    public void Feature_restricted_metadata_carries_the_report_for_a_manager_only()
    {
        Assert.Contains(EffectiveUi.ComputeFeature(ReportModel.Model(), ReportModel.Ui(), C, Pilot.Caller("Manager")).Pages, p => p.Name == "BrandSummaryReport");
        Assert.DoesNotContain(EffectiveUi.ComputeFeature(ReportModel.Model(), ReportModel.Ui(), C, Pilot.Caller("Sales")).Pages, p => p.Name == "BrandSummaryReport");
    }

    [Fact]
    public void A_report_column_not_in_the_query_is_refused()
    {
        var ui = new UiOverrides([new FeatureUi(C, [new PageDef("R", C, PageTemplate.List, new GridDef("Catalogue.BrandSummary", ["revenue"], []), null)], null)]);
        Assert.Throws<ArgumentException>(() => EffectiveUi.Compute(ReportModel.Model(), ui, Pilot.Caller("Manager")));
    }
}
