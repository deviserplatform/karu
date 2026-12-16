using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Karu.Runtime.Tests;

/// <summary>Runtime over a temp copy of fixtures/sql-report (catalogue-access plus parameters, three sql queries, their
/// two dialect files and two pages), started in Development with captured logs.</summary>
public sealed class SqlReportRuntimeFactory() : LoggingRuntimeFactory("sql-report");

/// <summary>One recorded request and answer.</summary>
public sealed record SqlExchange(string Request, int Status, string Body);

internal static class SqlReportData
{
    public static Dictionary<string, object?> Product(string sku, string name, long brand, long category, string price) => new()
    {
        ["sku"] = sku, ["name"] = name, ["brand"] = brand, ["category"] = category, ["price"] = price,
        ["warrantyMonths"] = 24, ["status"] = "Draft",
    };

    /// <summary>Lumina (100.00, 200.02 and one 999.00 product that is soft-deleted afterwards), Sonora (300.00), Aurora
    /// (50.00): three brands, four live products. Returns the brand and product ids by name.</summary>
    public static async Task<Dictionary<string, long>> Seed(CommandsApi api)
    {
        var ids = new Dictionary<string, long>();
        var category = await api.Create("Category", new { name = "Audio" });
        foreach (var brand in new[] { "Lumina", "Sonora", "Aurora" })
            ids[brand] = await api.Create("Brand", new { name = brand });
        foreach (var (sku, brand, price) in new[]
                 { ("L-1", "Lumina", "100.00"), ("L-2", "Lumina", "200.02"), ("L-9", "Lumina", "999.00"), ("S-1", "Sonora", "300.00"), ("A-1", "Aurora", "50.00") })
            ids[sku] = await api.Create("Product", Product(sku, sku, ids[brand], category, price));
        return ids;
    }

    /// <summary>Edits the sql-report copy's SQLite files so they fail when run but still prepare.</summary>
    public static void MakeFailAtRun(string folder)
    {
        var dir = Path.Combine(folder, "features", "catalogue");
        File.WriteAllText(Path.Combine(dir, "BrandCount.sqlite.sql"), "select abs(-9223372036854775807 - 1) as brands\nfrom catalogue_brand b\n");
        File.WriteAllText(Path.Combine(dir, "BrandSummary.sqlite.sql"),
            "select @minPrice as brand, count(p.id) as products, avg(p.price) as averagePrice\nfrom catalogue_product p\nwhere p.deleted_at is null\n");
    }

    /// <summary>The PostgreSQL counterpart of <see cref="MakeFailAtRun"/>: a division by zero in BrandCount.</summary>
    public static void MakeFailAtRunPostgres(string folder)
    {
        var dir = Path.Combine(folder, "features", "catalogue");
        File.WriteAllText(Path.Combine(dir, "BrandCount.postgresql.sql"),
            "select cast(1 / (count(b.id) - count(b.id)) as integer) as brands\nfrom catalogue_brand b\n");
        File.WriteAllText(Path.Combine(dir, "BrandSummary.postgresql.sql"),
            "select @minPrice as brand, count(p.id) as products, avg(p.price) as \"averagePrice\"\nfrom catalogue_product p\nwhere p.deleted_at is null\n");
    }

    /// <summary>The requests of the provider-parity scenario, answers recorded in order.</summary>
    public static async Task<List<SqlExchange>> Scenario(CommandsApi api, Func<string, string, Task<Reply>> get)
    {
        var ids = await Seed(api);
        var log = new List<SqlExchange>();
        async Task Send(string user, string path)
        {
            var r = await get(user, path);
            log.Add(new(user + " " + path, (int)r.Status, r.Text));
        }
        const string m = CommandsApi.Manager;
        await Send(m, "/api/query/catalogue/BrandSummary?p.minPrice=0");                            // 0
        await Send(m, "/api/list/catalogue/BrandSummaryReport?p.minPrice=100");                     // 1
        await Send(m, "/api/query/catalogue/BrandNames");                                           // 2 truncated at 2
        await Send(m, "/api/query/catalogue/BrandNames?p.brand=Lumina");                            // 3
        await Send(m, "/api/query/catalogue/BrandNames?p.brand=" + Uri.EscapeDataString("' OR '1'='1")); // 4 bound, not inlined
        await Send(CommandsApi.Finance, "/api/query/catalogue/BrandCount");                         // 5 role without entity read
        await Send(m, "/api/query/catalogue/BrandSummary");                                         // 6 required
        await Send(CommandsApi.Sales, "/api/list/catalogue/BrandSummaryReport?p.minPrice=bad");     // 7 403 before 422
        await Send(m, "/api/list/catalogue/BrandSummaryReport?p.minPrice=0&sort=brand");            // 8 notSupported
        await Send(m, "/api/query/catalogue/BrandSummary?p.minPrice=" + Uri.EscapeDataString("0' OR '1'='1")); // 9 paramInvalid
        await Send(m, "/api/list/catalogue/ProductList?p.maxPrice=250&size=100");                   // 10
        await Send(m, $"/api/query/catalogue/ProductsOfBrand?p.brand={ids["Lumina"]}&p.maxPrice=250"); // 11
        var deleted = await api.Delete("Product", ids["L-9"], CommandsApi.Admin);
        Assert.Equal(HttpStatusCode.NoContent, deleted.Status);
        await Send(m, "/api/query/catalogue/BrandSummary?p.minPrice=0");                            // 12 soft-deleted row excluded
        await Send(m, "/api/query/catalogue/BrandSummary?p.minPrice=900");                          // 13 nothing left
        await Send(m, "/api/list/catalogue/BrandSummaryReport?p.minPrice=0987.651");                // 14 parsed precision, no 500
        await Send(m, "/api/list/catalogue/ProductList?p.maxPrice=0100.001&size=100");               // 15 YAML threshold, no 422
        return log;
    }
}

