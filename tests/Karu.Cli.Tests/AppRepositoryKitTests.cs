using System.Text.Json;
using System.Text.RegularExpressions;
using Karu.Cli;
using Karu.Model.Diagnostics;
using Karu.Data.Providers;
using Karu.Model;

namespace Karu.Cli.Tests;

/// <summary>add-ci-and-governance D9: the app repository kit shipped in samples/backoffice (editor schema mapping,
/// recommended extension, validate task, agent guide, ownership example) and its guarantee that the kit never
/// changes what the model loader sees. Everything that runs the CLI works on temp copies.</summary>
[Collection(CliCollection.Name)]
public sealed class AppRepositoryKitTests : IDisposable
{
    readonly string _tmp = Path.Combine(Path.GetTempPath(), "karu-cli-kit-" + Guid.NewGuid().ToString("N"));

    public AppRepositoryKitTests() => Directory.CreateDirectory(_tmp);

    public void Dispose()
    {
        try { Directory.Delete(_tmp, true); } catch (IOException) { }
    }

    // ---- fixtures -------------------------------------------------------------------------------------------------

    static string Sample => MigrationsCheckCommandTests.SamplePath();
    static string Kit(string relative) => Path.Combine(Sample, relative);

    static readonly string[] KitFiles = [".vscode", "AGENTS.md", "CODEOWNERS.example"];

    static bool Skipped(string name) => name is "bin" or "obj" or "data";

