using Karu.Model;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Karu.Runtime.Tests;

/// <summary>
/// add-sql-queries task 8.3: the startup column check (sql-queries "Result columns checked at startup"; design D11) on
/// temp copies of fixtures/sql-report. Exit 2 with KARU713 at the query's <c>columns</c> in <c>catalogue.app.yaml</c>,
/// naming the .sql file; a model without sql queries starts as before.
/// </summary>
public class SqlStartupTests
{
    private const string AppFile = "features/catalogue/catalogue.app.yaml";

    private static Func<string, string?> Env(string? pgVariable = null, string? pg = null) => n =>
        n == "KARU_MODEL_COMMIT" ? RuntimeFactory.Commit : n == pgVariable ? pg : null;

    private static void Replace(string file, string from, string to)
    {
        var text = File.ReadAllText(file);
        Assert.Contains(from, text);
        File.WriteAllText(file, text.Replace(from, to));
    }

    /// <summary>A migrated SQLite copy of sql-report edited by <paramref name="prepare"/>; the caller deletes it.</summary>
    private static string Copy(Action<string>? prepare = null)
    {
        var folder = TestSupport.CopyFixture("sql-report", prepare);
        TestSupport.Migrate(folder);
        return folder;
    }

    private static void Cleanup(string folder)
    {
        try { Directory.Delete(Path.GetDirectoryName(folder)!, true); } catch (IOException) { }
    }

    private static RuntimeStartupException Fails(string folder, string? dataSource = null, Func<string, string?>? env = null)
    {
        var ex = Assert.Throws<RuntimeStartupException>(() =>
            RuntimeHost.Build(new RuntimeOptions(folder, DataSource: dataSource), TestSupport.Development(), null, env ?? Env()));
        return ex;
    }

    /// <summary>The 1-based line of the <c>columns:</c> key of <paramref name="query"/> in the application file.</summary>
    private static int ColumnsLine(string folder, string query)
    {
        var lines = File.ReadAllLines(Path.Combine(folder, AppFile));
        var start = Array.FindIndex(lines, l => l == $"  {query}:");
        Assert.True(start >= 0);
        var offset = Array.FindIndex(lines, start, l => l.StartsWith("    columns:", StringComparison.Ordinal));
        return offset + 1;
    }

    [Fact]
    public void Column_renamed_in_the_file_stops_startup_with_KARU713_at_the_columns_line()
    {
        var folder = Copy(m => Replace(Path.Combine(m, "features", "catalogue", "BrandSummary.sqlite.sql"), "count(p.id) as products", "count(p.id) as productCount"));
        try
        {
            var ex = Fails(folder);
            Assert.Equal(2, ex.ExitCode);
            var line = ColumnsLine(folder, "BrandSummary");
            Assert.Equal(2, ex.Messages.Count);
            Assert.Equal(
                $"{AppFile}:{line}:5: error KARU713: sql query 'BrandSummary': features/catalogue/BrandSummary.sqlite.sql returns different columns than declared: missing 'products'; undeclared 'productCount'",
                ex.Messages[0]);
            Assert.Equal("model has errors; fix them (see `karu validate`) before starting the runtime", ex.Messages[1]);
        }
        finally { Cleanup(folder); }
    }

    [Fact]
    public void Statement_the_database_cannot_prepare_stops_startup_and_every_problem_is_listed()
    {
        var folder = Copy(m =>
        {
            Replace(Path.Combine(m, "features", "catalogue", "BrandNames.sqlite.sql"), "from catalogue_brand b", "from catalogue_brandz b");
            Replace(Path.Combine(m, "features", "catalogue", "BrandCount.sqlite.sql"), "as brands", "as total");
        });
        try
        {
            var ex = Fails(folder);
            Assert.Equal(2, ex.ExitCode);
            Assert.Equal(3, ex.Messages.Count);
            Assert.StartsWith($"{AppFile}:{ColumnsLine(folder, "BrandNames")}:5: error KARU713: sql query 'BrandNames': the database cannot prepare features/catalogue/BrandNames.sqlite.sql: ", ex.Messages[0]);
            Assert.Contains("catalogue_brandz", ex.Messages[0]);
            Assert.StartsWith($"{AppFile}:{ColumnsLine(folder, "BrandCount")}:5: error KARU713: sql query 'BrandCount': features/catalogue/BrandCount.sqlite.sql returns different columns than declared: missing 'brands'; undeclared 'total'", ex.Messages[1]);
        }
        finally { Cleanup(folder); }
    }

