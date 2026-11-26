using System.Text.Json;
using Karu.Metamodel;
using Karu.Model.Diagnostics;
using Karu.Model.Themes;

namespace Karu.Model.Tests;

/// <summary>Manifest <c>theme</c> selection through <see cref="ModelLoader"/> (design D7, tasks 3.1 and 3.4): optional keyword,
/// selection stored on the loaded model only, version and schema checks before any theme I/O, shared diagnostics.</summary>
public sealed class ThemeSelectionTests : IDisposable
{
    readonly List<string> _temps = [];

    static string Fixture(string name) => Path.Combine(TestPaths.Fixtures, name);

    public void Dispose()
    {
        foreach (var t in _temps)
            try { Directory.Delete(t, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    /// <summary>A temporary copy of a fixture; edits never touch the committed fixture.</summary>
    string Copy(string fixture)
    {
        var to = Path.Combine(Path.GetTempPath(), "karu-theme-sel-" + Guid.NewGuid().ToString("N"));
        _temps.Add(to);
        CopyDir(Fixture(fixture), to);
        return to;
    }

    static void CopyDir(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var f in Directory.GetFiles(from)) File.Copy(f, Path.Combine(to, Path.GetFileName(f)));
        foreach (var d in Directory.GetDirectories(from)) CopyDir(d, Path.Combine(to, Path.GetFileName(d)));
    }

    static List<string> Show(LoadedModel m) => m.Diagnostics.Select(d => $"{d.File}:{d.Line}:{d.Col} {d.Code}").ToList();

    [Fact]
    public void A_selected_valid_theme_is_loaded_onto_the_model_without_diagnostics()
    {
        var m = ModelLoader.Load(Fixture("theme-valid"));
        Assert.Empty(m.Diagnostics);
        var t = Assert.IsType<ThemeFile>(m.Theme);
        Assert.Equal(("backoffice", "themes/backoffice/theme.css", "app.yaml", 5, 8), (t.Name, t.RelativePath, t.File, t.Line, t.Col));
        Assert.Equal(File.ReadAllText(Path.Combine(Fixture("theme-valid"), "themes", "backoffice", "theme.css")).Replace("\r\n", "\n"), t.Text.Replace("\r\n", "\n"));
        Assert.Contains("--color-primary-600: #6aa9e9;", t.Text);
        Assert.Equal(new ThemeSelection("backoffice", "app.yaml", 5, 8), t.Selection);
        Assert.DoesNotContain(m.Diagnostics, d => d.Code == Codes.StrayFile);
    }

    [Fact]
    public void The_model_without_a_theme_loads_unchanged_and_needs_no_theme_file()
    {
        var m = ModelLoader.Load(Fixture("valid"));
        Assert.Empty(m.Diagnostics);
        Assert.Null(m.Theme);
        Assert.False(Directory.Exists(Path.Combine(Fixture("valid"), "themes")));
    }

    [Fact]
    public void Unselected_theme_folders_have_no_effect_even_when_they_are_invalid()
    {
        var dir = Copy("theme-unselected-folder");
        File.WriteAllText(Path.Combine(dir, "themes", "backoffice", "theme.css"), "body {\n");
        var m = ModelLoader.Load(dir);
        Assert.Empty(m.Diagnostics);
        Assert.Null(m.Theme);
        Assert.Empty(ModelLoader.Load(Fixture("theme-unselected-folder")).Diagnostics);
    }

    [Fact]
    public void Theme_selection_is_not_part_of_the_application_metamodel()
    {
        var build = MetamodelBuilder.Build(ModelLoader.Load(Fixture("theme-valid")));
        Assert.False(build.HasErrors);
        var withTheme = JsonSerializer.Serialize(build.Model);
        var without = JsonSerializer.Serialize(MetamodelBuilder.Build(ModelLoader.Load(Fixture("valid"))).Model);
        Assert.DoesNotContain("theme", withTheme, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(without, withTheme);
        Assert.DoesNotContain(typeof(AppModel).GetProperties(), p => p.Name.Contains("Theme", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void The_manifest_schema_gains_only_an_optional_theme_slug_at_the_end_of_properties()
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(TestPaths.Schemas, "manifest.schema.json")));
        var props = doc.RootElement.GetProperty("properties");
        // add-model-format added the optional application types after theme.
        Assert.Equal(["schemaVersion", "name", "label", "features", "roles", "theme", "types"], props.EnumerateObject().Select(p => p.Name));
        var theme = props.GetProperty("theme");
        Assert.Equal("string", theme.GetProperty("type").GetString());
        Assert.Equal("^[a-z][a-z0-9-]*$", theme.GetProperty("pattern").GetString());
        Assert.Equal(["schemaVersion", "name", "features"], doc.RootElement.GetProperty("required").EnumerateArray().Select(e => e.GetString()));
        Assert.False(doc.RootElement.GetProperty("additionalProperties").GetBoolean());
        Assert.Equal(1, doc.RootElement.GetProperty("properties").GetProperty("schemaVersion").GetProperty("enum")[0].GetInt32());
        Assert.Equal(ModelLoader.SupportedSchemaVersion, 1);
    }

    [Theory]
    [InlineData("theme-name-traversal", "KARU205")]
    [InlineData("theme-name-nonstring", "KARU203")]
    [InlineData("theme-name-empty", "KARU205")]
    [InlineData("theme-name-uppercase", "KARU205")]
    public void A_malformed_theme_value_gets_one_schema_error_at_the_value_and_no_path_diagnostic(string fixture, string code)
    {
        var m = ModelLoader.Load(Fixture(fixture));
        Assert.Equal([$"app.yaml:5:8 {code}"], Show(m));
        Assert.Null(m.Theme);
    }

    [Fact]
    public void A_traversal_value_never_reads_the_file_it_points_at()
    {
        var dir = Copy("theme-name-traversal");
        // themes/../outside/theme.css would resolve to <model>/outside/theme.css; invalid CSS there would show up as KARU608.
        Directory.CreateDirectory(Path.Combine(dir, "outside"));
        File.WriteAllText(Path.Combine(dir, "outside", "theme.css"), "body {\n");
        Assert.Equal(["app.yaml:5:8 KARU205"], Show(ModelLoader.Load(dir)));
    }

    [Theory]
    [InlineData("theme: true")]
    [InlineData("theme: [brand]")]
    [InlineData("theme: { name: brand }")]
    [InlineData("theme: ~")]
    [InlineData("theme: \"brand\\n\"")]
    [InlineData("theme: \"../x\"")]
    public void Other_malformed_values_are_refused_without_a_theme_resource_diagnostic(string line)
    {
        var dir = Copy("theme-valid");
        File.WriteAllText(Path.Combine(dir, "app.yaml"), $"schemaVersion: 1\nname: backoffice\nlabel: Back office\nfeatures: [catalogue]\n{line}\n");
        var m = ModelLoader.Load(dir);
        Assert.NotEmpty(m.Diagnostics);
        Assert.All(m.Diagnostics, d => Assert.NotEqual(Codes.ThemeResource, d.Code));
        Assert.All(m.Diagnostics, d => Assert.NotEqual(Codes.ThemeCssLine, d.Code));
        Assert.All(m.Diagnostics, d => Assert.Equal("app.yaml", d.File));
        Assert.True(m.HasErrors);
        Assert.Null(m.Theme);
    }

    [Fact]
    public void A_quoted_slug_is_a_valid_selection()
    {
        var dir = Copy("theme-valid");
        File.WriteAllText(Path.Combine(dir, "app.yaml"), "schemaVersion: 1\nname: backoffice\nlabel: Back office\nfeatures: [catalogue]\ntheme: \"backoffice\"\n");
        var m = ModelLoader.Load(dir);
        Assert.Empty(m.Diagnostics);
        Assert.Equal("backoffice", m.Theme!.Name);
    }

    [Fact]
    public void An_unsupported_version_gives_exactly_the_version_error_and_never_touches_the_theme()
    {
        var m = ModelLoader.Load(Fixture("theme-version-2-missing-file"));
        Assert.Equal(["app.yaml:1:16 KARU603"], Show(m));
        Assert.Null(m.Theme);

        // Not even a deliberately hostile theme folder (a link to nowhere, then invalid CSS) changes the outcome.
        var dir = Copy("theme-version-2-missing-file");
        Directory.CreateDirectory(Path.Combine(dir, "themes", "backoffice"));
        File.WriteAllText(Path.Combine(dir, "themes", "backoffice", "theme.css"), "body {\n");
        Assert.Equal(["app.yaml:1:16 KARU603"], Show(ModelLoader.Load(dir)));
        var link = Path.Combine(dir, "themes", "link");
        try { Directory.CreateSymbolicLink(link, Path.GetTempPath()); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        Assert.Equal(["app.yaml:1:16 KARU603"], Show(ModelLoader.Load(dir)));
    }

    [Theory]
    [InlineData("schemaVersion: \"1\"\nname: b\nfeatures: [catalogue]\ntheme: backoffice\n", "app.yaml:1:16 KARU603")]
    [InlineData("name: b\nfeatures: [catalogue]\ntheme: backoffice\n", "app.yaml:1:1 KARU603")]
    public void Other_version_errors_also_precede_theme_reads(string manifest, string expected)
    {
        var dir = Copy("theme-missing-file");
        File.WriteAllText(Path.Combine(dir, "app.yaml"), manifest);
        Assert.Equal([expected], Show(ModelLoader.Load(dir)));
    }

    [Fact]
    public void A_missing_selected_file_is_KARU607_at_the_theme_value_with_the_exact_message()
    {
        var m = ModelLoader.Load(Fixture("theme-missing-file"));
        var d = Assert.Single(m.Diagnostics);
        Assert.Equal(("app.yaml", 5, 8, Severity.Error, "KARU607"), (d.File, d.Line, d.Col, d.Severity, d.Code));
        Assert.Equal("theme 'backoffice': cannot read themes/backoffice/theme.css (missing)", d.Message);
        Assert.Equal("app.yaml:5:8: error KARU607: theme 'backoffice': cannot read themes/backoffice/theme.css (missing)", d.ToString());
        Assert.True(m.HasErrors);
        Assert.Null(m.Theme);
    }

    [Fact]
    public void An_invalid_stylesheet_is_KARU608_at_the_stylesheet_and_leaves_no_partial_theme()
    {
        var m = ModelLoader.Load(Fixture("theme-ordinary-property"));
        var d = Assert.Single(m.Diagnostics);
        Assert.Equal(("themes/backoffice/theme.css", 3, 3, "KARU608"), (d.File, d.Line, d.Col, d.Code));
        Assert.Equal("theme CSS: property must be a custom property; only custom-property declarations inside :root and [data-theme=\"dark\"] blocks are allowed", d.Message);
        Assert.Null(m.Theme);
        Assert.True(m.HasErrors);
    }

    [Fact]
    public void A_symbolic_link_theme_is_refused_by_the_loader_at_the_manifest_value()
    {
        var dir = Copy("theme-missing-file");
        var outside = Path.Combine(dir, "..", "karu-theme-link-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(outside);
        _temps.Add(outside);
        File.WriteAllText(Path.Combine(outside, "theme.css"), ":root {\n  --a: 1;\n}\n");
        Directory.CreateDirectory(Path.Combine(dir, "themes"));
        try { Directory.CreateSymbolicLink(Path.Combine(dir, "themes", "backoffice"), outside); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return; }
        var m = ModelLoader.Load(dir);
        var d = Assert.Single(m.Diagnostics);
        Assert.Equal(("app.yaml", 5, 8, "KARU607"), (d.File, d.Line, d.Col, d.Code));
        Assert.Equal("theme 'backoffice': cannot read themes/backoffice/theme.css (symbolic links are not allowed)", d.Message);
        Assert.DoesNotContain(Path.GetTempPath(), d.Message);
        Assert.Null(m.Theme);
    }

    [Fact]
    public void BOM_and_CRLF_stylesheets_load_and_report_the_same_positions_as_LF()
    {
        var dir = Copy("theme-valid");
        var css = Path.Combine(dir, "themes", "backoffice", "theme.css");
        File.WriteAllBytes(css, [0xEF, 0xBB, 0xBF, .. System.Text.Encoding.UTF8.GetBytes(":root {\r\n  --a: 1;\r\n}\r\n")]);
        var ok = ModelLoader.Load(dir);
        Assert.Empty(ok.Diagnostics);
        Assert.StartsWith(":root {", ok.Theme!.Text);

        File.WriteAllBytes(css, [0xEF, 0xBB, 0xBF, .. System.Text.Encoding.UTF8.GetBytes(":root {\r\n  --a: 1;\r\n  color: red;\r\n}\r\n")]);
        Assert.Equal(["themes/backoffice/theme.css:3:3 KARU608"], Show(ModelLoader.Load(dir)));
    }

    [Fact]
    public void Theme_errors_sit_beside_the_existing_rules_in_the_usual_order()
    {
        var dir = Copy("theme-selector-body");
        File.WriteAllText(Path.Combine(dir, "app.yaml"),
            "schemaVersion: 1\nname: backoffice\nlabel: Back office\nfeatures: [catalogue, ghost]\ntheme: backoffice\n");
        var m = ModelLoader.Load(dir);
        Assert.Equal(["app.yaml:4:23 KARU601", "themes/backoffice/theme.css:4:1 KARU608"], Show(m));
        Assert.Null(m.Theme);

        // The same CSS error without the other problem: only the theme diagnostic remains.
        Assert.Equal(["themes/backoffice/theme.css:4:1 KARU608"], Show(ModelLoader.Load(Fixture("theme-selector-body"))));
    }

    [Fact]
    public void Repeated_loads_re_read_the_file_so_an_edit_is_seen_without_a_new_process()
    {
        var dir = Copy("theme-valid");
        var css = Path.Combine(dir, "themes", "backoffice", "theme.css");
        Assert.Contains("#0b5cad", ModelLoader.Load(dir).Theme!.Text);
        File.WriteAllText(css, ":root {\n  --color-primary-600: #abcdef;\n}\n");
        Assert.Contains("#abcdef", ModelLoader.Load(dir).Theme!.Text);
    }

    [Fact]
    public void Load_with_other_overloads_also_reads_the_theme()
    {
        Assert.NotNull(ModelLoader.Load(Fixture("theme-valid"), (DialectLimits?)null).Theme);
    }
}
