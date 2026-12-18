using System.Data.Common;
using System.Net;
using Karu.Data.Migrations;
using Karu.Data.SqlServer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Logging;

namespace Karu.Runtime.Tests;

/// <summary>The sql-report copy for SQL Server: the <c>sqlserver</c> data source, its three T-SQL files and the failing variants.</summary>
internal static class SqlServerSqlReport
{
    public const string DataSource = "sqlserver";

    /// <summary>Edits the copy: the <c>postgres</c> data source becomes <c>sqlserver</c> (with its two variables), the PostgreSQL files go,
    /// the <c>.sqlserver.sql</c> files are written (no <c>GO</c> line, <c>@name</c> parameters) and the migrations are generated again for
    /// the declared dialects. The shared fixture is never touched: it would otherwise warn KARU604 for the other tests.</summary>
    public static void Prepare(string folder, string variable, string readVariable)
    {
        var datasources = Path.Combine(folder, "infra", "datasources.yaml");
        var text = File.ReadAllText(datasources);
        const string postgres = "postgres: { dialect: postgresql, connectionEnv: KARU_POSTGRES_CONNECTION }";
        Assert.Contains(postgres, text);
        File.WriteAllText(datasources, text.Replace(postgres,
            $"{DataSource}: {{ dialect: sqlserver, connectionEnv: {variable}, readOnlyConnectionEnv: {readVariable} }}"));
        Directory.Delete(Path.Combine(folder, "migrations"), true);
        var dir = Path.Combine(folder, "features", "catalogue");
        foreach (var file in Directory.GetFiles(dir, "*.postgresql.sql")) File.Delete(file);
        File.WriteAllText(Path.Combine(dir, "BrandCount.sqlserver.sql"),
            "select count(b.id) as brands\nfrom catalogue_brand b\nwhere b.deleted_at is null\n");
        File.WriteAllText(Path.Combine(dir, "BrandNames.sqlserver.sql"),
            "select b.name as brand\nfrom catalogue_brand b\nwhere b.deleted_at is null and (@brand is null or b.name = @brand)\norder by b.name\n");
        File.WriteAllText(Path.Combine(dir, "BrandSummary.sqlserver.sql"),
            "select b.name as brand, count(p.id) as products, cast(avg(p.price) as decimal(18, 2)) as averagePrice\n" +
            "from catalogue_product p join catalogue_brand b on b.id = p.brand_id\n" +
            "where p.deleted_at is null and b.deleted_at is null and p.price >= @minPrice\n" +
            "group by b.name\norder by b.name\n");
    }

    /// <summary>The SQL Server counterpart of <c>SqlReportData.MakeFailAtRun</c>: a division by zero (error 8134) in BrandCount, and
    /// a BrandSummary whose first column cannot be read as text.</summary>
    public static void MakeFailAtRun(string folder)
    {
        var dir = Path.Combine(folder, "features", "catalogue");
        File.WriteAllText(Path.Combine(dir, "BrandCount.sqlserver.sql"),
            "select cast(1 / (count(b.id) - count(b.id)) as int) as brands\nfrom catalogue_brand b\n");
        File.WriteAllText(Path.Combine(dir, "BrandSummary.sqlserver.sql"),
            "select @minPrice as brand, count(p.id) as products, avg(p.price) as averagePrice\nfrom catalogue_product p\nwhere p.deleted_at is null\n");
    }

    /// <summary>A migrated copy of sql-report for the owner login. <paramref name="prepare"/> runs after <see cref="Prepare"/>.</summary>
    public static string Create(SqlServerLogin owner, string variable, string readVariable, Action<string>? prepare)
    {
        var folder = TestSupport.CopyFixture("sql-report", m =>
        {
            Prepare(m, variable, readVariable);
            prepare?.Invoke(m);
        });
        try
        {
            using var provider = new SqlServerProvider(owner.ConnectionString);
            var result = new MigrationRunner(provider).Migrate(Path.Combine(folder, "migrations", SqlServerProvider.DialectName));
            Assert.True(result.Succeeded, result.Failure?.Message);
        }
        catch
        {
            Delete(folder);
            throw;
        }
        return folder;
    }

    public static void Delete(string? folder)
    {
        if (folder is null) return;
        try { Directory.Delete(Path.GetDirectoryName(folder)!, true); } catch (IOException) { }
    }
}

/// <summary>
/// Runtime over a temp copy of fixtures/sql-report whose data source is <c>sqlserver</c>, with per-test variables for the
/// application's connection (an owner login, user and schema) and for the read-only one (a <c>db_datareader</c> login with the owner's
/// default schema). Migrated like `karu migrate` and started with <c>--datasource sqlserver</c> in Development, with captured logs.
/// Disposing it stops the host, then removes the readers, the owner and the copy.
/// </summary>
public sealed class SqlServerSqlReportRuntimeFactory : WebApplicationFactory<Program>
{
    private readonly SqlServerLogin _login;

