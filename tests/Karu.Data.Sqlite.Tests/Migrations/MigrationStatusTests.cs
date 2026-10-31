using Karu.Data.Migrations;
using static Karu.Data.Sqlite.Tests.Migrations.MigrationTestSupport;

namespace Karu.Data.Sqlite.Tests.Migrations;

public class MigrationStatusTests
{
    private static IReadOnlyList<MigrationProblem> Check(Workspace ws, ModelSnapshot? model = null) =>
        MigrationStatus.Check(ws.Provider, ws.DbPath, ws.SqliteDir, ws.SnapshotPath, model ?? ProductSnapshot());

    [Fact]
    public void Migrated_database_with_matching_snapshot_has_no_problems()
    {
        using var ws = new Workspace();
        ws.AddProductMigration();
        new MigrationRunner(ws.Provider).Migrate(ws.SqliteDir);
        Assert.Empty(Check(ws));
    }

    [Fact]
    public void Snapshot_of_another_format_reports_regenerate_and_recreate()
    {
        using var ws = new Workspace();
        ws.AddProductMigration();
        new MigrationRunner(ws.Provider).Migrate(ws.SqliteDir);
        File.WriteAllText(ws.SnapshotPath, "{\n  \"formatVersion\": 1,\n  \"tables\": []\n}\n");
        var p = Assert.Single(Check(ws));
        Assert.Equal(MigrationProblemKind.SnapshotFormat, p.Kind);
        Assert.Equal(SnapshotFormatException.Text(1), p.Message);
    }

    [Fact]
    public void Unapplied_script_is_reported_by_name()
    {
        using var ws = new Workspace();
        ws.AddProductMigration();
        new MigrationRunner(ws.Provider).Migrate(ws.SqliteDir); // create the file, then empty the journal
        using (var c = ws.Provider.Connections.Open()) TestSupport.Exec(c, "DELETE FROM karu_migrations");
        var p = Assert.Single(Check(ws));
        Assert.Equal(MigrationProblemKind.PendingScript, p.Kind);
        Assert.Contains("0001_create_product.sql", p.Message);
        Assert.Contains("karu migrate", p.Message);
    }

    [Fact]
    public void Existing_database_without_journal_table_reports_pending()
    {
        using var ws = new Workspace();
        ws.AddProductMigration();
        using (var c = ws.Provider.Connections.Open()) TestSupport.Exec(c, "CREATE TABLE x (id INTEGER)");
        Assert.Contains(Check(ws), p => p.Kind == MigrationProblemKind.PendingScript);
    }

    [Fact]
    public void Model_changed_without_migration_reports_snapshot_mismatch()
    {
        using var ws = new Workspace();
        ws.AddProductMigration();
        new MigrationRunner(ws.Provider).Migrate(ws.SqliteDir);
        var changed = Karu.Metamodel.FieldType.String;
        var product = new Karu.Metamodel.EntityDef("catalogue", "Product",
            [.. TestSupport.Product().DeclaredFields, TestSupport.Field("ean", changed)]);
        var p = Assert.Single(Check(ws, ModelSnapshot.From([product])));
        Assert.Equal(MigrationProblemKind.SnapshotMismatch, p.Kind);
        Assert.Contains("karu migrations add", p.Message);
    }

    [Fact]
    public void Edited_applied_script_reports_changed_checksum()
    {
        using var ws = new Workspace();
        ws.AddProductMigration();
        new MigrationRunner(ws.Provider).Migrate(ws.SqliteDir);
        File.AppendAllText(Path.Combine(ws.SqliteDir, "0001_create_product.sql"), "\n-- edited later\n");
        var p = Assert.Single(Check(ws));
        Assert.Equal(MigrationProblemKind.ChangedChecksum, p.Kind);
        Assert.Contains("0001_create_product.sql", p.Message);
    }

    [Fact]
    public void Crlf_checkout_of_applied_script_is_not_drift()
    {
        using var ws = new Workspace();
        ws.AddProductMigration();
        new MigrationRunner(ws.Provider).Migrate(ws.SqliteDir);
        var path = Path.Combine(ws.SqliteDir, "0001_create_product.sql");
        File.WriteAllText(path, File.ReadAllText(path).Replace("\n", "\r\n"));
        Assert.Empty(Check(ws));
    }

    [Fact]
    public void Missing_database_file_is_reported_and_not_created()
    {
        using var ws = new Workspace();
        ws.AddProductMigration();
        var p = Assert.Single(Check(ws));
        Assert.Equal(MigrationProblemKind.MissingDatabase, p.Kind);
        Assert.Contains("karu migrate", p.Message);
        Assert.False(File.Exists(ws.DbPath));
    }

    [Fact]
    public void Journalled_script_without_file_reports_unknown_script()
    {
        using var ws = new Workspace();
        ws.AddProductMigration();
        new MigrationRunner(ws.Provider).Migrate(ws.SqliteDir); // journal lists 0001_create_product.sql
        var product = Path.Combine(ws.SqliteDir, "0001_create_product.sql");
        File.Move(product, Path.Combine(ws.SqliteDir, "0001_create_catalogue.sql"));
        var problems = Check(ws);
        var p = Assert.Single(problems, p => p.Kind == MigrationProblemKind.UnknownScript);
        Assert.Contains("0001_create_product.sql", p.Message);
        Assert.Contains("this database was built from other migration scripts", p.Message);
        Assert.Contains($"delete {ws.DbPath} and run `karu migrate`", p.Message);
        Assert.Contains(problems, p => p.Kind == MigrationProblemKind.PendingScript && p.Message.Contains("0001_create_catalogue.sql"));
    }

    [Fact]
    public void Unknown_script_message_is_dialect_aware()
    {
        Assert.Equal(MigrationStatus.UnknownScriptMessage("0001_create_product.sql", "/db/app.db"),
            MigrationStatus.UnknownScriptMessage("0001_create_product.sql", "/db/app.db", "sqlite"));
        Assert.Equal(
            "Migration 0001_create_product.sql is recorded in the database but is not in the migrations folder: this database was built " +
            "from other migration scripts; in development delete /db/app.db and run `karu migrate`.",
            MigrationStatus.UnknownScriptMessage("0001_create_product.sql", "/db/app.db", "sqlite"));
        Assert.Equal(
            "Migration 0001_create_product.sql is recorded in the database but is not in the migrations folder: this database was built " +
            "from other migration scripts; in development drop and recreate the database and run `karu migrate`.",
            MigrationStatus.UnknownScriptMessage("0001_create_product.sql", null, "postgresql"));
    }

    [Fact]
    public void Unreachable_message_names_the_data_source()
    {
        Assert.Equal("Data source 'postgres' cannot be reached: Failed to connect",
            MigrationStatus.UnreachableMessage("postgres", new TimeoutException("Failed to connect")));
        Assert.StartsWith("Data source 'default' cannot be reached: ", MigrationStatus.UnreachableMessage(null, new TimeoutException("x")));
    }

    [Fact]
    public void Sqlite_database_that_cannot_be_opened_is_unreachable_and_skips_the_journal()
    {
        using var ws = new Workspace();
        ws.AddProductMigration();
        var noFolder = new SqliteProvider(Path.Combine(ws.Root, "no-such-folder", "app.db")); // open fails
        var problems = MigrationStatus.Check(noFolder, null, ws.SqliteDir, ws.SnapshotPath, ProductSnapshot(), "default");
        var p = Assert.Single(problems);
        Assert.Equal(MigrationProblemKind.Unreachable, p.Kind);
        Assert.StartsWith("Data source 'default' cannot be reached: ", p.Message);
    }
}
