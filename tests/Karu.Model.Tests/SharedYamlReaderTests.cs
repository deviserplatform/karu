using System.Collections.Concurrent;
using Karu.Model.Diagnostics;
using Karu.Model.Yaml;
using Newtonsoft.Json.Linq;
using YamlDotNet.Core;

namespace Karu.Model.Tests;

public class SharedYamlReaderTests
{
    [Fact]
    public void Integers_outside_Int64_keep_the_existing_floating_point_fallback()
    {
        var diagnostics = new List<Diagnostic>();
        var parsed = YamlTreeLoader.LoadText("large: 9223372036854775808\n", "numbers.yaml", diagnostics);
        Assert.Empty(diagnostics);
        Assert.Equal(JTokenType.Float, parsed.Json!["large"]!.Type);
        Assert.Equal(9223372036854775808d, parsed.Json["large"]!.Value<double>());
    }

    [Fact]
    public void Empty_and_scalar_styles_tags_and_values_are_preserved()
    {
        var emptyDiagnostics = new List<Diagnostic>();
        Assert.IsType<YMap>(YamlTreeLoader.LoadText("", "empty.yaml", emptyDiagnostics).Root);
        Assert.Empty(emptyDiagnostics);
        var diagnostics = new List<Diagnostic>();
        var parsed = YamlTreeLoader.LoadText("plain: true\nquoted: 'true'\nnumber: 12\nfloat: 1.25\nnull: null\ntagged: !!str 12\n", "scalar.yaml", diagnostics);
        Assert.Empty(diagnostics);
        var json = (JObject)parsed.Json!;
        Assert.Equal(JTokenType.Boolean, json["plain"]!.Type);
        Assert.Equal(JTokenType.String, json["quoted"]!.Type);
        Assert.Equal(JTokenType.Integer, json["number"]!.Type);
        Assert.Equal(JTokenType.Float, json["float"]!.Type);
        Assert.Equal(JTokenType.Null, json["null"]!.Type);
        Assert.Equal(JTokenType.String, json["tagged"]!.Type);
        Assert.Equal((2, 9), (parsed.PointerToNode("/quoted")!.Line, parsed.PointerToNode("/quoted")!.Col));
    }

    [Theory]
    [InlineData("a: 1\na: 2\n", "KARU501")]
    [InlineData("a: [x\n", "KARU101")]
    [InlineData("a: &x 1\n", "KARU105")]
    [InlineData("a: *x\n", "KARU105")]
    [InlineData("a: {<<: {b: 1}}\n", "KARU105")]
    [InlineData("a: 1\n---\nb: 2\n", "KARU103")]
    public void Public_loader_keeps_parser_diagnostics(string yaml, string expectedCode)
    {
        var diagnostics = new List<Diagnostic>();
        YamlTreeLoader.LoadText(yaml, "case.yaml", diagnostics);
        Assert.Contains(diagnostics, d => d.Code == expectedCode && d.File == "case.yaml" && d.Line > 0 && d.Col > 0);
    }

    [Fact]
    public void Tabs_report_same_location_through_shared_reader_and_runtime_adapter()
    {
        const string yaml = "a:\n\tb: 1\n";
        var runtime = new List<Diagnostic>();
        YamlTreeLoader.LoadText(yaml, "tabs.yaml", runtime);
        Assert.Equal(("KARU101", 2, 1), (Assert.Single(runtime).Code, runtime[0].Line, runtime[0].Col));
    }

    [Fact]
    public void Concurrent_parses_do_not_share_source_positions()
    {
        var results = new ConcurrentBag<(int Expected, int Actual)>();
        Parallel.For(1, 50, i =>
        {
            var yaml = string.Join("\n", Enumerable.Range(0, i).Select(n => "x" + n + ": 1")) + "\n[broken\n";
            var diagnostics = new List<Diagnostic>();
            YamlTreeLoader.LoadText(yaml, i + ".yaml", diagnostics);
            results.Add((i + 1, diagnostics.Last(d => d.Code == Codes.YamlSyntax).Line));
        });
        Assert.All(results, result => Assert.Equal(result.Expected, result.Actual));
    }
}