    public CapturingLoggerProvider Logs { get; } = new();

    public string ModelFolder { get; }

    /// <summary>The login name the queries run as.</summary>
    public string ReaderName { get; }

    public SqlServerSqlReportRuntimeFactory(Action<string>? prepare = null)
    {
        var variable = TestSupport.NewConnectionVariable();
        var readVariable = TestSupport.NewConnectionVariable();
        _login = new SqlServerLogin();
        try
        {
            var reader = _login.CreateReader();
            ReaderName = reader.Name;
            ModelFolder = SqlServerSqlReport.Create(_login, variable, readVariable, prepare);
            using (TestSupport.SetEnv(
                ("KARU_MODEL", ModelFolder), ("KARU_DATABASE", null), ("KARU_WEB_ROOT", null), ("KARU_DATASOURCE", null),
                ("KARU_MODEL_COMMIT", RuntimeFactory.Commit), (variable, _login.ConnectionString), (readVariable, reader.ConnectionString)))
            {
                _ = Server; // build now, while the environment is set
            }
        }
        catch
        {
            base.Dispose(true); // also removes the logins and the copy, through Dispose(bool) below
            throw;
        }
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("datasource", SqlServerSqlReport.DataSource);
        builder.UseEnvironment("Development");
        builder.ConfigureLogging(l => l.AddProvider(Logs));
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (!disposing) return;
        _login.Dispose();
        SqlServerSqlReport.Delete(ModelFolder);
    }
}

/// <summary>
/// add-sqlserver-migrations group 5 (spec sqlserver-dialect "Read-only login for sql queries on SQL Server", sql-queries): the cases
/// of <see cref="SqlQueryApiCases"/> on SQL Server, and the startup scenarios of the read-only login. Every test creates its own owner
/// and reader logins (unique names) and drops them, also after a failed startup. Skipped without <c>KARU_TEST_SQLSERVER</c>.
/// </summary>
public sealed class SqlServerSqlQueryApiTests
{
    // --- The cases shared with SQLite and PostgreSQL ---

    [SqlServerFact]
    public async Task Sqlserver_scenario_matches_sqlite_and_the_expectations()
    {
        var sqlite = await SqlQueryApiCases.Run(false);
        var sqlserver = await SqlQueryApiCases.Run(false, sqlserver: true);
        Assert.Equal(sqlite.Count, sqlserver.Count);
        for (var i = 0; i < sqlite.Count; i++) Assert.Equal(sqlite[i], sqlserver[i]);
        SqlQueryApiCases.AssertScenario(sqlserver);
    }

    [SqlServerFact]
    public Task Scenario_answers_are_the_expected_ones() => SqlQueryApiCases.ScenarioAnswersAreTheExpectedOnes(false, sqlserver: true);

    [SqlServerFact]
    public Task Sales_is_refused_and_manager_runs_the_query_with_the_model_commit_header() =>
        SqlQueryApiCases.SalesIsRefusedAndManagerRunsTheQueryWithTheModelCommitHeader(false, sqlserver: true);

    [SqlServerFact]
    public Task Read_on_the_entities_is_not_enough_and_403_comes_before_the_parameters() =>
        SqlQueryApiCases.ReadOnTheEntitiesIsNotEnoughAnd403ComesBeforeTheParameters(false, sqlserver: true);

    [SqlServerFact]
    public Task Role_without_entity_read_may_run_the_query() => SqlQueryApiCases.RoleWithoutEntityReadMayRunTheQuery(false, sqlserver: true);

    [SqlServerTheory]
    [InlineData("page", "1")]
    [InlineData("size", "5")]
    [InlineData("sort", "brand")]
    [InlineData("dir", "desc")]
    [InlineData("f", "brand:eq:x")]
    [InlineData("view", "x")]
    public Task Paging_sort_filter_and_view_are_notSupported_on_both_endpoints(string name, string value) =>
        SqlQueryApiCases.PagingSortFilterAndViewAreNotSupportedOnBothEndpoints(false, name, value, sqlserver: true);

    [SqlServerFact]
    public Task Parameter_errors_of_a_sql_query_use_the_p_fields() => SqlQueryApiCases.ParameterErrorsOfASqlQueryUseThePFields(false, sqlserver: true);

