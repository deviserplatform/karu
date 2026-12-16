using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Logging;

namespace Karu.Runtime.Tests;

/// <summary>
/// Runtime over a temp copy of fixtures/sql-report whose <c>postgres</c> data source reads a per-test connection variable,
/// migrated into a fresh schema and started with <c>--datasource postgres</c> in Development, with captured logs.
/// Disposing it stops the host, drops the schema and deletes the copy.
/// </summary>
public sealed class PgSqlReportRuntimeFactory : WebApplicationFactory<Program>
{
    private readonly PgSchema _schema;

    public CapturingLoggerProvider Logs { get; } = new();

    public string ModelFolder { get; }

    public PgSqlReportRuntimeFactory(Action<string>? prepare = null)
    {
        var variable = TestSupport.NewConnectionVariable();
        ModelFolder = TestSupport.CopyFixture("sql-report", m =>
        {
            var file = Path.Combine(m, "infra", "datasources.yaml");
            var text = File.ReadAllText(file);
            Assert.Contains("KARU_POSTGRES_CONNECTION", text);
            File.WriteAllText(file, text.Replace("KARU_POSTGRES_CONNECTION", variable));
            prepare?.Invoke(m);
        });
        _schema = new PgSchema();
        try
        {
            TestSupport.MigratePostgres(ModelFolder, _schema.ConnectionString);
            using (TestSupport.SetEnv(
                ("KARU_MODEL", ModelFolder), ("KARU_DATABASE", null), ("KARU_WEB_ROOT", null), ("KARU_DATASOURCE", null),
                ("KARU_MODEL_COMMIT", RuntimeFactory.Commit), (variable, _schema.ConnectionString)))
            {
                _ = Server; // build now, while the environment is set
            }
        }
        catch
        {
            _schema.Dispose();
            try { Directory.Delete(Path.GetDirectoryName(ModelFolder)!, true); } catch (IOException) { }
            throw;
        }
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("datasource", "postgres");
        builder.UseEnvironment("Development");
        builder.ConfigureLogging(l => l.AddProvider(Logs));
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (!disposing) return;
        _schema.Dispose();
        try { Directory.Delete(Path.GetDirectoryName(ModelFolder)!, true); } catch (IOException) { }
    }
}

/// <summary>
/// add-sql-queries task 8.2 on PostgreSQL: the cases of SqlQueryApiCases give the same statuses and bodies as on SQLite,
/// and a failing query answers <c>sqlQueryFailed</c> with the database message only in the log.
/// </summary>
public class PostgresSqlQueryApiTests
{
    [PostgresFact]
    public async Task Database_error_echoing_a_normalized_decimal_does_not_log_its_value()
    {
        using var f = new PgSqlReportRuntimeFactory(folder =>
        {
            var app = Path.Combine(folder, "features", "catalogue", "catalogue.app.yaml");
            File.WriteAllText(app, File.ReadAllText(app).Replace("brand: { type: string }", "brand: { type: decimal }"));
            File.WriteAllText(Path.Combine(folder, "features", "catalogue", "BrandNames.postgresql.sql"),
                "select cast(cast(cast(@brand as text) as integer) as text) as brand from catalogue_brand b\n");
        });
        var api = CommandsApi.For(f);
        await api.Create("Brand", new { name = "Example" });
        var response = await api.Get("/api/query/catalogue/BrandNames?p.brand=0987.651", CommandsApi.Manager);
        Assert.Equal("Query Catalogue.BrandNames failed.", response.Error(HttpStatusCode.InternalServerError, "sqlQueryFailed"));
        var message = Assert.Single(f.Logs.Messages, m => m.StartsWith("Sql query Catalogue.BrandNames failed: ", StringComparison.Ordinal));
        Assert.DoesNotContain("987.651", message, StringComparison.Ordinal);
        Assert.Equal("Sql query Catalogue.BrandNames failed: Database query failed (SQLSTATE 22P02).", message);
    }

    [PostgresFact]
    public Task Normalized_parameter_conversion_failure_does_not_log_the_value() =>
        SqlQueryApiCases.NormalizedParameterConversionFailureDoesNotLogTheValue(true);