/// <summary>
/// add-sql-queries task 8.2: sql queries on <c>/api/query</c> and <c>/api/list</c> over fixtures/sql-report on SQLite
/// (sql-queries "Explicit permission", "Row cap without paging", "Value bound, not inlined", "Read-only session";
/// access-control "SQL query permission on the API"). The cases are in <see cref="SqlQueryApiCases"/>; PostgreSQL runs
/// them in PostgresSqlQueryApiTests.
/// </summary>
public class SqlQueryApiTests
{
    [Fact]
    public Task Scenario_answers_are_the_expected_ones() => SqlQueryApiCases.ScenarioAnswersAreTheExpectedOnes(false);

    [Fact]
    public Task Sales_is_refused_and_manager_runs_the_query_with_the_model_commit_header() =>
        SqlQueryApiCases.SalesIsRefusedAndManagerRunsTheQueryWithTheModelCommitHeader(false);

    [Fact]
    public Task Read_on_the_entities_is_not_enough_and_403_comes_before_the_parameters() =>
        SqlQueryApiCases.ReadOnTheEntitiesIsNotEnoughAnd403ComesBeforeTheParameters(false);

    [Fact]
    public Task Role_without_entity_read_may_run_the_query() => SqlQueryApiCases.RoleWithoutEntityReadMayRunTheQuery(false);

    [Theory]
    [InlineData("page", "1")]
    [InlineData("size", "5")]
    [InlineData("sort", "brand")]
    [InlineData("dir", "desc")]
    [InlineData("f", "brand:eq:x")]
    [InlineData("view", "x")]
    public Task Paging_sort_filter_and_view_are_notSupported_on_both_endpoints(string name, string value) =>
        SqlQueryApiCases.PagingSortFilterAndViewAreNotSupportedOnBothEndpoints(false, name, value);

    [Fact]
    public Task Parameter_errors_of_a_sql_query_use_the_p_fields() => SqlQueryApiCases.ParameterErrorsOfASqlQueryUseThePFields(false);

    [Fact]
    public Task Rows_hold_the_declared_keys_only_in_column_order_on_both_endpoints() =>
        SqlQueryApiCases.RowsHoldTheDeclaredKeysOnlyInColumnOrderOnBothEndpoints(false);

    [Fact]
    public Task Truncated_result_holds_the_first_maxRows_rows() => SqlQueryApiCases.TruncatedResultHoldsTheFirstMaxRowsRows(false);

    [Fact]
    public Task Value_is_bound_not_inlined() => SqlQueryApiCases.ValueIsBoundNotInlined(false);

    [Fact]
    public Task Parameterized_database_failure_logs_only_a_value_free_diagnostic_and_error_code() =>
        SqlQueryApiCases.ParameterizedDatabaseFailureLogsOnlyAValueFreeDiagnosticAndErrorCode(false, "(error code ", wholeMessage: false);

    [Fact]
    public Task Soft_deleted_rows_are_excluded_by_the_developers_sql() => SqlQueryApiCases.SoftDeletedRowsAreExcludedByTheDevelopersSql(false);
}

/// <summary>add-sql-queries task 8.2: <c>sqlQueryFailed</c> (500) with the database message in the log and not in the
/// body, never a parameter value in the log (sql-queries "Read-only session", "Result columns converted").</summary>
public class SqlQueryFailedApiTests
{
    [Fact]
    public Task Normalized_parameter_conversion_failure_does_not_log_the_value() =>
        SqlQueryApiCases.NormalizedParameterConversionFailureDoesNotLogTheValue(false);

    [Fact]
    public Task Database_error_is_a_500_without_its_message_and_the_message_is_logged() =>
        SqlQueryApiCases.DatabaseErrorIsA500WithoutItsMessageAndTheMessageIsLogged(false, "overflow");

    [Fact]
    public Task Unconvertible_value_is_a_500_and_the_log_names_the_column_but_not_the_parameter_value() =>
        SqlQueryApiCases.UnconvertibleValueIsA500AndTheLogNamesTheColumnButNotTheParameterValue(false);

    [Fact]
    public Task A_failed_query_leaves_the_runtime_serving() => SqlQueryApiCases.AFailedQueryLeavesTheRuntimeServing(false);
}