    [SqlServerFact]
    public Task Rows_hold_the_declared_keys_only_in_column_order_on_both_endpoints() =>
        SqlQueryApiCases.RowsHoldTheDeclaredKeysOnlyInColumnOrderOnBothEndpoints(false, sqlserver: true);

    [SqlServerFact]
    public Task Truncated_result_holds_the_first_maxRows_rows() => SqlQueryApiCases.TruncatedResultHoldsTheFirstMaxRowsRows(false, sqlserver: true);

    [SqlServerFact]
    public Task Value_is_bound_not_inlined() => SqlQueryApiCases.ValueIsBoundNotInlined(false, sqlserver: true);

    [SqlServerFact]
    public Task Soft_deleted_rows_are_excluded_by_the_developers_sql() =>
        SqlQueryApiCases.SoftDeletedRowsAreExcludedByTheDevelopersSql(false, sqlserver: true);

    [SqlServerFact]
    public Task A_failed_query_leaves_the_runtime_serving() => SqlQueryApiCases.AFailedQueryLeavesTheRuntimeServing(false, sqlserver: true);

    [SqlServerFact]
    public Task Normalized_parameter_conversion_failure_does_not_log_the_value() =>
        SqlQueryApiCases.NormalizedParameterConversionFailureDoesNotLogTheValue(false, sqlserver: true);

    [SqlServerFact]
    public Task Unconvertible_value_is_a_500_and_the_log_names_the_column_but_not_the_parameter_value() =>
        SqlQueryApiCases.UnconvertibleValueIsA500AndTheLogNamesTheColumnButNotTheParameterValue(false, sqlserver: true);

    [SqlServerFact]
    public Task Database_error_is_a_500_without_its_message_and_the_message_is_logged() =>
        SqlQueryApiCases.DatabaseErrorIsA500WithoutItsMessageAndTheMessageIsLogged(false, "Divide by zero error encountered", sqlserver: true);

    /// <summary>Scenario "Failure logged with the error number": SQL Server's number (8134), not the driver's HRESULT.</summary>
    [SqlServerFact]
    public Task Failure_is_logged_with_the_error_number() =>
        SqlQueryApiCases.ParameterizedDatabaseFailureLogsOnlyAValueFreeDiagnosticAndErrorCode(false, "(error code 8134).", wholeMessage: true, sqlserver: true);

    // --- The read-only login ---

    [SqlServerFact]
    public async Task Reader_login_is_accepted_and_the_queries_run_as_that_login()
    {
        using var f = new SqlServerSqlReportRuntimeFactory(folder => File.WriteAllText(
            Path.Combine(folder, "features", "catalogue", "BrandNames.sqlserver.sql"),
            "select top (1) suser_sname() as brand from catalogue_brand b where (@brand is null or b.name = @brand)\n"));
        var api = CommandsApi.For(f);
        await api.Create("Brand", new { name = "Example" });
        var response = await api.Get("/api/query/catalogue/BrandNames", CommandsApi.Manager);
        Assert.Equal(HttpStatusCode.OK, response.Status);
        Assert.Equal(f.ReaderName, response.Body.GetProperty("items")[0].GetProperty("brand").GetString());
    }

    /// <summary>The owner login, its migrated copy of sql-report and the variables, for a runtime that is expected not to start.</summary>
    private sealed class Startup : IDisposable
    {
        public SqlServerLogin Owner { get; } = new();

        public string Variable { get; } = TestSupport.NewConnectionVariable();

        public string ReadVariable { get; } = TestSupport.NewConnectionVariable();

        public string Folder { get; }

        public CapturingLoggerProvider Logs { get; } = new();

        public Startup()
        {
            try { Folder = SqlServerSqlReport.Create(Owner, Variable, ReadVariable, null); }
            catch
            {
                Owner.Dispose();
                throw;
            }
        }

        /// <summary>Starts the runtime with <paramref name="readValue"/> in the read-only variable and returns why it refused.</summary>
        public RuntimeStartupException Fails(string? readValue, int exitCode)
        {
            Func<string, string?> env = n => n == "KARU_MODEL_COMMIT" ? RuntimeFactory.Commit
                : n == Variable ? Owner.ConnectionString
                : n == ReadVariable ? readValue
                : null;
            var ex = Assert.Throws<RuntimeStartupException>(() => RuntimeHost.Build(
                new RuntimeOptions(Folder, DataSource: SqlServerSqlReport.DataSource), TestSupport.Development(), b => b.AddProvider(Logs), env));
            Assert.True(ex.ExitCode == exitCode, $"exit {ex.ExitCode}: {ex.Message}");
            return ex;
        }

