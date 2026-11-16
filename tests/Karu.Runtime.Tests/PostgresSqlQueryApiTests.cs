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
/// add-sql-queries task 8.2 on PostgreSQL: the SQLite scenario of SqlQueryApiTests gives the same statuses and bodies,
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
    public async Task Normalized_parameter_conversion_failure_does_not_log_the_value()
    {
        using var f = new PgSqlReportRuntimeFactory(SqlReportData.MakeFailAtRunPostgres);
        await SqlQueryFailedApiTests.AssertNormalizedParameterIsNotLogged(CommandsApi.For(f), f.Logs);
    }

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
    public async Task Database_error_echoing_a_parameter_does_not_log_its_value()
    {
        using var f = new PgSqlReportRuntimeFactory(folder =>
            File.WriteAllText(Path.Combine(folder, "features", "catalogue", "BrandNames.postgresql.sql"),
                "select cast(cast(@brand as integer) as text) as brand from catalogue_brand b\n"));
        var api = CommandsApi.For(f);
        await api.Create("Brand", new { name = "Example" });
        const string value = "private-report-value";
        var response = await api.Get("/api/query/catalogue/BrandNames?p.brand=" + value, CommandsApi.Manager);
        Assert.Equal("Query Catalogue.BrandNames failed.", response.Error(HttpStatusCode.InternalServerError, "sqlQueryFailed"));
        var message = Assert.Single(f.Logs.Messages, m => m.StartsWith("Sql query Catalogue.BrandNames failed: ", StringComparison.Ordinal));
        Assert.Equal("Sql query Catalogue.BrandNames failed: Database query failed (SQLSTATE 22P02).", message);
        Assert.DoesNotContain(value, message, StringComparison.Ordinal);
    }

    [PostgresFact]
    public async Task Postgresql_scenario_matches_sqlite_and_the_expectations()
    {
        List<SqlExchange> sqlite, postgres;
        using (var f = new SqlReportRuntimeFactory())
        {
            var api = CommandsApi.For(f);
            sqlite = await SqlReportData.Scenario(api, (user, path) => api.Get(path, user));
        }
        using (var f = new PgSqlReportRuntimeFactory())
        {
            var api = CommandsApi.For(f);
            postgres = await SqlReportData.Scenario(api, (user, path) => api.Get(path, user));
        }
        Assert.Equal(sqlite.Count, postgres.Count);
        for (var i = 0; i < sqlite.Count; i++) Assert.Equal(sqlite[i], postgres[i]);
        SqlQueryApiTests.AssertScenario(postgres);
    }

    [PostgresFact]
    public async Task Failing_statement_is_a_500_with_the_database_message_in_the_log_only()
    {
        using var f = new PgSqlReportRuntimeFactory(SqlReportData.MakeFailAtRunPostgres);
        var api = CommandsApi.For(f);

        var r = await api.Get("/api/query/catalogue/BrandCount", CommandsApi.Manager);
        Assert.Equal("Query Catalogue.BrandCount failed.", r.Error(HttpStatusCode.InternalServerError, "sqlQueryFailed"));
        Assert.DoesNotContain("zero", r.Text, StringComparison.OrdinalIgnoreCase);
        var line = Assert.Single(f.Logs.Messages, m => m.StartsWith("Sql query Catalogue.BrandCount failed: ", StringComparison.Ordinal));
        Assert.Contains("division by zero", line, StringComparison.OrdinalIgnoreCase);

        var value = await api.Get("/api/list/catalogue/BrandSummaryReport?p.minPrice=987.65", CommandsApi.Manager);
        Assert.Equal("Query Catalogue.BrandSummary failed.", value.Error(HttpStatusCode.InternalServerError, "sqlQueryFailed"));
        var column = Assert.Single(f.Logs.Messages, m => m.StartsWith("Sql query Catalogue.BrandSummary failed at column brand: ", StringComparison.Ordinal));
        Assert.DoesNotContain("987.65", column, StringComparison.Ordinal);
    }
}