    [Fact]
    public async Task A_file_that_fails_only_when_run_does_not_stop_startup()
    {
        var folder = Copy(SqlReportData.MakeFailAtRun);
        try
        {
            var logs = new CapturingLoggerProvider();
            await using var app = RuntimeHost.Build(new RuntimeOptions(folder), TestSupport.Development(), b => b.AddProvider(logs), Env());
            await app.StartAsync();
            await app.StopAsync();
            Assert.DoesNotContain(logs.Messages, m => m.Contains("KARU713", StringComparison.Ordinal) || m.Contains("Sql query", StringComparison.Ordinal));
        }
        finally { Cleanup(folder); }
    }

    [Fact]
    public async Task A_model_without_sql_queries_starts_as_before()
    {
        var folder = TestSupport.CopyFixture("catalogue-access");
        try
        {
            TestSupport.Migrate(folder);
            var logs = new CapturingLoggerProvider();
            await using var app = RuntimeHost.Build(new RuntimeOptions(folder), TestSupport.Development(), b => b.AddProvider(logs), Env());
            await app.StartAsync();
            await app.StopAsync();
            Assert.DoesNotContain(logs.Messages, m => m.Contains("KARU713", StringComparison.Ordinal));
        }
        finally { Cleanup(folder); }
    }

    [Fact]
    public void Positions_find_the_columns_key_of_the_query()
    {
        var folder = TestSupport.CopyFixture("sql-report");
        try
        {
            var loaded = ModelLoader.Load(folder, Karu.Data.Providers.DataSources.Known);
            Assert.Equal((AppFile, ColumnsLine(folder, "BrandNames"), 5), SqlQueryPositions.ColumnsAt(loaded, "catalogue", "BrandNames"));
            Assert.Equal((AppFile, 1, 1), SqlQueryPositions.ColumnsAt(loaded, "catalogue", "Missing"));
            Assert.Equal(("features/nope/nope.app.yaml", 1, 1), SqlQueryPositions.ColumnsAt(loaded, "nope", "X"));
        }
        finally { Cleanup(folder); }
    }

    [PostgresFact]
    public void Folded_alias_on_PostgreSQL_stops_startup_suggesting_the_quoted_alias()
    {
        var variable = TestSupport.NewConnectionVariable();
        var folder = TestSupport.CopyFixture("sql-report", m =>
        {
            Replace(Path.Combine(m, "infra", "datasources.yaml"), "KARU_POSTGRES_CONNECTION", variable);
            Replace(Path.Combine(m, "features", "catalogue", "BrandSummary.postgresql.sql"), "as \"averagePrice\"", "as averagePrice");
        });
        using var schema = new PgSchema();
        try
        {
            TestSupport.MigratePostgres(folder, schema.ConnectionString);
            var ex = Fails(folder, "postgres", Env(variable, schema.ConnectionString));
            Assert.Equal(2, ex.ExitCode);
            Assert.Equal(2, ex.Messages.Count);
            var line = ex.Messages[0];
            Assert.StartsWith($"{AppFile}:{ColumnsLine(folder, "BrandSummary")}:5: error KARU713: sql query 'BrandSummary': features/catalogue/BrandSummary.postgresql.sql returns different columns than declared:", line);
            Assert.Contains("'averageprice' differs from 'averagePrice' only in case", line);
            Assert.Contains("AS \\\"averagePrice\\\"".Replace("\\\"", "\""), line);
        }
        finally { Cleanup(folder); }
    }

    [PostgresFact]
    public void PostgreSQL_statement_that_cannot_be_prepared_names_the_file_and_line()
    {
        var variable = TestSupport.NewConnectionVariable();
        var folder = TestSupport.CopyFixture("sql-report", m =>
        {
            Replace(Path.Combine(m, "infra", "datasources.yaml"), "KARU_POSTGRES_CONNECTION", variable);
            Replace(Path.Combine(m, "features", "catalogue", "BrandNames.postgresql.sql"), "where b.deleted_at", "where b.deleted_zzz");
        });
        using var schema = new PgSchema();
        try
        {
            TestSupport.MigratePostgres(folder, schema.ConnectionString);
            var ex = Fails(folder, "postgres", Env(variable, schema.ConnectionString));
            Assert.Equal(2, ex.ExitCode);
            Assert.StartsWith($"{AppFile}:{ColumnsLine(folder, "BrandNames")}:5: error KARU713: sql query 'BrandNames': the database cannot prepare features/catalogue/BrandNames.postgresql.sql: ", ex.Messages[0]);
            Assert.Contains("(at features/catalogue/BrandNames.postgresql.sql:3)", ex.Messages[0]);
        }
        finally { Cleanup(folder); }
    }
}
