using Karu.Cli;

namespace Karu.Cli.Tests;

/// <summary>add-reference-snapshot "Same column as before": a migrated model whose ordinary field becomes a snapshot of the
/// same type needs no migration, and one whose source type differs does (both dialects).</summary>
[Collection(CliCollection.Name)]
public sealed class SnapshotMigrationTests : IDisposable
{
    const string Catalogue = """
        entities:
          Product:
            fields:
              sku: { type: string, max: 40, required: true, unique: true }
              name: { type: string, max: 120, required: true }
        """;

    const string Sales = """
        entities:
          Order:
            aggregate: true
            fields:
              note: string?
            children:
              lines: { entity: OrderLine, key: product }
          OrderLine:
            fields:
              product: { ref: Catalogue.Product, required: true }
              sku: { type: string, max: 40, required: true }
              name: { type: string, max: 120 }
        """;

    readonly string _tmp = Path.Combine(Path.GetTempPath(), "karu-cli-snapshot-" + Guid.NewGuid().ToString("N"));
    readonly string? _selection = Environment.GetEnvironmentVariable("KARU_DATASOURCE");

    public SnapshotMigrationTests()
    {
        Directory.CreateDirectory(Path.Combine(_tmp, "infra"));
        Environment.SetEnvironmentVariable("KARU_DATASOURCE", null);
        File.WriteAllText(Path.Combine(_tmp, "app.yaml"), "schemaVersion: 1\nname: shop\nlabel: Shop\nfeatures: [catalogue, sales]\n");
        File.WriteAllText(Path.Combine(_tmp, "infra", "datasources.yaml"),
            "default: { dialect: sqlite, file: data/shop.db }\npostgres: { dialect: postgresql, connectionEnv: KARU_POSTGRES_CONNECTION }\n");
        Write("catalogue", Catalogue);
        Write("sales", Sales);
        var add = Run("migrations", "add", _tmp);
        Assert.True(add.Code == 0, add.Out + add.Err);
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("KARU_DATASOURCE", _selection);
        try { Directory.Delete(_tmp, true); } catch (IOException) { }
    }

    void Write(string feature, string text)
    {
        Directory.CreateDirectory(Path.Combine(_tmp, "features", feature));
        File.WriteAllText(Path.Combine(_tmp, "features", feature, feature + ".app.yaml"), text);
    }

    static (int Code, string Out, string Err) Run(params string[] args)
    {
        var o = new StringWriter(); var e = new StringWriter();
        var code = Program.Run(args, o, e);
        return (code, o.ToString(), e.ToString());
    }

    [Fact]
    public void Same_column_as_before()
    {
        Write("sales", Sales.Replace("sku: { type: string, max: 40, required: true }", "sku: { snapshot: product.sku }")
            // name was optional; as a snapshot of a required field on a required reference it becomes required.
            .Replace("name: { type: string, max: 120 }", "name: { snapshot: product.name }"));
        var check = Run("migrations", "check", _tmp);
        Assert.NotEqual(0, check.Code);
        Assert.Contains("name", check.Out + check.Err);

        Write("catalogue", Catalogue);
        Write("sales", Sales.Replace("sku: { type: string, max: 40, required: true }", "sku: { snapshot: product.sku }"));
        check = Run("migrations", "check", _tmp);
        Assert.True(check.Code == 0, check.Out + check.Err);
    }

    [Fact]
    public void A_source_type_change_changes_the_snapshot_column()
    {
        Write("sales", Sales.Replace("sku: { type: string, max: 40, required: true }", "sku: { snapshot: product.sku }"));
        Write("catalogue", Catalogue.Replace("sku: { type: string, max: 40,", "sku: { type: int,"));
        var check = Run("migrations", "check", _tmp);
        Assert.NotEqual(0, check.Code);
        Assert.Contains("Sales.OrderLine.sku: type changed from string to int", check.Err);
    }
}