    static void CopyDir(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var f in Directory.GetFiles(from)) File.Copy(f, Path.Combine(to, Path.GetFileName(f)));
        foreach (var d in Directory.GetDirectories(from).Where(d => Path.GetFileName(d) != "data"))
            CopyDir(d, Path.Combine(to, Path.GetFileName(d)));
    }

    /// <summary>A copy of the sample without data/ (the built extension bin/obj stay: validate loads them), optionally without the kit files.</summary>
    string CopySample(string name, bool withKit = true)
    {
        var copy = Path.Combine(_tmp, name);
        CopyDir(Sample, copy);
        if (!withKit)
            foreach (var k in KitFiles)
            {
                var p = Path.Combine(copy, k);
                if (Directory.Exists(p)) Directory.Delete(p, true); else File.Delete(p);
            }
        return copy;
    }

    static JsonElement Jsonc(string relative)
    {
        var options = new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };
        using var doc = JsonDocument.Parse(File.ReadAllText(Kit(relative)), options);
        return doc.RootElement.Clone();
    }

    /// <summary>The guide's glob subset: <c>**/</c> any folders (or none), <c>*</c> within one path segment.</summary>
    static Regex Glob(string glob) => new("^" + Regex.Escape(glob).Replace(@"\*\*/", "(?:.*/)?").Replace(@"\*", "[^/]*") + "$");

    static IEnumerable<string> SampleYamlFiles() =>
        Directory.EnumerateFiles(Sample, "*.yaml", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(Sample, f).Replace('\\', '/'))
            .Where(f => !f.Split('/').Any(Skipped))
            .Order(StringComparer.Ordinal);

    /// <summary>The schema <c>karu validate</c> checks a file against, by the design D9 table.</summary>
    static string ExpectedSchema(string file)
    {
        if (file.StartsWith("infra/", StringComparison.Ordinal))
            return Path.GetFileNameWithoutExtension(file) + ".schema.json";
        if (file.EndsWith(".app.yaml", StringComparison.Ordinal)) return "app.schema.json";
        if (file.EndsWith(".ui.yaml", StringComparison.Ordinal)) return "ui.schema.json";
        if (file.EndsWith(".scenarios.yaml", StringComparison.Ordinal)) return "scenarios.schema.json";
        Assert.Equal("app.yaml", file);
        return "manifest.schema.json";
    }

    static Dictionary<string, string[]> SchemaMap() =>
        Jsonc(".vscode/settings.json").GetProperty("yaml.schemas").EnumerateObject()
            .ToDictionary(p => p.Name, p => p.Value.EnumerateArray().Select(g => g.GetString()!).ToArray());

    static string[] Lines(string text) => text.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.TrimEnd('\r')).ToArray();

    // ---- 3.1 settings.json ----------------------------------------------------------------------------------------

    [Fact]
    public void Every_sample_yaml_file_matches_exactly_one_glob_and_it_maps_the_schema_validate_uses()
    {
        var map = SchemaMap();
        var files = SampleYamlFiles().ToList();
        Assert.Equal(12, files.Count); // app.yaml, 2 x 3 feature files, 5 infra files: a new file must be mapped on purpose
        foreach (var file in files)
        {
            var hits = map.SelectMany(m => m.Value.Where(g => Glob(g).IsMatch(file)).Select(_ => m.Key)).ToList();
            var schema = Assert.Single(hits);
            Assert.Equal("../../schemas/" + ExpectedSchema(file), schema);
        }
    }

    [Fact]
    public void Every_mapped_schema_path_exists_from_the_sample_folder_and_has_a_glob()
    {
        var map = SchemaMap();
        Assert.Equal(10, map.Count);
        foreach (var (path, globs) in map)
        {
            Assert.NotEmpty(globs);
            Assert.True(File.Exists(Path.GetFullPath(Path.Combine(Sample, path))), path);
        }
        // no schema file of schemas/ is left unmapped
        var all = Directory.GetFiles(Path.GetFullPath(Path.Combine(Sample, "..", "..", "schemas")), "*.schema.json")
            .Select(f => Path.GetFileName(f)!).Order(StringComparer.Ordinal).ToList();
        Assert.Equal(all, map.Keys.Select(f => Path.GetFileName(f)!).Order(StringComparer.Ordinal).ToList());
    }

    [Fact]
    public void Glob_conversion_is_strict_enough_to_tell_the_kinds_apart()
    {
        Assert.Matches(Glob("**/app.yaml"), "app.yaml");
        Assert.DoesNotMatch(Glob("**/app.yaml"), "features/catalogue/catalogue.app.yaml");
        Assert.Matches(Glob("**/*.app.yaml"), "features/catalogue/catalogue.app.yaml");
        Assert.DoesNotMatch(Glob("infra/jobs.yaml"), "other/infra/jobs.yaml");
    }

    [Fact]
    public void Editor_settings_are_offline_yaml_1_2()
    {
        var s = Jsonc(".vscode/settings.json");
        Assert.Equal("1.2", s.GetProperty("yaml.yamlVersion").GetString());
        Assert.True(s.GetProperty("yaml.validate").GetBoolean());
        Assert.True(s.GetProperty("yaml.completion").GetBoolean());
        Assert.True(s.GetProperty("yaml.hover").GetBoolean());
        Assert.Equal(JsonValueKind.False, s.GetProperty("yaml.schemaStore.enable").ValueKind);
        Assert.Equal(JsonValueKind.False, s.GetProperty("yaml.kubernetesCRDStore.enable").ValueKind);
        var exclude = s.GetProperty("files.exclude");
        foreach (var hidden in new[] { "**/bin", "**/obj", "data" }) Assert.True(exclude.GetProperty(hidden).GetBoolean(), hidden);
    }

    // ---- 3.1 extensions.json and tasks.json -----------------------------------------------------------------------

    [Fact]
    public void Extensions_recommend_exactly_the_yaml_extension()
    {
        var recommendations = Jsonc(".vscode/extensions.json").GetProperty("recommendations").EnumerateArray().Select(e => e.GetString()!).ToList();
        Assert.Equal(["redhat.vscode-yaml"], recommendations);
    }

    [Fact]
    public void Validate_task_is_the_default_build_task_running_karu_validate_on_the_workspace()
    {
        var tasks = Jsonc(".vscode/tasks.json").GetProperty("tasks");
        Assert.Equal(["Karu: validate model", "Karu: format model"], tasks.EnumerateArray().Select(t => t.GetProperty("label").GetString()!).ToArray());
        var task = tasks[0];
        Assert.Equal("Karu: validate model", task.GetProperty("label").GetString());
        Assert.Equal("process", task.GetProperty("type").GetString());
        Assert.Equal("dotnet", task.GetProperty("command").GetString());
        Assert.Equal(["run", "--project", "${workspaceFolder}/../../src/Karu.Cli", "--", "validate", "${workspaceFolder}"],
            task.GetProperty("args").EnumerateArray().Select(a => a.GetString()!).ToArray());
        Assert.Equal("build", task.GetProperty("group").GetProperty("kind").GetString());
        Assert.True(task.GetProperty("group").GetProperty("isDefault").GetBoolean());
        Assert.Equal("${env:HOME}/.dotnet:${env:PATH}", task.GetProperty("linux").GetProperty("options").GetProperty("env").GetProperty("PATH").GetString());
        Assert.True(File.Exists(Path.GetFullPath(Path.Combine(Sample, "..", "..", "src", "Karu.Cli", "Karu.Cli.csproj"))));

        var matcher = task.GetProperty("problemMatcher");
        Assert.Equal("karu", matcher.GetProperty("owner").GetString());
        Assert.Equal("karu", matcher.GetProperty("source").GetString());
        Assert.Equal(["relative", "${workspaceFolder}"], matcher.GetProperty("fileLocation").EnumerateArray().Select(a => a.GetString()!).ToArray());
        Assert.Equal(@"^(.+):(\d+):(\d+): (error|warning) (KARU\d+): (.*)$", matcher.GetProperty("pattern").GetProperty("regexp").GetString());
    }

    /// <summary>add-model-format group 3: the format task runs karu fmt on the workspace; it is not the build task.</summary>
    [Fact]
    public void Format_task_runs_karu_fmt_on_the_workspace()
    {
        var task = Jsonc(".vscode/tasks.json").GetProperty("tasks")[1];
        Assert.Equal("process", task.GetProperty("type").GetString());
        Assert.Equal("dotnet", task.GetProperty("command").GetString());
        Assert.Equal(["run", "--project", "${workspaceFolder}/../../src/Karu.Cli", "--", "fmt", "${workspaceFolder}"],
            task.GetProperty("args").EnumerateArray().Select(a => a.GetString()!).ToArray());
        Assert.False(task.TryGetProperty("group", out _));
        Assert.Equal("${env:HOME}/.dotnet:${env:PATH}", task.GetProperty("linux").GetProperty("options").GetProperty("env").GetProperty("PATH").GetString());
        Assert.Contains("karu fmt .", GuideCommands());
    }

    [Fact]
    public void Problem_matcher_reads_every_line_of_real_validate_output()
    {
        var copy = CopySample("misspelled");
        var manifest = Path.Combine(copy, "app.yaml");
        var text = File.ReadAllText(manifest);
        Assert.Contains("features: [catalogue, customers]", text);
        File.WriteAllText(manifest, text.Replace("features: [catalogue, customers]", "features: [catalogue, custmers]"));

        var pattern = Jsonc(".vscode/tasks.json").GetProperty("tasks")[0].GetProperty("problemMatcher").GetProperty("pattern");
        var regex = new Regex(pattern.GetProperty("regexp").GetString()!);
        int Group(string key) => pattern.GetProperty(key).GetInt32();

        var (code, output, _) = MigrationsCheckCommandTests.Run("validate", copy);
        Assert.Equal(1, code);
        var diagnostics = ModelLoader.Load(copy, DataSources.Known).Diagnostics;
        var lines = Lines(output);
        Assert.True(diagnostics.Count >= 3, output); // an error, a warning and a second error, so both severities are covered
        Assert.Contains(diagnostics, d => d.Severity == Severity.Warning);
        Assert.Contains(diagnostics, d => d.Severity == Severity.Error && d.Code == "KARU601");
        Assert.Equal(diagnostics.Count + 1, lines.Length); // the diagnostics and the summary line

        for (var i = 0; i < diagnostics.Count; i++)
        {
            var d = diagnostics[i];
            var m = regex.Match(lines[i]);
            Assert.True(m.Success, lines[i]);
            Assert.Equal(d.File, m.Groups[Group("file")].Value);
            Assert.Equal(d.Line, int.Parse(m.Groups[Group("line")].Value));
            Assert.Equal(d.Col, int.Parse(m.Groups[Group("column")].Value));
            Assert.Equal(d.Severity.ToString().ToLowerInvariant(), m.Groups[Group("severity")].Value);
            Assert.Equal(d.Code, m.Groups[Group("code")].Value);
            Assert.Equal(d.Message, m.Groups[Group("message")].Value);
        }
        Assert.False(regex.IsMatch(lines[^1]), "the summary line is not a Problems entry");
    }

    // ---- 3.2 AGENTS.md --------------------------------------------------------------------------------------------

    static string Guide => File.ReadAllText(Kit("AGENTS.md"));

    /// <summary>Every line of a fenced code block of the guide that starts with <c>karu </c>.</summary>
    static List<string> GuideCommands()
    {
        var commands = new List<string>();
        var inBlock = false;
        foreach (var line in Lines(Guide))
        {
            if (line.StartsWith("```", StringComparison.Ordinal)) { inBlock = !inBlock; continue; }
            if (inBlock && line.StartsWith("karu ", StringComparison.Ordinal)) commands.Add(line.Trim());
        }
        return commands;
    }

    /// <summary>The command lines of <see cref="Program.Usage"/>: the words before the first column of two spaces.</summary>
    static List<string> UsageShapes() =>
        Lines(Program.Usage).SkipWhile(l => l != "Commands:").Skip(1).TakeWhile(l => l.StartsWith("  ", StringComparison.Ordinal))
            .Select(l => Regex.Split(l.Trim(), @"\s{2,}")[0]).ToList();

    [Fact]
    public void Guide_has_its_sections_in_order()
    {
        var headings = Lines(Guide).Where(l => l.StartsWith("## ", StringComparison.Ordinal)).Select(l => l[3..]).ToList();
        Assert.Equal(["Layout", "Ownership", "Naming", "Rules", "Commands", "Generated migrations", "Commit trailers"],
            headings.Take(7).ToList());
        Assert.True(Lines(Guide).Length <= 120, "design D9: the guide stays under ~120 lines");
    }

    [Fact]
    public void Guide_names_every_command_the_cli_usage_lists_with_its_argument_shape()
    {
        var commands = GuideCommands();
        var shapes = UsageShapes();
        Assert.NotEmpty(shapes);
        // The five D9 commands are all present.
        foreach (var verb in new[] { "validate", "test", "migrations add", "migrations check", "migrate" })
            Assert.Contains(commands, c => c.StartsWith("karu " + verb + " ", StringComparison.Ordinal));

        foreach (var command in commands)
        {
            var words = command.Split(' ', StringSplitOptions.RemoveEmptyEntries).Skip(1).ToList();
            var match = shapes.Select(s => s.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList())
                .Where(s => s.TakeWhile(w => !w.StartsWith('<') && !w.StartsWith('[')).Count() is var n
                            && words.Count >= n && words.Take(n).SequenceEqual(s.Take(n)))
                .OrderByDescending(s => s.TakeWhile(w => !w.StartsWith('<') && !w.StartsWith('[')).Count())
                .FirstOrDefault();
            Assert.True(match != null, $"'{command}' names no command of Program.Usage");

            var literal = match.TakeWhile(w => !w.StartsWith('<') && !w.StartsWith('[')).Count();
            var shape = string.Join(' ', match.Skip(literal));
            var required = Regex.Matches(Regex.Replace(shape, @"\[[^\]]*\]", ""), "<[^>]+>").Count;
            var optionalPositional = Regex.Matches(shape, @"\[(?!--)[^\]]*\]").Count;
            var args = words.Skip(literal).ToList();
            Assert.True(args.Count >= required && args.Count <= required + optionalPositional,
                $"'{command}' does not fit the argument shape '{shape}'");
        }
    }

    [Fact]
    public void Guide_validate_and_migrations_check_lines_exit_0_on_the_sample()
    {
        var copy = CopySample("guide");
        var commands = GuideCommands();
        Assert.Contains("karu validate .", commands);
        Assert.Contains("karu migrations check .", commands);

        foreach (var command in commands.Where(c => c is "karu validate ." or "karu migrations check ."))
        {
            // the guide runs from the app root, where "." is the sample folder
            var args = command.Split(' ').Skip(1).Select(a => a == "." ? copy : a).ToArray();
            var (code, output, error) = MigrationsCheckCommandTests.Run(args);
            Assert.True(code == 0, $"{command}: {output}{error}");
        }
    }

    [Fact]
    public void Guide_mentions_the_folders_the_trailer_and_the_hand_edit_rule()
    {
        var guide = Guide;
        foreach (var folder in new[] { "features/", "infra/", "themes/", "extensions/", "migrations/", "data/", "app.yaml" })
            Assert.Contains("`" + folder, guide);
        foreach (var folder in new[] { "features", "infra", "themes", "extensions", "migrations" })
            Assert.True(Directory.Exists(Kit(folder)), folder + " is a real sample folder");

        Assert.Contains("Requested-by: <name> <email>", guide);
        Assert.Contains("Never hand-edit a generated migration", guide);
        Assert.Contains("commit message says so and why", guide);
        Assert.Contains("karu_review(...)", guide);
        Assert.Contains("CODEOWNERS.example", guide);
        Assert.Contains("`Feature.Element`", guide);
        Assert.Contains("YAML holds configuration only", guide);
        Assert.Contains("C# extensions", guide);
        Assert.Contains("pure SQL", guide);
    }

    // ---- 3.2 CODEOWNERS.example -----------------------------------------------------------------------------------

    [Fact]
    public void Codeowners_example_lists_exactly_the_four_owners_and_says_how_to_use_it()
    {
        var all = Lines(File.ReadAllText(Kit("CODEOWNERS.example")));
        var comments = all.Where(l => l.StartsWith('#')).ToList();
        Assert.Contains(comments, c => c.Contains(".github/CODEOWNERS") && c.Contains("replace the placeholder teams"));

        var rules = all.Where(l => !l.StartsWith('#') && l.Trim().Length > 0).Select(l => l.Split(' ', StringSplitOptions.RemoveEmptyEntries)).ToList();
        Assert.Equal(
            [
                ["/features/", "@your-org/business-analysts"],
                ["/themes/", "@your-org/designers"],
                ["/extensions/", "@your-org/developers"],
                ["/migrations/", "@your-org/developers"],
            ],
            rules);
    }

    // ---- 3.3 the kit does not change the model --------------------------------------------------------------------

    [Fact]
    public void Kit_files_are_present_in_the_sample_and_absent_from_the_stripped_copy()
    {
        foreach (var k in KitFiles) Assert.True(File.Exists(Kit(k)) || Directory.Exists(Kit(k)), k);
        var bare = CopySample("bare-check", withKit: false);
        foreach (var k in KitFiles) Assert.False(File.Exists(Path.Combine(bare, k)) || Directory.Exists(Path.Combine(bare, k)), k);
    }

    [Fact]
    public void Validate_ui_and_migrations_check_are_identical_with_and_without_the_kit()
    {
        var with = CopySample("with-kit");
        var without = CopySample("without-kit", withKit: false);
        foreach (var args in new[] { new[] { "validate" }, new[] { "ui" }, new[] { "migrations", "check" } })
        {
            var a = MigrationsCheckCommandTests.Run([.. args, with]);
            var b = MigrationsCheckCommandTests.Run([.. args, without]);
            Assert.Equal(0, a.Code);
            Assert.Equal(b, a);
            Assert.NotEmpty(a.Out);
        }
        Assert.Equal("model is valid\n", MigrationsCheckCommandTests.Run("validate", with).Out.ReplaceLineEndings("\n"));
    }

    [Fact]
    public void Loaded_model_ignores_kit_files_even_when_they_are_junk()
    {
        var copy = CopySample("junk");
        File.WriteAllText(Path.Combine(copy, "AGENTS.md"), "# not a model\nfeatures: [nothing]\n");
        File.WriteAllText(Path.Combine(copy, "CODEOWNERS.example"), "garbage\n");
        File.WriteAllText(Path.Combine(copy, ".vscode", "settings.json"), "{ not json");
        var result = MigrationsCheckCommandTests.Run("validate", copy);
        Assert.Equal((0, "model is valid\n"), (result.Code, result.Out.ReplaceLineEndings("\n")));
    }
}
