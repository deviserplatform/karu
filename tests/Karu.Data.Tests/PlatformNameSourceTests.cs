using System.Text.RegularExpressions;
using Karu.Data.Platform;
using Xunit;

namespace Karu.Data.Tests;

/// <summary>add-platform-schema D6: platform table and journal names are spelled in <c>PlatformNames.cs</c> only; every other
/// place under <c>src/</c> asks <see cref="PlatformNames"/>, so a schema cannot be bypassed by a stray literal.</summary>
public sealed partial class PlatformNameSourceTests
{
    // PlatformNames.cs owns the names. SignInPage.cs: its HTML form field "karu_user" is not a table.
    private static readonly string[] AllowList =
    [
        "src/Karu.Data/Platform/PlatformNames.cs",
        "src/Karu.DevIdentityServer/SignInPage.cs",
    ];

    [GeneratedRegex(@"(?:@\$?|\$@|\$)?""(?:[^""\\]|\\.)*""")]
    private static partial Regex Literal();

    [Fact]
    public void No_platform_name_is_a_string_literal_outside_PlatformNames()
    {
        var root = RepositoryRoot();
        var failures = new List<string>();
        foreach (var file in Directory.EnumerateFiles(Path.Combine(root, "src"), "*.cs", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(root, file).Replace('\\', '/');
            if (relative.Split('/').Any(part => part is "bin" or "obj")) continue;
            if (AllowList.Contains(relative)) continue;
            failures.AddRange(Scan(relative, File.ReadAllText(file)));
        }
        Assert.True(failures.Count == 0, "Platform names must come from PlatformNames:\n" + string.Join("\n", failures));
    }

    [Fact]
    public void A_stray_literal_is_reported_with_file_line_and_name()
    {
        const string sample = "namespace X;\nclass C\n{\n    string Sql = \"SELECT * FROM karu_job_run\";\n}\n";
        var found = Scan("src/Karu.Data/Strays.cs", sample);
        var message = Assert.Single(found);
        Assert.Contains("src/Karu.Data/Strays.cs", message);
        Assert.Contains(":4:", message);
        Assert.Contains("karu_job_run", message);
    }

    [Fact]
    public void Names_in_comments_longer_identifiers_and_other_prefixes_pass()
    {
        const string sample = """
            // "karu_user" in a comment
            /// <summary>Rows of "karu_job_run".</summary>
            class C
            {
                string a = "karu_review";
                string b = "karu_new_" + "x";
                string c = "karu_";
                string d = "karu_dev_user";
                string e = "karu_job_run_extra";
                string f = "prefix_karu_user";
                string g = "karu_userish";
            }
            """;
        Assert.Empty(Scan("src/x.cs", sample));
    }

    [Fact]
    public void Every_platform_table_journal_verbatim_and_interpolated_literal_is_caught()
    {
        foreach (var name in PlatformNames.All)
        {
            Assert.Single(Scan("f.cs", $"var s = \"SELECT * FROM {name} x\";"));
            Assert.Single(Scan("f.cs", $"var s = \"\\\"{name}\\\"\";"));
            Assert.Single(Scan("f.cs", $"var s = $\"DELETE FROM {name} WHERE id = {{id}}\";"));
            Assert.Single(Scan("f.cs", $"var s = @\"x {name}\";"));
            Assert.Single(Scan("f.cs", $"var s = \"\"\"\n    FROM {name}\n    \"\"\";"));
        }
    }

    /// <summary>Returns <c>file:line: 'name'</c> for every platform name inside a string literal of a non-comment line.</summary>
    internal static List<string> Scan(string file, string text)
    {
        var found = new List<string>();
        var lines = text.Split('\n');
        var inRaw = false;
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            var trimmed = line.TrimStart();
            var raws = Regex.Matches(line, "\"\"\"").Count;
            string literals;
            if (inRaw) literals = line;
            else if (trimmed.StartsWith("//", StringComparison.Ordinal)) { continue; }
            else literals = string.Concat(Literal().Matches(line).Select(m => m.Value + "\n"));
            if (raws % 2 == 1) inRaw = !inRaw;
            foreach (var name in PlatformNames.All)
                if (Regex.IsMatch(literals, $"(?<![A-Za-z0-9_]){Regex.Escape(name)}(?![A-Za-z0-9_])"))
                    found.Add($"{file}:{i + 1}: '{name}'");
        }
        return found;
    }

    private static string RepositoryRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "Karu.slnx"))) return dir.FullName;
        throw new InvalidOperationException("Karu.slnx not found above " + AppContext.BaseDirectory);
    }
}
