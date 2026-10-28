using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Karu.Validator;

namespace Karu.Validator.Tests;

static class Paths
{
    static string Here([CallerFilePath] string p = "") => Path.GetDirectoryName(p)!;
    public static string Fixtures => Path.Combine(Here(), "fixtures");
    public static string Spike => Path.GetFullPath(Path.Combine(Here(), "..", ".."));
    public static string Sample => Path.Combine(Spike, "sample-app");
}

public class LocationTests
{
    // Q1: every node keeps file, line and column, including keys, scalars inside flow mappings and list items.
    const string Yaml =
        "entities:\n" +                                              // line 1
        "  Order:\n" +                                               // line 2
        "    fields:\n" +                                            // line 3
        "      number: { type: string, max: 20 }\n" +                // line 4
        "      status: { type: enum, values: [Draft, Submitted] }\n" + // line 5
        "stateMachines:\n" +                                         // line 6
        "  Order.status:\n" +                                        // line 7
        "    Draft:\n" +                                             // line 8
        "      - Submitted\n";                                       // line 9

    static YamlFile Load(string text, List<Diagnostic> diags)
    {
        var path = Path.Combine(Path.GetTempPath(), $"loc-{Guid.NewGuid():N}.yaml");
        File.WriteAllText(path, text);
        try { return YamlTreeLoader.Load(path, "x.yaml", diags); } finally { File.Delete(path); }
    }

    [Fact]
    public void Keys_flow_scalars_and_list_items_have_positions()
    {
        var diags = new List<Diagnostic>();
        var f = Load(Yaml, diags);
        Assert.Empty(diags);
        var root = (YMap)f.Root!;
        var fields = (YMap)((YMap)((YMap)root["entities"]!)["Order"]!)["fields"]!;
        var numberKey = fields.KeyOf("number")!;
        Assert.Equal((4, 7), (numberKey.Line, numberKey.Col));
        var number = (YMap)fields["number"]!;
        Assert.Equal((4, 15), (number.Line, number.Col));                    // the '{'
        Assert.Equal((4, 31), (number.KeyOf("max")!.Line, number.KeyOf("max")!.Col));   // key inside a flow mapping
        Assert.Equal((4, 36), (number["max"]!.Line, number["max"]!.Col));    // scalar inside a flow mapping
        var values = (YSeq)((YMap)fields["status"]!)["values"]!;
        Assert.Equal((5, 45), (values.Items[1].Line, values.Items[1].Col));  // item in a flow sequence
        var item = ((YSeq)((YMap)((YMap)root["stateMachines"]!)["Order.status"]!)["Draft"]!).Items[0];
        Assert.Equal((9, 9), (item.Line, item.Col));                         // item in a block sequence
    }

    [Fact]
    public void Json_pointer_maps_back_to_yaml_line_and_column()
    {
        // Q2: pointer-based validators report /a/b/0; the token map turns that into line:col, even for keys containing '.'.
        var f = Load(Yaml, new());
        var max = f.PointerToNode("/entities/Order/fields/number/max")!;
        Assert.Equal((4, 36), (max.Line, max.Col));
        var key = f.PointerToNode("/entities/Order/fields/number/max", key: true)!;
        Assert.Equal((4, 31), (key.Line, key.Col));
        var state = f.PointerToNode("/stateMachines/Order.status/Draft/0")!;
        Assert.Equal((9, 9), (state.Line, state.Col));
        Assert.Null(f.PointerToNode("/entities/Nope"));
    }

    [Fact]
    public void Plain_scalars_follow_yaml_1_2_core_schema()
    {
        var f = Load("a: yes\nb: true\nc: 20\nd: '20'\ne: 1.5\nf: ~\ng: on\n", new());
        var j = (Newtonsoft.Json.Linq.JObject)f.Json!;
        Assert.Equal(Newtonsoft.Json.Linq.JTokenType.String, j["a"]!.Type);   // 'yes' is text in YAML 1.2, not a boolean
        Assert.Equal(Newtonsoft.Json.Linq.JTokenType.Boolean, j["b"]!.Type);
        Assert.Equal(Newtonsoft.Json.Linq.JTokenType.Integer, j["c"]!.Type);
        Assert.Equal(Newtonsoft.Json.Linq.JTokenType.String, j["d"]!.Type);
        Assert.Equal(Newtonsoft.Json.Linq.JTokenType.Float, j["e"]!.Type);
        Assert.Equal(Newtonsoft.Json.Linq.JTokenType.Null, j["f"]!.Type);
        Assert.Equal(Newtonsoft.Json.Linq.JTokenType.String, j["g"]!.Type);
    }

    [Fact]
    public void Anchors_and_aliases_are_rejected_with_a_location()
    {
        var diags = new List<Diagnostic>();
        Load("a: &x { type: string }\nb: *x\n", diags);
        Assert.Equal(2, diags.Count(d => d.Code == "KARU105"));
        Assert.Contains(diags, d => d.Line == 2 && d.Col == 4);
    }
}

public class ModelTests
{
    [Fact]
    public void Clean_sample_app_has_no_diagnostics()
    {
        var diags = ModelValidator.Validate(Paths.Sample, Paths.Sample);
        Assert.True(diags.Count == 0, string.Join("\n", diags));
    }

    public static TheoryData<string> Fixtures() =>
        new(Directory.GetDirectories(Paths.Fixtures).Select(Path.GetFileName).OrderBy(x => x)!);

