using System.Reflection;
using Karu.Model.Diagnostics;
using Karu.Model.Yaml;

namespace Karu.Model.Tests;

/// <summary>Loading part of add-storage-mapping group 1: infra/storage/*.yaml files, KARU714, KARU604 and the new codes.
/// The fixtures storage-* pin the exact diagnostics in their expected.txt.</summary>
public class StorageLoadingTests
{
    static string Fixture(string name) => Path.Combine(TestPaths.Fixtures, name);

    [Fact]
    public void Storage_file_of_a_feature_loads_with_no_diagnostics()
    {
        var loaded = ModelLoader.Load(Fixture("storage-valid"));
        PlatformSchemaTestSupport.AssertOnlyPlatformSchemaWarning(loaded.Diagnostics);
        Assert.Equal(["infra/storage/sales.yaml"], loaded.Storage.Select(f => f.Path));
        Assert.IsType<YMap>(loaded.Storage[0].Root);
    }

    [Fact]
    public void Storage_file_of_an_unknown_feature_is_KARU714_at_the_file()
    {
        var loaded = ModelLoader.Load(Fixture("storage-unknown-feature"));
        var d = Assert.Single(loaded.Diagnostics.WithoutPlatformSchemaWarning());
        Assert.Equal((Codes.StorageFile, Severity.Error, "infra/storage/billing.yaml", 1, 1), (d.Code, d.Severity, d.File, d.Line, d.Col));
        Assert.StartsWith("'billing' is not a feature listed in app.yaml", d.Message);
        Assert.Equal(["infra/storage/billing.yaml", "infra/storage/sales.yaml"], loaded.Storage.Select(f => f.Path));
    }

    [Fact]
    public void A_file_that_is_not_yaml_in_the_storage_folder_is_a_KARU604_warning()
    {
        var loaded = ModelLoader.Load(Fixture("storage-stray-file"));
        var d = Assert.Single(loaded.Diagnostics.WithoutPlatformSchemaWarning());
        Assert.Equal((Codes.StrayFile, Severity.Warning, "infra/storage/notes.txt"), (d.Code, d.Severity, d.File));
        Assert.False(loaded.HasErrors);
        Assert.Single(loaded.Storage);
    }

    [Fact]
    public void A_subfolder_of_the_storage_folder_is_ignored()
    {
        var dir = Path.Combine(Path.GetTempPath(), "karu-storage-" + Guid.NewGuid().ToString("N"));
        try
        {
            foreach (var file in Directory.GetFiles(Fixture("storage-valid"), "*", SearchOption.AllDirectories))
            {
                var to = Path.Combine(dir, Path.GetRelativePath(Fixture("storage-valid"), file));
                Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                File.Copy(file, to);
            }
            Directory.CreateDirectory(Path.Combine(dir, "infra", "storage", "old"));
            File.WriteAllText(Path.Combine(dir, "infra", "storage", "old", "billing.yaml"), "entities: {}\n");
            var loaded = ModelLoader.Load(dir);
            PlatformSchemaTestSupport.AssertOnlyPlatformSchemaWarning(loaded.Diagnostics);
            Assert.Single(loaded.Storage);
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }

    [Fact]
    public void No_storage_folder_loads_as_before()
    {
        var pilot = Path.GetFullPath(Path.Combine(TestPaths.Schemas, "..", "samples", "backoffice"));
        Assert.False(Directory.Exists(Path.Combine(pilot, "infra", "storage")));
        var loaded = ModelLoader.Load(pilot);
        Assert.Empty(loaded.Diagnostics);
        Assert.Empty(loaded.Storage);
        Assert.Empty(MetamodelBuilder.Build(pilot).Diagnostics);
        // The snapshot and the product metadata are compared with their committed files in
        // Karu.Cli.Tests (StorageNoFolderTests) and Karu.Ui.Tests (DefaultUiTests).
    }

    [Theory]
    [InlineData(nameof(Codes.StorageFile), "KARU714")]
    [InlineData(nameof(Codes.StorageBinding), "KARU715")]
    [InlineData(nameof(Codes.StorageIncomplete), "KARU716")]
    [InlineData(nameof(Codes.MappedName), "KARU717")]
    [InlineData(nameof(Codes.ColumnTwice), "KARU718")]
    [InlineData(nameof(Codes.TableTwice), "KARU719")]
    [InlineData(nameof(Codes.StorageDialect), "KARU720")]
    [InlineData(nameof(Codes.KeyGeneration), "KARU721")]
    [InlineData(nameof(Codes.ManagedOverride), "KARU722")]
    [InlineData(nameof(Codes.ReadOnlyWrite), "KARU723")]
    [InlineData(nameof(Codes.DeleteStrategy), "KARU724")]
    public void Every_new_code_has_its_value_and_a_doc_comment(string name, string value)
    {
        var field = typeof(Codes).GetField(name, BindingFlags.Public | BindingFlags.Static)!;
        Assert.Equal(value, field.GetRawConstantValue());
        // The XML documentation is not in the assembly: read it from the source.
        var source = File.ReadAllText(Path.Combine(TestPaths.Schemas, "..", "src", "Karu.Model", "Diagnostics", "Codes.cs"));
        var at = source.IndexOf($"public const string {name} = \"{value}\";", StringComparison.Ordinal);
        Assert.True(at > 0);
        var before = source[..at].TrimEnd().Split('\n')[^1].TrimStart();
        Assert.StartsWith("///", before);
    }
}
