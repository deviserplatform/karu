using System.Text.RegularExpressions;
using Karu.Model.Diagnostics;

namespace Karu.Model.Tests;

public class ModelLoaderTests
{
    public static TheoryData<string> Fixtures() =>
        new(Directory.GetDirectories(TestPaths.Fixtures).Select(d => Path.GetFileName(d)!).OrderBy(x => x));

    // expected.txt lines: "<error|warning> <file>:<line>:<col> <CODE>"; the loaded diagnostics must be exactly this set.
    [Theory]
    [MemberData(nameof(Fixtures))]
    public void Fixture_reports_exactly_the_expected_diagnostics(string fixture)
    {
        var dir = Path.Combine(TestPaths.Fixtures, fixture);
        var result = ModelLoader.Load(dir);
        var actual = result.Diagnostics.Select(d => $"{(d.Severity == Severity.Error ? "error" : "warning")} {d.File}:{d.Line}:{d.Col} {d.Code}").OrderBy(x => x).ToList();
        var expected = File.ReadAllLines(Path.Combine(dir, "expected.txt")).Where(l => l.Length > 0).OrderBy(x => x).ToList();
        Assert.True(expected.SequenceEqual(actual),
            $"expected:\n{string.Join("\n", expected)}\nactual:\n{string.Join("\n", result.Diagnostics)}");
    }

    [Fact]
    public void Fixture_set_covers_every_loader_scenario()
    {
        var names = Directory.GetDirectories(TestPaths.Fixtures).Select(d => Path.GetFileName(d)!).ToHashSet();
        string[] required = ["valid", "listed-feature-missing", "unlisted-feature-folder", "ui-file-present",
            "schema-version-missing", "schema-version-quoted", "schema-version-unsupported", "duplicate-key", "anchor-used",
            "schema-unknown-key", "schema-unknown-type", "datasources-missing"];
        Assert.Empty(required.Except(names));
    }

    [Theory]
    [InlineData("valid", false)]
    [InlineData("listed-feature-missing", true)]
    [InlineData("unlisted-feature-folder", false)]
    [InlineData("stray-file", false)]
    public void Warnings_do_not_fail_loading_but_errors_do(string fixture, bool hasErrors) =>
        Assert.Equal(hasErrors, ModelLoader.Load(Path.Combine(TestPaths.Fixtures, fixture)).HasErrors);

    [Fact]
    public void Messages_name_what_the_author_must_change()
    {
        string Msg(string fixture) => Assert.Single(ModelLoader.Load(Path.Combine(TestPaths.Fixtures, fixture)).Diagnostics).Message;
        Assert.Contains("schemaVersion", Msg("schema-version-missing"));
        Assert.Contains("without quotes", Msg("schema-version-quoted"));
        Assert.Contains("reads schemaVersion 1", Msg("schema-version-unsupported"));
        Assert.Contains("maxLength", Msg("schema-unknown-key"));
        Assert.Contains("type, ref, required, unique, min, max, values, precision, scale", Msg("schema-unknown-key"));
        foreach (var t in new[] { "string", "int", "decimal", "bool", "date", "datetime", "enum" })
            Assert.Contains(t, Msg("schema-unknown-type"));
        Assert.Contains("not supported yet", Msg("ui-file-present"));
        var anchors = ModelLoader.Load(Path.Combine(TestPaths.Fixtures, "anchor-used")).Diagnostics;
        Assert.Contains("anchors", anchors[0].Message);
        Assert.Contains("aliases", anchors[1].Message);
        Assert.Contains("features/returns", Msg("unlisted-feature-folder"));
        Assert.Contains("infra/datasources.yaml", Msg("datasources-missing"));
    }

    [Fact]
    public void Diagnostics_print_in_the_documented_format()
    {
        var result = ModelLoader.Load(Path.Combine(TestPaths.Fixtures, "schema-unknown-key"));
        var line = Assert.Single(result.Diagnostics).ToString();
        Assert.Matches(@"^features/catalogue/catalogue\.app\.yaml:4:\d+: error KARU201: .+$", line);
        Assert.Matches(new Regex(@"^(.+):(\d+):(\d+): (error|warning) (KARU\d+): (.*)$"), line);
    }

    [Fact]
    public void Missing_manifest_is_one_error()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"empty-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        try
        {
            var d = Assert.Single(ModelLoader.Load(dir).Diagnostics);
            Assert.Equal(Codes.ManifestMissing, d.Code);
        }
        finally { Directory.Delete(dir, true); }
    }
}
