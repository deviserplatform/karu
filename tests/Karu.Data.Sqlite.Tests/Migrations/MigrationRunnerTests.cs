using Dapper;
using Karu.Data.Migrations;
using static Karu.Data.Sqlite.Tests.Migrations.MigrationTestSupport;

namespace Karu.Data.Sqlite.Tests.Migrations;

public class MigrationRunnerTests
{
    private static long Count(Workspace ws, string sql)
    {
        using var c = ws.Provider.Connections.Open();
        return c.ExecuteScalar<long>(sql);
    }

    [Fact]
    public void Fresh_migrate_creates_database_table_and_journal()
    {
        using var ws = new Workspace();
        ws.AddProductMigration();
        var r = new MigrationRunner(ws.Provider).Migrate(ws.SqliteDir);
        Assert.True(r.Succeeded);
        Assert.Equal(["0001_create_product.sql"], r.Applied);
        Assert.True(File.Exists(ws.DbPath));
        Assert.Equal(1, Count(ws, "SELECT COUNT(*) FROM sqlite_master WHERE name='catalogue_product'"));
        using var c = ws.Provider.Connections.Open();
        var row = c.QuerySingle<AppliedMigration>(ws.Provider.Journal.SelectApplied);
        Assert.Equal(Checksum.OfFile(Path.Combine(ws.SqliteDir, row.Name)), row.Checksum);
        Assert.EndsWith("Z", row.AppliedAt);
    }

    [Fact]
    public void Second_run_applies_nothing()
    {
        using var ws = new Workspace();
        ws.AddProductMigration();
        var runner = new MigrationRunner(ws.Provider);
        runner.Migrate(ws.SqliteDir);
        var r = runner.Migrate(ws.SqliteDir);
        Assert.True(r.Succeeded);
        Assert.Empty(r.Applied);
        Assert.Equal(1, Count(ws, "SELECT COUNT(*) FROM karu_migrations"));
    }

    [Fact]
    public void Hand_appended_insert_is_applied()
    {
        using var ws = new Workspace();
        ws.AddProductMigration();
        var path = Path.Combine(ws.SqliteDir, "0001_create_product.sql");
        File.AppendAllText(path, "\nINSERT INTO catalogue_product (sku,name,brand,category,price,warranty_months) VALUES ('S1','n','b','Audio',1.5,12);\n");
        Assert.True(new MigrationRunner(ws.Provider).Migrate(ws.SqliteDir).Succeeded);
        Assert.Equal(1, Count(ws, "SELECT COUNT(*) FROM catalogue_product WHERE sku='S1'"));
    }

    [Fact]
    public void Syntax_error_is_rolled_back_not_journalled_and_stops_the_run()
    {
        using var ws = new Workspace();
        ws.AddScript("0001_ok.sql", "CREATE TABLE a (id INTEGER PRIMARY KEY);");
        ws.AddScript("0002_bad.sql", "CREATE TABLE b (id INTEGER PRIMARY KEY);\nCREATE TABEL c (id INTEGER);");
        ws.AddScript("0003_never.sql", "CREATE TABLE d (id INTEGER PRIMARY KEY);");
        var r = new MigrationRunner(ws.Provider).Migrate(ws.SqliteDir);
        Assert.False(r.Succeeded);
        Assert.Equal("0002_bad.sql", r.Failure!.Script);
        Assert.Equal(["0001_ok.sql"], r.Applied);
        Assert.Equal(0, Count(ws, "SELECT COUNT(*) FROM sqlite_master WHERE name IN ('b','c','d')"));
        Assert.Equal(1, Count(ws, "SELECT COUNT(*) FROM karu_migrations"));
    }

    [Fact]
    public void Scripts_run_in_numeric_order()
    {
        using var ws = new Workspace();
        ws.AddScript("0010_second.sql", "INSERT INTO t VALUES (2);");
        ws.AddScript("0002_first.sql", "CREATE TABLE t (n INTEGER);\nINSERT INTO t VALUES (1);");
        var r = new MigrationRunner(ws.Provider).Migrate(ws.SqliteDir);
        Assert.Equal(["0002_first.sql", "0010_second.sql"], r.Applied);
    }

    [Fact]
    public void Journalled_script_without_file_applies_nothing_and_fails()
    {
        using var ws = new Workspace();
        ws.AddProductMigration();
        var runner = new MigrationRunner(ws.Provider);
        runner.Migrate(ws.SqliteDir); // journal lists 0001_create_product.sql
        File.Delete(Path.Combine(ws.SqliteDir, "0001_create_product.sql"));
        ws.AddScript("0001_create_catalogue.sql", "CREATE TABLE catalogue_category (id INTEGER PRIMARY KEY);");
        ws.AddScript("0002_more.sql", "CREATE TABLE more (id INTEGER PRIMARY KEY);");

        var r = runner.Migrate(ws.SqliteDir, ws.DbPath);

        Assert.False(r.Succeeded);
        Assert.Empty(r.Applied);
        Assert.Equal(MigrationFailureKind.UnknownScript, r.Failure!.Kind);
        Assert.Equal("0001_create_product.sql", r.Failure.Script);
        Assert.Equal(MigrationStatus.UnknownScriptMessage("0001_create_product.sql", ws.DbPath), r.Failure.Message);
        Assert.Contains("this database was built from other migration scripts", r.Failure.Message);
        Assert.Equal(0, Count(ws, "SELECT COUNT(*) FROM sqlite_master WHERE name IN ('catalogue_category','more')"));
        Assert.Equal(1, Count(ws, "SELECT COUNT(*) FROM karu_migrations"));
    }

    [Fact]
    public void Database_that_cannot_be_opened_fails_cleanly()
    {
        using var ws = new Workspace();
        ws.AddProductMigration();
        Directory.CreateDirectory(ws.DbPath); // a folder where the file should be: open fails
        var r = new MigrationRunner(ws.Provider).Migrate(ws.SqliteDir, ws.DbPath, "default");
        Assert.False(r.Succeeded);
        Assert.Equal(MigrationFailureKind.Unreachable, r.Failure!.Kind);
        Assert.StartsWith("Data source 'default' cannot be reached: ", r.Failure.Message);
    }
}
