using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using Karu.Cli;

namespace Karu.Cli.Tests;

[Collection(CliCollection.Name)]
public sealed class SampleThemeCommandTests : IDisposable
{
    static string Here([CallerFilePath] string file = "") => Path.GetDirectoryName(file)!;
    static readonly string Sample = Path.GetFullPath(Path.Combine(Here(), "..", "..", "samples", "backoffice"));
    readonly string _model = Path.Combine(Path.GetTempPath(), "karu-sample-theme-" + Guid.NewGuid().ToString("N"));

    public SampleThemeCommandTests() => Copy(Sample, _model);
    public void Dispose() => Directory.Delete(_model, true);

    static void Copy(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var file in Directory.GetFiles(from)) File.Copy(file, Path.Combine(to, Path.GetFileName(file)));
        foreach (var dir in Directory.GetDirectories(from))
            if (Path.GetFileName(dir) != "data") Copy(dir, Path.Combine(to, Path.GetFileName(dir)));
    }

    static (int Code, string Out, string Err) Run(params string[] args)
    {
        var output = new StringWriter();
        var error = new StringWriter();
        return (Program.Run(args, output, error), output.ToString(), error.ToString());
    }

    [Fact]
    public void Sample_theme_validates_and_cli_retains_icon_order_and_computed_customers_pages()
    {
        var validate = Run("validate", _model);
        Assert.True(validate.Code == 0, validate.Out + validate.Err);
        Assert.Equal("model is valid" + Environment.NewLine, validate.Out);
        Assert.Empty(validate.Err);
        var ui = Run("ui", _model, "--user", "manager.dev");
        Assert.Equal(0, ui.Code);
        Assert.Empty(ui.Err);
        var metadata = JsonNode.Parse(ui.Out)!;
        var groups = metadata["navigation"]!.AsArray();
        Assert.Equal(["Catalogue", "Customers", "Approvals"], groups.Select(g => (string?)g!["label"]!["text"]));
        Assert.Equal("package", (string?)groups[0]!["icon"]);
        Assert.Equal("users", (string?)groups[1]!["icon"]);
        Assert.False(groups[2]!.AsObject().ContainsKey("icon"));
        Assert.Equal(7, groups[0]!["items"]!.AsArray().Count);
        foreach (var name in new[] { "CustomerList", "CustomerCreate", "CustomerDetail" })
        {
            var page = Assert.Single(metadata["pages"]!.AsArray(), p => (string?)p!["name"] == name);
            Assert.True((bool)page!["isDefault"]!);
        }
    }

    [Fact]
    public void Presentation_changes_generate_no_migration_or_snapshot_bytes()
    {
        var migrations = Path.Combine(_model, "migrations");
        var before = Directory.GetFiles(migrations, "*", SearchOption.AllDirectories)
            .ToDictionary(p => Path.GetRelativePath(migrations, p), File.ReadAllBytes);
        var run = Run("migrations", "add", _model, "check-no-change");
        Assert.Equal(0, run.Code);
        Assert.Equal("no schema changes" + Environment.NewLine, run.Out);
        Assert.Empty(run.Err);
        var after = Directory.GetFiles(migrations, "*", SearchOption.AllDirectories)
            .ToDictionary(p => Path.GetRelativePath(migrations, p), File.ReadAllBytes);
        Assert.Equal(before.Keys.Order(), after.Keys.Order());
        foreach (var (path, bytes) in before) Assert.Equal(bytes, after[path]);
    }

    [Theory]
    [InlineData(true, "KARU608", "themes/backoffice/theme.css:")]
    [InlineData(false, "KARU204", "features/catalogue/catalogue.ui.yaml:")]
    public void Invalid_sample_theme_or_icon_reports_relative_positioned_diagnostics(bool css, string code, string path)
    {
        if (css) File.WriteAllText(Path.Combine(_model, "themes", "backoffice", "theme.css"), "body {\n}\n");
        else
        {
            var file = Path.Combine(_model, "features", "catalogue", "catalogue.ui.yaml");
            var text = File.ReadAllText(file);
            Assert.Contains("icon: package", text);
            File.WriteAllText(file, text.Replace("icon: package", "icon: unknown-icon", StringComparison.Ordinal));
        }
        var run = Run("validate", _model);
        Assert.Equal(1, run.Code);
        Assert.Contains(code, run.Out);
        Assert.Contains(path, run.Out);
        Assert.DoesNotContain(_model, run.Out);
    }
}
