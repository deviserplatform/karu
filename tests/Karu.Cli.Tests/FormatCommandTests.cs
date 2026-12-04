namespace Karu.Cli.Tests;

/// <summary>add-model-format group 3: <c>karu fmt</c> and <c>karu fmt --check</c> (design D4 and D6).</summary>
public sealed class FormatCommandTests : IDisposable
{
    readonly string _root = Path.Combine(Path.GetTempPath(), "karu-fmt-test-" + Guid.NewGuid().ToString("N"));

    const string Sales = """
        # Orders of the shop.
        entities:
          Order:
            fields:
              number:
                type: string
                max: 20
                unique: true
              total: { type: decimal, required: true }   # before tax
              'note': { type: string }
        """;

    const string FormattedSales = """
        # Orders of the shop.
        entities:
          Order:
            fields:
              number: { type: string, max: 20, unique: true }
              total: decimal # before tax
              note: string?

        """;

    public FormatCommandTests()
    {
        Directory.CreateDirectory(Path.Combine(_root, "infra"));
        Directory.CreateDirectory(Path.Combine(_root, "features", "sales"));
        File.WriteAllText(Path.Combine(_root, "app.yaml"), "schemaVersion: 1\nname: shop\nfeatures: [sales]\n");
        File.WriteAllText(Path.Combine(_root, "infra", "datasources.yaml"), "default: { dialect: sqlite, file: data/shop.db }\n");
        File.WriteAllText(SalesFile, Sales);
    }

    public void Dispose() { if (Directory.Exists(_root)) Directory.Delete(_root, true); }

    string SalesFile => Path.Combine(_root, "features", "sales", "sales.app.yaml");

    static (int Code, string Out, string Err) Run(params string[] args) => MigrationsCheckCommandTests.Run(args);

    [Fact]
    public void Fmt_rewrites_the_files_in_the_model_style()
    {
        var (code, output, error) = Run("fmt", _root);
        Assert.True(code == 0, error);
        Assert.Equal("formatted features/sales/sales.app.yaml\n", output.ReplaceLineEndings("\n"));
        Assert.Equal(FormattedSales.ReplaceLineEndings("\n"), File.ReadAllText(SalesFile));
    }

    [Fact]
    public void Formatting_twice_changes_nothing()
    {
        Assert.Equal(0, Run("fmt", _root).Code);
        var once = File.ReadAllText(SalesFile);
        var (code, output, _) = Run("fmt", _root);
        Assert.Equal(0, code);
        Assert.Equal("all 3 model files are formatted\n", output.ReplaceLineEndings("\n"));
        Assert.Equal(once, File.ReadAllText(SalesFile));
    }

    [Fact]
    public void A_model_that_does_not_load_is_not_written()
    {
        var broken = Sales.Replace("max: 20", "max: twenty");
        File.WriteAllText(SalesFile, broken);
        var (code, output, error) = Run("fmt", _root);
        Assert.Equal(1, code);
        Assert.Empty(output);
        Assert.Contains("features/sales/sales.app.yaml:", error);
        Assert.Contains("error KARU", error);
        Assert.Contains("nothing was formatted", error);
        Assert.Equal(broken, File.ReadAllText(SalesFile));
    }

    [Fact]
    public void Unformatted_file_in_CI()
    {
        foreach (var args in new[] { new[] { "fmt", "--check", _root }, ["fmt", _root, "--check"] })
        {
            var (code, output, error) = Run(args);
            Assert.Equal(1, code);
            Assert.Equal("features/sales/sales.app.yaml\n", output.ReplaceLineEndings("\n"));
            Assert.Contains("1 of 3 model files are not formatted; run karu fmt", error);
            Assert.Equal(Sales, File.ReadAllText(SalesFile));
        }
        Assert.Equal(0, Run("fmt", _root).Code);
        var formatted = Run("fmt", "--check", _root);
        Assert.Equal(0, formatted.Code);
        Assert.Equal("all 3 model files are formatted\n", formatted.Out.ReplaceLineEndings("\n"));
    }

