using Karu.Cli;

namespace Karu.Cli.Tests;

/// <summary>add-record-keys tasks 5.1 and 5.3 at the command layer: <c>migrations check</c> on the backoffice sample reports
/// nothing, and a committed snapshot whose id differs from the model's is refused by <c>migrations add</c> and
/// <c>migrations check</c> with the D5 message and without a new script. The model has the default id, so the snapshot is
/// edited to carry the other key (YAML <c>id:</c> belongs to add-record-keys group 4).</summary>
[Collection(CliCollection.Name)]
public sealed class DeclaredIdMigrationTests : IDisposable
{
    readonly string _tmp = Path.Combine(Path.GetTempPath(), "karu-cli-declaredid-" + Guid.NewGuid().ToString("N"));
    readonly string? _selection = Environment.GetEnvironmentVariable("KARU_DATASOURCE");

    public DeclaredIdMigrationTests()
    {
        Directory.CreateDirectory(_tmp);
        Environment.SetEnvironmentVariable("KARU_DATASOURCE", null);
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("KARU_DATASOURCE", _selection);
        try { Directory.Delete(_tmp, true); } catch (IOException) { }
    }

    static (int Code, string Out, string Err) Run(params string[] args) => MigrationsCheckCommandTests.Run(args);

    [Fact]
    public void Check_on_the_backoffice_sample_reports_nothing()
    {
        var r = Run("migrations", "check", MigrationsCheckCommandTests.SamplePath());
        Assert.Equal((0, "migrations match the model\n", ""), (r.Code, r.Out.Replace("\r\n", "\n"), r.Err));
    }

    string WriteShop()
    {
        var root = Path.Combine(_tmp, "shop");
        Directory.CreateDirectory(Path.Combine(root, "features", "shop"));
        Directory.CreateDirectory(Path.Combine(root, "infra"));
        File.WriteAllText(Path.Combine(root, "app.yaml"), "schemaVersion: 1\nname: shop\nlabel: Shop\nfeatures: [shop]\n");
        File.WriteAllText(Path.Combine(root, "features", "shop", "shop.app.yaml"), "entities:\n  Item:\n    fields:\n      code: { type: string, required: true }\n");
        File.WriteAllText(Path.Combine(root, "infra", "datasources.yaml"), "default: { dialect: sqlite, file: data/shop.db }\n");
        Assert.Equal(0, Run("migrations", "add", root).Code);
        return root;
    }

    static string Tree(string root) =>
        string.Join("\n", Directory.EnumerateFiles(Path.Combine(root, "migrations"), "*", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(root, f) + ":" + File.ReadAllText(f).GetHashCode()).Order(StringComparer.Ordinal));

    [Theory]
    [InlineData(", \"key\": \"uuid\"", "uuid")]
    [InlineData(", \"assigned\": true", "int (assigned)")]
    [InlineData(", \"key\": \"string\", \"assigned\": true, \"max\": 20", "string (assigned, max 20)")]
    public void A_changed_id_is_refused_by_add_and_check_and_no_script_is_written(string idProperties, string old)
    {
        var root = WriteShop();
        var snapshot = Path.Combine(root, "migrations", "model-snapshot.json");
        var text = File.ReadAllText(snapshot);
        const string idEnd = "\"precision\": 0, \"scale\": 0, \"references\": null }";
        var at = text.IndexOf("\"name\": \"id\"", StringComparison.Ordinal);
        var end = text.IndexOf(idEnd, at, StringComparison.Ordinal);
        Assert.True(at > 0 && end > at);
        File.WriteAllText(snapshot, text.Insert(end + idEnd.Length - 2, idProperties));
        var before = Tree(root);
        var message = $"Changing the id of Shop.Item ({old} to int) needs a reviewed data migration; Karu does not generate it.";

        var add = Run("migrations", "add", root);
        Assert.Equal(1, add.Code);
        Assert.Contains("unsupported schema changes:", add.Err);
        Assert.Contains(message, add.Err);
        Assert.Equal(before, Tree(root));

        var check = Run("migrations", "check", root);
        Assert.Equal(1, check.Code);
        Assert.Contains(message, check.Err);
        Assert.Equal(before, Tree(root));
    }

    [Theory]
    [InlineData("", "    id: uuid\n", "int to uuid")]
    [InlineData("    id: { type: string, assigned: true, max: 20 }\n", "    id: { type: string, assigned: true, max: 30 }\n",
        "string (assigned, max 20) to string (assigned, max 30)")]
    public void A_changed_id_in_the_model_is_refused_by_add_and_check(string oldId, string newId, string change)
    {
        var root = WriteShop();
        var app = Path.Combine(root, "features", "shop", "shop.app.yaml");
        const string fields = "entities:\n  Item:\n    fields:\n      code: { type: string, required: true }\n";
        string Model(string id) => fields.Replace("  Item:\n", "  Item:\n" + id);
        if (oldId != "")
        {
            // Start again from a first migration with the old id.
            Directory.Delete(Path.Combine(root, "migrations"), true);
            File.WriteAllText(app, Model(oldId));
            Assert.Equal(0, Run("migrations", "add", root).Code);
        }
        File.WriteAllText(app, Model(newId));
        var before = Tree(root);
        var message = $"Changing the id of Shop.Item ({change}) needs a reviewed data migration; Karu does not generate it.";

        var add = Run("migrations", "add", root);
        Assert.Equal(1, add.Code);
        Assert.Contains("unsupported schema changes:", add.Err);
        Assert.Contains(message, add.Err);
        Assert.Equal(before, Tree(root));

        var check = Run("migrations", "check", root);
        Assert.Equal(1, check.Code);
        Assert.Contains(message, check.Err);
        Assert.Equal(before, Tree(root));
    }
}
