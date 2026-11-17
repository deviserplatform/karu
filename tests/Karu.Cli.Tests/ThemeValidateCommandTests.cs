using Karu.Cli;
using Karu.Model;

namespace Karu.Cli.Tests;

/// <summary><c>karu validate</c> with a selected theme (add-backoffice-shell design D8, task 3.4): the loader's theme diagnostics
/// are printed in the normal format and any theme error exits 1. Models are temporary copies built here, never the sample.</summary>
[Collection(CliCollection.Name)]
public sealed class ThemeValidateCommandTests : IDisposable
{
    const string Good = ":root {\n  --color-primary-600: #0b5cad;\n}\n[data-theme=\"dark\"] {\n  --color-primary-600: #6aa9e9;\n}\n";

    readonly List<string> _temps = [];

    public void Dispose()
    {
        foreach (var t in _temps)
            try { Directory.Delete(t, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    /// <summary>A minimal model: <paramref name="theme"/> is the manifest theme line (null: none), <paramref name="css"/> the stylesheet of 'backoffice' (null: no file).</summary>
    string Model(string? theme, string? css, string features = "[catalogue]", int version = 1)
    {
        var dir = Path.Combine(Path.GetTempPath(), "karu-theme-cli-" + Guid.NewGuid().ToString("N"));
        _temps.Add(dir);
        Directory.CreateDirectory(Path.Combine(dir, "features", "catalogue"));
        Directory.CreateDirectory(Path.Combine(dir, "infra"));
        File.WriteAllText(Path.Combine(dir, "app.yaml"),
            $"schemaVersion: {version}\nname: backoffice\nlabel: Back office\nfeatures: {features}\n" + (theme == null ? "" : theme + "\n"));
        File.WriteAllText(Path.Combine(dir, "infra", "datasources.yaml"), "default: { dialect: sqlite, file: data/backoffice.db }\n");
        File.WriteAllText(Path.Combine(dir, "features", "catalogue", "catalogue.app.yaml"),
            "entities:\n  Product:\n    fields:\n      sku: { type: string, required: true, unique: true, max: 32 }\n");
        if (css != null)
        {
            Directory.CreateDirectory(Path.Combine(dir, "themes", "backoffice"));
            File.WriteAllText(Path.Combine(dir, "themes", "backoffice", "theme.css"), css);
        }
        return dir;
    }

    static (int Code, string Out, string Err) Run(params string[] args)
    {
        var o = new StringWriter(); var e = new StringWriter();
        var code = Program.Run(args, o, e);
        return (code, o.ToString(), e.ToString());
    }

    static string[] Lines(string text) => text.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.TrimEnd('\r')).ToArray();

    static void Fails(string[] expected, (int Code, string Out, string Err) run)
    {
        Assert.Equal(1, run.Code);
        Assert.Empty(run.Err);
        Assert.Equal([.. expected, $"{expected.Length} error(s), 0 warning(s)"], Lines(run.Out));
    }

    const string Restriction = "only custom-property declarations inside :root and [data-theme=\"dark\"] blocks are allowed";

    [Fact]
    public void A_valid_selected_theme_validates_without_any_warning()
    {
        var run = Run("validate", Model("theme: backoffice", Good));
        Assert.Equal(0, run.Code);
        Assert.Equal(["model is valid"], Lines(run.Out));
        Assert.Empty(run.Err);
    }

    [Fact]
    public void An_empty_selected_theme_is_valid()
    {
        var run = Run("validate", Model("theme: backoffice", ""));
        Assert.Equal(0, run.Code);
        Assert.Equal(["model is valid"], Lines(run.Out));
    }

    [Fact]
    public void A_model_without_theme_is_unchanged_and_an_unselected_theme_folder_is_silent()
    {
        var plain = Run("validate", Model(null, null));
        Assert.Equal(0, plain.Code);
        Assert.Equal(["model is valid"], Lines(plain.Out));
        var unselected = Run("validate", Model(null, "body {\n"));
        Assert.Equal(0, unselected.Code);
        Assert.Equal(["model is valid"], Lines(unselected.Out));
    }

    [Fact]
    public void An_invalid_declaration_exits_1_with_KARU608_at_the_stylesheet_line_not_a_yaml_line()
    {
        var css = ":root {\n  --a: 1;\n  --b: 2;\n  color: red;\n}\n";
        Fails([$"themes/backoffice/theme.css:4:3: error KARU608: theme CSS: property must be a custom property; {Restriction}"],
            Run("validate", Model("theme: backoffice", css)));
    }

    [Theory]
    [InlineData("body {\n}\n", "themes/backoffice/theme.css:1:1: error KARU608: theme CSS: selector is not allowed; ")]
    [InlineData(":root {\n  --a: 1\n}\n", "themes/backoffice/theme.css:2:9: error KARU608: theme CSS: expected one declaration ending in ';'; ")]
    [InlineData(":root {\n  --a: url(x);\n}\n", "themes/backoffice/theme.css:2:8: error KARU608: theme CSS: value is not allowed; ")]
    [InlineData(":root {\n  --a: 1;\n", "themes/backoffice/theme.css:1:1: error KARU608: theme CSS: block is not closed; ")]
    [InlineData("/* open\n:root {\n}\n", "themes/backoffice/theme.css:1:1: error KARU608: theme CSS: comment is not closed; ")]
    [InlineData(":root {\n}\n}\n", "themes/backoffice/theme.css:3:1: error KARU608: theme CSS: unexpected closing brace; ")]
    public void Each_reason_is_printed_in_the_normal_diagnostic_format(string css, string prefix) =>
        Fails([prefix + Restriction], Run("validate", Model("theme: backoffice", css)));

    [Fact]
    public void A_missing_selected_file_exits_1_with_KARU607_at_the_manifest_value()
    {
        Fails(["app.yaml:5:8: error KARU607: theme 'backoffice': cannot read themes/backoffice/theme.css (missing)"],
            Run("validate", Model("theme: backoffice", null)));
    }

    [Fact]
    public void A_malformed_theme_value_exits_1_with_the_schema_error_only()
    {
        Fails(["app.yaml:5:8: error KARU205: '../outside' does not match the required pattern ^[a-z][a-z0-9-]*$ in 'theme'"],
            Run("validate", Model("theme: ../outside", null)));
    }

    [Fact]
    public void An_unsupported_version_prints_only_the_version_error()
    {
        Fails(["app.yaml:1:16: error KARU603: schemaVersion '2' is not supported; this platform reads schemaVersion 1"],
            Run("validate", Model("theme: backoffice", null, version: 2)));
    }

    [Fact]
    public void A_theme_behind_a_symbolic_link_exits_1_without_an_absolute_path()
    {
        var dir = Model("theme: backoffice", null);
        var target = Path.Combine(Path.GetTempPath(), "karu-theme-cli-" + Guid.NewGuid().ToString("N"));
        _temps.Add(target);
        Directory.CreateDirectory(target);
        File.WriteAllText(Path.Combine(target, "theme.css"), Good);
        Directory.CreateDirectory(Path.Combine(dir, "themes"));
        try { Directory.CreateSymbolicLink(Path.Combine(dir, "themes", "backoffice"), target); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return; }
        var run = Run("validate", dir);
        Fails(["app.yaml:5:8: error KARU607: theme 'backoffice': cannot read themes/backoffice/theme.css (symbolic links are not allowed)"], run);
        Assert.DoesNotContain(Path.GetTempPath().TrimEnd('/', '\\'), run.Out);
    }

    [Fact]
    public void Theme_errors_and_existing_rule_errors_print_together_sorted_and_the_exit_code_stays_1()
    {
        var run = Run("validate", Model("theme: backoffice", "body {\n}\n", features: "[catalogue, ghost]"));
        Assert.Equal(1, run.Code);
        Assert.Equal(["app.yaml:4:23: error KARU601: feature 'ghost' is listed in app.yaml, but there is no folder features/ghost",
            $"themes/backoffice/theme.css:1:1: error KARU608: theme CSS: selector is not allowed; {Restriction}", "2 error(s), 0 warning(s)"], Lines(run.Out));
    }

    [Fact]
    public void The_CLI_prints_exactly_what_the_loader_reports()
    {
        var dir = Model("theme: backoffice", ":root {\n  --a: 1;\n  @import 'x';\n}\n");
        var expected = ModelLoader.Load(dir).Diagnostics.Select(d => d.ToString()).ToArray();
        Assert.Single(expected);
        Fails(expected, Run("validate", dir));
    }

    [Fact]
    public void The_ui_command_refuses_a_model_with_an_invalid_theme()
    {
        var run = Run("ui", Model("theme: backoffice", "body {\n}\n"));
        Assert.NotEqual(0, run.Code);
        Assert.Contains("KARU608", run.Out + run.Err);
    }
}