    [Fact]
    public void A_construct_the_formatter_refuses_writes_nothing()
    {
        // A second document loads (the loader reads the first) only with an error, so use a tag the reader accepts.
        File.WriteAllText(SalesFile, Sales.Replace("max: 20", "max: !!int 20"));
        var (code, _, error) = Run("fmt", _root);
        Assert.Equal(1, code);
        Assert.Contains("nothing was", error);
        Assert.Equal(Sales.Replace("max: 20", "max: !!int 20"), File.ReadAllText(SalesFile));
    }

    // add-storage-mapping "Unformatted storage file"
    [Fact]
    public void An_unformatted_storage_file_is_reported_rewritten_and_then_passes()
    {
        Assert.Equal(0, Run("fmt", _root).Code);   // the sales file first, so only the storage file differs
        var storage = Path.Combine(_root, "infra", "storage", "sales.yaml");
        Directory.CreateDirectory(Path.GetDirectoryName(storage)!);
        const string unformatted = "# Where the orders live.\nentities:\n  Order:\n    mode: mapped\n    table: Orders\n    id: { column: OrderID, generate: identity }\n"
            + "    columns: { number: OrderNumber, total: Total, note: Note }   # one column per line\n";
        const string formatted = "# Where the orders live.\nentities:\n  Order:\n    mode: mapped\n    table: Orders\n    id: { column: OrderID, generate: identity }\n"
            + "    columns: # one column per line\n      number: OrderNumber\n      total: Total\n      note: Note\n";
        File.WriteAllText(storage, unformatted);

        var (code, output, error) = Run("fmt", "--check", _root);
        Assert.Equal(1, code);
        Assert.Equal("infra/storage/sales.yaml\n", output.ReplaceLineEndings("\n"));
        Assert.Contains("1 of 4 model files are not formatted; run karu fmt", error);
        Assert.Equal(unformatted, File.ReadAllText(storage));

        var fmt = Run("fmt", _root);
        Assert.True(fmt.Code == 0, fmt.Err);
        Assert.Equal("formatted infra/storage/sales.yaml\n", fmt.Out.ReplaceLineEndings("\n"));
        Assert.Equal(formatted, File.ReadAllText(storage));

        var again = Run("fmt", "--check", _root);
        Assert.Equal(0, again.Code);
        Assert.Equal("all 4 model files are formatted\n", again.Out.ReplaceLineEndings("\n"));
        Assert.Equal(formatted, File.ReadAllText(storage));
    }

    [Fact]
    public void Fmt_needs_a_folder()
    {
        Assert.Equal(2, Run("fmt").Code);
        Assert.Equal(2, Run("fmt", "--check").Code);
        Assert.Equal(2, Run("fmt", "--force", _root).Code);
    }

    [Fact]
    public void The_backoffice_sample_formats_to_the_same_model_and_migrations()
    {
        var copy = Path.Combine(_root, "backoffice");
        var sample = MigrationsCheckCommandTests.SamplePath();
        foreach (var file in new[] { "app.yaml" }) { Directory.CreateDirectory(copy); File.Copy(Path.Combine(sample, file), Path.Combine(copy, file)); }
        foreach (var dir in new[] { "features", "infra", "themes", "migrations" }) CopyDir(Path.Combine(sample, dir), Path.Combine(copy, dir));
        var (code, _, error) = Run("fmt", copy);
        Assert.True(code == 0, error);
        Assert.Equal(0, Run("fmt", "--check", copy).Code);
        var check = Run("migrations", "check", copy);
        Assert.True(check.Code == 0, check.Err);
    }

    static void CopyDir(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var file in Directory.GetFiles(from)) File.Copy(file, Path.Combine(to, Path.GetFileName(file)));
        foreach (var dir in Directory.GetDirectories(from)) CopyDir(dir, Path.Combine(to, Path.GetFileName(dir)));
    }
}
