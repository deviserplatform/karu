using Karu.Data.Migrations;
using Karu.Model;

namespace Karu.Cli.Tests;

/// <summary>add-storage-mapping "No storage folder": the pilot model, which has no infra/storage folder, still produces the
/// committed migration snapshot byte for byte.</summary>
public class StorageNoFolderTests
{
    [Fact]
    public void The_pilot_snapshot_equals_the_committed_snapshot()
    {
        var pilot = MigrationsCheckCommandTests.SamplePath();
        Assert.False(Directory.Exists(Path.Combine(pilot, "infra", "storage")));
        var result = MetamodelBuilder.Build(pilot);
        Assert.Empty(result.Diagnostics);
        var committed = File.ReadAllText(Path.Combine(pilot, "migrations", "model-snapshot.json")).ReplaceLineEndings("\n");
        Assert.Equal(committed, ModelSnapshot.From(result.Model!.Entities).ToJson().ReplaceLineEndings("\n"));
    }
}
