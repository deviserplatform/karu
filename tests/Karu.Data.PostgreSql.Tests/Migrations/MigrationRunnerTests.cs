using Dapper;
using Karu.Data.Migrations;
using static Karu.Data.PostgreSql.Tests.Migrations.MigrationTestSupport;

namespace Karu.Data.PostgreSql.Tests.Migrations;

/// <summary>Port of the SQLite MigrationRunnerTests on a fresh PostgreSQL schema per test.</summary>
public class MigrationRunnerTests
{
    private static long Count(Workspace ws, string sql)
    {
        using var c = ws.Provider.Connections.Open();
        return c.ExecuteScalar<long>(sql);
    }

    private static long Tables(Workspace ws, params string[] names) =>
        Count(ws, "SELECT COUNT(*) FROM information_schema.tables WHERE table_schema = current_schema() AND table_name IN ("
            + string.Join(", ", names.Select(n => $"'{n}'")) + ")");

    [PostgresFact]
    public void Fresh_migrate_creates_table_and_journal()
    {
        using var ws = new Workspace();
        ws.AddProductMigration();
        var r = new MigrationRunner(ws.Provider).Migrate(ws.PostgreSqlDir);
        Assert.True(r.Succeeded, r.Failure?.Message);
        Assert.Equal(["0001_create_product.sql"], r.Applied);
        Assert.Equal(1, Tables(ws, "catalogue_product"));
        Assert.Equal(1, Count(ws,
            "SELECT COUNT(*) FROM pg_indexes WHERE schemaname = current_schema() AND indexname = 'ux_catalogue_product_sku'"));
        using var c = ws.Provider.Connections.Open();
        var row = c.QuerySingle<AppliedMigration>(ws.Provider.Journal.SelectApplied);
        Assert.Equal("0001_create_product.sql", row.Name);
        Assert.Equal(Checksum.OfFile(Path.Combine(ws.PostgreSqlDir, row.Name)), row.Checksum);
        Assert.EndsWith("Z", row.AppliedAt);
    }

    [PostgresFact]
    public void Second_run_applies_nothing()
    {
        using var ws = new Workspace();
        ws.AddProductMigration();
        var runner = new MigrationRunner(ws.Provider);
        Assert.True(runner.Migrate(ws.PostgreSqlDir).Succeeded);
        var r = runner.Migrate(ws.PostgreSqlDir);
        Assert.True(r.Succeeded);
        Assert.Empty(r.Applied);
        Assert.Equal(1, Count(ws, "SELECT COUNT(*) FROM karu_migrations"));
    }

    [PostgresFact]
    public void Hand_appended_insert_is_applied()
    {
        using var ws = new Workspace();
        ws.AddProductMigration();
        var path = Path.Combine(ws.PostgreSqlDir, "0001_create_product.sql");
        File.AppendAllText(path, "\nINSERT INTO catalogue_product (sku,name,brand,category,price,warranty_months) VALUES ('S1','n','b','Audio',1.5,12);\n");
        var r = new MigrationRunner(ws.Provider).Migrate(ws.PostgreSqlDir);
        Assert.True(r.Succeeded, r.Failure?.Message);
        Assert.Equal(1, Count(ws, "SELECT COUNT(*) FROM catalogue_product WHERE sku='S1'"));
        using var c = ws.Provider.Connections.Open();
        Assert.Equal(Checksum.OfFile(path), c.QuerySingle<AppliedMigration>(ws.Provider.Journal.SelectApplied).Checksum);
    }

    [PostgresFact]
    public void Syntax_error_is_rolled_back_not_journalled_and_stops_the_run()
    {
        using var ws = new Workspace();
        ws.AddScript("0001_ok.sql", "CREATE TABLE a (id INTEGER PRIMARY KEY);");
        ws.AddScript("0002_bad.sql", "CREATE TABLE b (id INTEGER PRIMARY KEY);\nCREATE TABEL c (id INTEGER);");
        ws.AddScript("0003_never.sql", "CREATE TABLE d (id INTEGER PRIMARY KEY);");
        var r = new MigrationRunner(ws.Provider).Migrate(ws.PostgreSqlDir);
        Assert.False(r.Succeeded);
        Assert.Equal("0002_bad.sql", r.Failure!.Script);
        Assert.Equal(MigrationFailureKind.ScriptFailed, r.Failure.Kind);
        Assert.Equal(["0001_ok.sql"], r.Applied);
        Assert.Equal(1, Tables(ws, "a"));
        Assert.Equal(0, Tables(ws, "b", "c", "d"));
        Assert.Equal(1, Count(ws, "SELECT COUNT(*) FROM karu_migrations"));
    }

    [PostgresFact]
    public void Scripts_run_in_numeric_order()
    {
        using var ws = new Workspace();
        ws.AddScript("0010_second.sql", "INSERT INTO t VALUES (2);");
        ws.AddScript("0002_first.sql", "CREATE TABLE t (n INTEGER);\nINSERT INTO t VALUES (1);");
        var r = new MigrationRunner(ws.Provider).Migrate(ws.PostgreSqlDir);
        Assert.Equal(["0002_first.sql", "0010_second.sql"], r.Applied);
        Assert.Equal(2, Count(ws, "SELECT COUNT(*) FROM t"));
    }

    [PostgresFact]
    public void Journalled_script_without_file_applies_nothing_and_fails()
    {
        using var ws = new Workspace();
        ws.AddProductMigration();
        var runner = new MigrationRunner(ws.Provider);
        Assert.True(runner.Migrate(ws.PostgreSqlDir).Succeeded); // journal lists 0001_create_product.sql
        File.Delete(Path.Combine(ws.PostgreSqlDir, "0001_create_product.sql"));
        ws.AddScript("0001_create_catalogue.sql", "CREATE TABLE catalogue_category (id bigint PRIMARY KEY);");
        ws.AddScript("0002_more.sql", "CREATE TABLE more (id bigint PRIMARY KEY);");

        var r = runner.Migrate(ws.PostgreSqlDir);

        Assert.False(r.Succeeded);
        Assert.Empty(r.Applied);
        Assert.Equal(MigrationFailureKind.UnknownScript, r.Failure!.Kind);
        Assert.Equal("0001_create_product.sql", r.Failure.Script);
        Assert.Contains("0001_create_product.sql", r.Failure.Message);
        Assert.Equal(0, Tables(ws, "catalogue_category", "more"));
        Assert.Equal(1, Count(ws, "SELECT COUNT(*) FROM karu_migrations"));
    }
}
