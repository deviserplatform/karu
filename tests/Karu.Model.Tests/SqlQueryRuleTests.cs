using Karu.Model.Diagnostics;

namespace Karu.Model.Tests;

/// <summary>Task 5.1 (add-sql-queries design D8): columns, reads and unfiltered of a sql query. The sql-query-* fixtures'
/// expected.txt pin the set of diagnostics; these tests pin location and message.</summary>
public class SqlQueryRuleTests
{
    const string App = ExtFixture.App;

    [Fact]
    public void Sample_report_loads_with_no_errors_and_no_warnings() =>
        Assert.Empty(ExtFixture.Load("sql-query-report"));

    [Fact]
    public void A_column_named_id_is_KARU304() =>
        ExtFixture.Single("sql-query-column-id", App, 14, 31, Codes.ReservedFieldId,
            "query 'BrandSummary' has a column 'id', but rows of a sql query carry no id; name the column after what it holds, e.g. productId");

    [Fact]
    public void A_PascalCase_column_is_refused_by_the_schema_before_the_casing_rule()
    {
        // Column names use patternProperties (accepted decision), so the schema's unknown-key error is what the author sees.
        var d = Assert.Single(ExtFixture.Load("sql-query-column-pascal"));
        Assert.Equal((Severity.Error, App, 14, 31, "KARU201"), (d.Severity, d.File, d.Line, d.Col, d.Code));
        Assert.Contains("'Products'", d.Message);
    }

    [Fact]
    public void A_sql_query_without_columns_is_KARU326_at_the_query() =>
        ExtFixture.Single("sql-query-no-columns", App, 11, 3, Codes.SqlQueryShape,
            "query 'BrandSummary' has sql but no columns; list each result column with its type, e.g. columns: { total: decimal }");

    [Fact]
    public void A_sql_query_without_reads_is_KARU326_at_the_query() =>
        ExtFixture.Single("sql-query-no-reads", App, 11, 3, Codes.SqlQueryShape,
            "query 'BrandSummary' has sql but no reads; list the entities the SQL reads, e.g. reads: [Product]");

    [Fact]
    public void A_reads_item_naming_a_query_is_KARU905_with_the_contract_wording() =>
        ExtFixture.Single("sql-query-reads-query", App, 18, 29, Codes.ReadsTarget,
            "reads names entities only; 'AllProducts' is a query");

    [Fact]
    public void A_reads_item_naming_nothing_is_KARU905_with_a_suggestion() =>
        ExtFixture.Single("sql-query-reads-unknown", App, 15, 29, Codes.ReadsTarget,
            "'Prodct' is not an entity of feature 'catalogue'; did you mean 'Product'?");

    [Fact]
    public void A_qualified_read_of_another_feature_loads()
    {
        Assert.Empty(ExtFixture.Load("sql-query-reads-qualified"));
        var q = Assert.Single(ExtFixture.Build("sql-query-reads-qualified").SqlQueries);
        Assert.Equal(["Customers.Customer"], q.Reads);
    }

    [Fact]
    public void A_filtered_entity_without_unfiltered_is_KARU822_at_the_reads_item() =>
        ExtFixture.Single("sql-query-filtered-no-unfiltered", App, 18, 13, Codes.SqlUnfiltered,
            "the SQL is not filtered by ProductsForRole, the row filter of Catalogue.Product; sql query 'BrandSummary' must say unfiltered: true to read it");

    [Fact]
    public void A_filtered_entity_with_unfiltered_loads() =>
        Assert.Empty(ExtFixture.Load("sql-query-filtered-ok"));

    [Fact]
    public void Unneeded_unfiltered_is_KARU822_at_the_keyword() =>
        ExtFixture.Single("sql-query-unneeded-unfiltered", App, 16, 5, Codes.SqlUnfiltered,
            "sql query 'BrandSummary' says unfiltered: true, but no entity in reads has a row filter or an ownership; remove unfiltered");

    [Fact]
    public void The_wave_1_fixtures_that_read_unfiltered_entities_no_longer_say_unfiltered()
    {
        foreach (var fixture in new[] { "sql-files-loaded", "sql-files-stray", "sql-shape-yaml-key" })
            Assert.DoesNotContain(ExtFixture.Load(fixture), d => d.Code == Codes.SqlUnfiltered);
    }
}