    [PostgresFact]
    public async Task Unsupported_request_keys_are_rejected_before_parameters_on_both_endpoints()
    {
        using var f = new PgSqlReportRuntimeFactory();
        var api = CommandsApi.For(f);
        foreach (var endpoint in new[] { "/api/query/catalogue/BrandSummary", "/api/list/catalogue/BrandSummaryReport" })
        foreach (var name in new[] { "page", "size", "sort", "dir", "f", "view" })
        {
            var response = await api.Get($"{endpoint}?{name}=", CommandsApi.Manager);
            Assert.Equal(HttpStatusCode.BadRequest, response.Status);
            var error = response.SingleError();
            Assert.Equal(name, error.GetProperty("field").GetString());
            Assert.Equal("notSupported", error.GetProperty("code").GetString());
            Assert.Equal($"{name} does not apply to a sql query: Catalogue.BrandSummary orders its rows in its SQL and returns at most 1000 rows.",
                error.GetProperty("message").GetString());
        }
    }

    [PostgresFact]
    public Task Parameterized_database_failure_logs_only_a_value_free_diagnostic_and_error_code() =>
        SqlQueryApiCases.ParameterizedDatabaseFailureLogsOnlyAValueFreeDiagnosticAndErrorCode(true, "(SQLSTATE 22P02).", wholeMessage: true);

    [PostgresFact]
    public async Task Postgresql_scenario_matches_sqlite_and_the_expectations()
    {
        var sqlite = await SqlQueryApiCases.Run(false);
        var postgres = await SqlQueryApiCases.Run(true);
        Assert.Equal(sqlite.Count, postgres.Count);
        for (var i = 0; i < sqlite.Count; i++) Assert.Equal(sqlite[i], postgres[i]);
        SqlQueryApiCases.AssertScenario(postgres);
    }

    [PostgresFact]
    public Task Database_error_is_a_500_without_its_message_and_the_message_is_logged() =>
        SqlQueryApiCases.DatabaseErrorIsA500WithoutItsMessageAndTheMessageIsLogged(true, "division by zero");

    [PostgresFact]
    public Task Unconvertible_value_is_a_500_and_the_log_names_the_column_but_not_the_parameter_value() =>
        SqlQueryApiCases.UnconvertibleValueIsA500AndTheLogNamesTheColumnButNotTheParameterValue(true);

    [PostgresFact]
    public Task A_failed_query_leaves_the_runtime_serving() => SqlQueryApiCases.AFailedQueryLeavesTheRuntimeServing(true);

    // --- The SQLite-only cases of SqlQueryApiTests (task 12.3) ---

    [PostgresFact]
    public Task Scenario_answers_are_the_expected_ones() => SqlQueryApiCases.ScenarioAnswersAreTheExpectedOnes(true);

    [PostgresFact]
    public Task Sales_is_refused_and_manager_runs_the_query_with_the_model_commit_header() =>
        SqlQueryApiCases.SalesIsRefusedAndManagerRunsTheQueryWithTheModelCommitHeader(true);

    [PostgresFact]
    public Task Read_on_the_entities_is_not_enough_and_403_comes_before_the_parameters() =>
        SqlQueryApiCases.ReadOnTheEntitiesIsNotEnoughAnd403ComesBeforeTheParameters(true);

    [PostgresFact]
    public Task Role_without_entity_read_may_run_the_query() => SqlQueryApiCases.RoleWithoutEntityReadMayRunTheQuery(true);

    [SqlQueryPostgresTheory]
    [InlineData("page", "1")]
    [InlineData("size", "5")]
    [InlineData("sort", "brand")]
    [InlineData("dir", "desc")]
    [InlineData("f", "brand:eq:x")]
    [InlineData("view", "x")]
    public Task Paging_sort_filter_and_view_are_notSupported_on_both_endpoints(string name, string value) =>
        SqlQueryApiCases.PagingSortFilterAndViewAreNotSupportedOnBothEndpoints(true, name, value);

    [PostgresFact]
    public Task Parameter_errors_of_a_sql_query_use_the_p_fields() => SqlQueryApiCases.ParameterErrorsOfASqlQueryUseThePFields(true);

    [PostgresFact]
    public Task Rows_hold_the_declared_keys_only_in_column_order_on_both_endpoints() =>
        SqlQueryApiCases.RowsHoldTheDeclaredKeysOnlyInColumnOrderOnBothEndpoints(true);

    [PostgresFact]
    public Task Truncated_result_holds_the_first_maxRows_rows() => SqlQueryApiCases.TruncatedResultHoldsTheFirstMaxRowsRows(true);

    [PostgresFact]
    public Task Value_is_bound_not_inlined() => SqlQueryApiCases.ValueIsBoundNotInlined(true);

    [PostgresFact]
    public Task Soft_deleted_rows_are_excluded_by_the_developers_sql() => SqlQueryApiCases.SoftDeletedRowsAreExcludedByTheDevelopersSql(true);
}
