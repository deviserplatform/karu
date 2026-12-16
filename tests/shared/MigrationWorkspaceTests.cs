using Karu.Data.Migrations;

namespace Karu.Tests;

public class MigrationWorkspaceTests
{
    [DbFact]
    public void AddProductMigration_followed_by_the_runner_creates_catalogue_product()
    {
        using var ws = new MigrationWorkspace();
        ws.AddProductMigration();
        Assert.True(File.Exists(ws.SnapshotPath));
        Assert.True(new MigrationRunner(ws.Provider).Migrate(ws.ScriptsDir).Succeeded);
        using var c = ws.Provider.Connections.Open();
        Assert.Equal(0L, Convert.ToInt64(TestSupport.Scalar(c, "SELECT COUNT(*) FROM catalogue_product")));
    }

    [DbFact]
    public void AddScript_writes_into_the_dialect_folder_and_dispose_removes_the_root()
    {
        var ws = new MigrationWorkspace();
        var path = ws.AddScript("0001_x.sql", "SELECT 1;");
        Assert.Equal(Path.Combine(ws.Root, "migrations", Dialect.Name, "0001_x.sql"), path);
        Assert.True(File.Exists(path));
        ws.Dispose();
        Assert.False(Directory.Exists(ws.Root));
    }
}