        /// <summary>No message, exception text or log line holds <paramref name="secret"/>.</summary>
        public void AssertKept(RuntimeStartupException ex, string secret)
        {
            Assert.DoesNotContain(secret, ex.Message, StringComparison.Ordinal);
            Assert.All(ex.Messages, m => Assert.DoesNotContain(secret, m, StringComparison.Ordinal));
            Assert.All(Logs.Messages, m => Assert.DoesNotContain(secret, m, StringComparison.Ordinal));
        }

        public void Dispose()
        {
            Owner.Dispose();
            SqlServerSqlReport.Delete(Folder);
        }
    }

    private static string PasswordOf(string connectionString) =>
        new DbConnectionStringBuilder { ConnectionString = connectionString }["Password"].ToString()!;

    [SqlServerFact]
    public void Read_only_variable_unset_exits_2_naming_the_variable_and_the_data_source()
    {
        using var s = new Startup();
        var ex = s.Fails(null, 2);
        Assert.Equal([$"environment variable {s.ReadVariable} for data source 'sqlserver' is not set"], ex.Messages);
        s.AssertKept(ex, PasswordOf(s.Owner.ConnectionString));
    }

    [SqlServerFact]
    public void Read_only_variable_that_is_not_a_connection_string_exits_2_naming_only_the_variable()
    {
        using var s = new Startup();
        var ex = s.Fails("Hostx=db;Password=secret", 2);
        Assert.Equal([$"environment variable {s.ReadVariable} for data source 'sqlserver' does not hold a valid connection string"], ex.Messages);
        s.AssertKept(ex, "secret");
    }

    [SqlServerFact]
    public void Read_only_secret_is_kept_when_the_server_refuses_the_login()
    {
        using var s = new Startup();
        var secret = "secret-" + Guid.NewGuid().ToString("N");
        var ex = s.Fails(SqlServerLogin.WithUnknownLogin(secret), 3);
        Assert.Equal(["Data source 'sqlserver': the login of readOnlyConnectionEnv cannot connect (SQL Server error 18456)."], ex.Messages);
        s.AssertKept(ex, "secret");
        s.AssertKept(ex, secret);
    }

    [SqlServerFact]
    public void Login_that_can_write_is_refused_with_exit_3()
    {
        using var s = new Startup();
        var ex = s.Fails(s.Owner.ConnectionString, 3);
        var message = Assert.Single(ex.Messages);
        Assert.StartsWith("Data source 'sqlserver': the login of readOnlyConnectionEnv can write (", message, StringComparison.Ordinal);
        Assert.EndsWith("); sql queries need a login that can only read. Give its database user the role db_datareader and nothing else.", message, StringComparison.Ordinal);
        s.AssertKept(ex, PasswordOf(s.Owner.ConnectionString));
        Assert.DoesNotContain(s.Logs.Messages, m => m.Contains("listening", StringComparison.OrdinalIgnoreCase));
    }

    [SqlServerFact]
    public void Object_grant_is_refused_naming_the_table()
    {
        using var s = new Startup();
        var reader = s.Owner.CreateReader(grantInsertOn: "catalogue_brand");
        var ex = s.Fails(reader.ConnectionString, 3);
        Assert.Equal(["Data source 'sqlserver': the login of readOnlyConnectionEnv can write (INSERT on catalogue_brand); sql queries need a login that can only read. Give its database user the role db_datareader and nothing else."],
            ex.Messages);
    }

    [SqlServerFact]
    public void Different_default_schema_is_refused_naming_both_schemas()
    {
        using var s = new Startup();
        var reader = s.Owner.CreateReader(defaultSchema: "dbo");
        var ex = s.Fails(reader.ConnectionString, 3);
        Assert.Equal([$"Data source 'sqlserver': the read-only login's default schema is 'dbo', but the application's tables are in '{s.Owner.Name}'. Set it with: ALTER USER [{reader.Name}] WITH DEFAULT_SCHEMA = [{s.Owner.Name}];"],
            ex.Messages);
    }

    [SqlServerFact]
    public void Reader_login_starts_the_runtime()
    {
        using var s = new Startup();
        var reader = s.Owner.CreateReader();
        // The same start as the factory's, through RuntimeHost.Build: the checks pass and the app is built.
        Func<string, string?> env = n => n == "KARU_MODEL_COMMIT" ? RuntimeFactory.Commit
            : n == s.Variable ? s.Owner.ConnectionString
            : n == s.ReadVariable ? reader.ConnectionString
            : null;
        var app = RuntimeHost.Build(new RuntimeOptions(s.Folder, DataSource: SqlServerSqlReport.DataSource), TestSupport.Development(), null, env);
        app.DisposeAsync().AsTask().GetAwaiter().GetResult();
    }
}