    [Theory]
    [MemberData(nameof(Fixtures))]
    public void Broken_fixture_reports_exactly_the_expected_errors_at_the_expected_place(string fixture)
    {
        var dir = Path.Combine(Paths.Fixtures, fixture);
        var diags = ModelValidator.Validate(dir, dir);
        var report = string.Join("\n", diags);
        var expected = File.ReadAllLines(Path.Combine(dir, "expected.txt")).Where(l => l.Length > 0)
            .Select(l => Regex.Match(l, @"^(.+):(\d+):(\d+) (KARU\d+)$")).ToList();
        foreach (var m in expected)
        {
            var (file, line, col, code) = (m.Groups[1].Value, int.Parse(m.Groups[2].Value), int.Parse(m.Groups[3].Value), m.Groups[4].Value);
            Assert.True(diags.Any(d => d.File == file && d.Code == code && (line == 0 || d.Line == line) && (col == 0 || d.Col == col)),
                $"expected {file}:{line}:{col} {code}, got:\n{report}");
        }
        // No cascades: only the expected error codes appear.
        var codes = expected.Select(m => m.Groups[4].Value).ToHashSet();
        Assert.True(diags.Where(d => d.Severity == Severity.Error).All(d => codes.Contains(d.Code)), $"unexpected extra errors:\n{report}");
    }

    [Fact]
    public void Each_rule_and_schema_error_class_has_a_fixture()
    {
        var all = Directory.GetDirectories(Paths.Fixtures)
            .SelectMany(d => File.ReadAllLines(Path.Combine(d, "expected.txt")))
            .Select(l => l.Split(' ').Last()).ToHashSet();
        // schema: unknown key, missing required, wrong type, bad operator / enum, bad name; YAML syntax; version
        // rules: unresolved local + qualified, unknown feature, wrong kind, contract kind, unknown field, layer app->ui,
        //        entity->command, duplicate key, duplicate name, roles, templates, manifest features
        string[] required = ["KARU101", "KARU201", "KARU202", "KARU203", "KARU204", "KARU205", "KARU301", "KARU302", "KARU303",
            "KARU304", "KARU305", "KARU306", "KARU307", "KARU308", "KARU401", "KARU402", "KARU501", "KARU502", "KARU503", "KARU601", "KARU603"];
        Assert.Empty(required.Except(all));
    }

    [Fact]
    public void Layout_warnings_for_unknown_files_and_unlisted_feature_folders()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"layout-{Guid.NewGuid():N}");
        CopyDir(Paths.Sample, dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, "features", "orders", "orders.yaml"), "app: {}\n");
            Directory.CreateDirectory(Path.Combine(dir, "features", "billing"));
            var diags = ModelValidator.Validate(dir, dir);
            Assert.Contains(diags, d => d is { Code: "KARU604", Severity: Severity.Warning, File: "features/orders/orders.yaml" });
            Assert.Contains(diags, d => d is { Code: "KARU602", Severity: Severity.Warning, File: "features/billing" });
            Assert.DoesNotContain(diags, d => d.Severity == Severity.Error);
        }
        finally { Directory.Delete(dir, true); }
    }

    static void CopyDir(string from, string to)
    {
        foreach (var d in Directory.GetDirectories(from, "*", SearchOption.AllDirectories))
            Directory.CreateDirectory(d.Replace(from, to));
        Directory.CreateDirectory(to);
        foreach (var f in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
            File.Copy(f, f.Replace(from, to));
    }

    // The regex used by the VS Code problem matcher in .vscode/tasks.json.
    const string ProblemMatcher = @"^(.+):(\d+):(\d+): (error|warning) (KARU\d+): (.*)$";

    [Fact]
    public void Output_lines_match_the_problem_matcher()
    {
        var dir = Path.Combine(Paths.Fixtures, "ref-unresolved-local");
        var lines = ModelValidator.Validate(dir, dir).Select(d => d.ToString()).ToList();
        Assert.NotEmpty(lines);
        Assert.All(lines, l => Assert.Matches(ProblemMatcher, l));
        var tasks = File.ReadAllText(Path.Combine(Paths.Spike, ".vscode", "tasks.json"));
        Assert.Contains(ProblemMatcher.Replace(@"\", @"\\"), tasks);
    }

    [Fact]
    public void Vscode_settings_map_the_same_schemas()
    {
        var settings = File.ReadAllText(Path.Combine(Paths.Spike, ".vscode", "settings.json"));
        foreach (var s in new[] { "app.schema.json", "ui.schema.json", "manifest.schema.json" })
            Assert.Contains(s, settings);
    }
}

public class CliTests
{
    static (int exit, string output) Run(string folder)
    {
        var dll = Path.Combine(AppContext.BaseDirectory, "Karu.Validator.dll");
        var dotnet = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet";
        var psi = new ProcessStartInfo(dotnet, [dll, "validate", folder]) { RedirectStandardOutput = true, RedirectStandardError = true };
        using var p = Process.Start(psi)!;
        var output = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
        p.WaitForExit();
        return (p.ExitCode, output);
    }

    [Fact]
    public void Clean_model_exits_zero()
    {
        var (exit, output) = Run(Paths.Sample);
        Assert.True(exit == 0, output);
        Assert.Contains("model is valid", output);
    }

    [Fact]
    public void Broken_model_exits_non_zero_with_file_line_col()
    {
        var (exit, output) = Run(Path.Combine(Paths.Fixtures, "layer-app-references-ui"));
        Assert.Equal(1, exit);
        Assert.Matches(@"features/orders/orders\.app\.yaml:19:11: error KARU401: ", output);
    }
}
