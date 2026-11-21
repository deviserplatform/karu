namespace Karu.Tools.Tests;

[Collection("tools")]
public sealed class LicenceCheckTests
{
    // ---- tool contract -------------------------------------------------------------------------

    [Fact]
    public void Help_prints_usage_and_exits_0()
    {
        var result = ToolRunner.Run("licence-check", "--help");
        Assert.Equal(0, result.ExitCode);
        Assert.Contains("usage: licence-check [--root <dir>] [--allow <file>]", result.Stdout);
    }

    [Theory]
    [InlineData("--bogus")]
    [InlineData("--root")]
    [InlineData("--allow")]
    [InlineData("positional")]
    public void Bad_arguments_exit_2(string argument)
    {
        var result = ToolRunner.Run("licence-check", argument);
        Assert.Equal(2, result.ExitCode);
        Assert.Contains("usage: licence-check", result.Stderr);
    }

    [Fact]
    public void Missing_allow_list_fails()
    {
        using var f = new LicenceFixture();
        File.Delete(f.AllowFile);
        var result = f.Run();
        Assert.Equal(1, result.ExitCode);
        Assert.Contains("allow list", result.Stdout);
        Assert.Contains("not found", result.Stdout);
    }

    // ---- allow list ----------------------------------------------------------------------------

    [Fact]
    public void Exception_without_a_reason_fails_naming_its_line_and_checks_no_package()
    {
        using var f = new LicenceFixture();
        f.Project("App", ["A/1.0.0"]);
        f.PackageWithExpression("A", "1.0.0", "GPL-3.0-only");
        f.Allow(string.Concat(Enumerable.Repeat("# comment\n", 11)) + "exception: npm | left-pad | WTFPL |\nMIT\n");
        var result = f.Run();
        Assert.Equal(1, result.ExitCode);
        Assert.Contains("allow.txt:12: exception for npm left-pad has no reason", result.Stdout);
        Assert.Contains("licence check failed: allow list has 1 error(s)", result.Stdout);
        Assert.DoesNotContain("GPL-3.0-only", result.Stdout); // package A was not checked
    }

    [Theory]
    [InlineData("exception: gem | rails | MIT | because", "unknown ecosystem 'gem'")]
    [InlineData("exception: npm | left-pad | WTFPL", "malformed exception line")]
    [InlineData("exception: npm | | WTFPL | reason", "no package name")]
    [InlineData("exception: npm | left-pad | | reason", "no licence")]
    [InlineData("MIT OR Apache-2.0", "malformed line")]
    [InlineData("exceptional: x", "malformed line")]
    public void Malformed_allow_list_lines_name_their_line(string line, string expected)
    {
        using var f = new LicenceFixture();
        f.Allow("MIT\n\n" + line + "\n");
        var result = f.Run();
        Assert.Equal(1, result.ExitCode);
        Assert.Contains("allow.txt:3: ", result.Stdout);
        Assert.Contains(expected, result.Stdout);
    }

    [Fact]
    public void Allow_list_ignores_blank_and_comment_lines_and_matches_ids_case_insensitively()
    {
        using var f = new LicenceFixture("\n# note\n   \nmit\n");
        f.Npm("a", "a", "1.0.0", "MIT");
        var result = f.Run();
        Assert.Equal(0, result.ExitCode);
        Assert.Equal("licence check passed: 0 NuGet and 1 npm packages", result.Stdout.Trim());
    }

    // ---- NuGet ---------------------------------------------------------------------------------

    [Fact]
    public void Transitive_package_with_a_disallowed_licence_fails()
    {
        using var f = new LicenceFixture();
        f.Project("App", ["A/1.0.0", "B/2.1.0"]); // the assets file lists direct and transitive packages alike
        f.PackageWithExpression("A", "1.0.0", "MIT");
        f.PackageWithExpression("B", "2.1.0", "GPL-3.0-only");
        var result = f.Run();
        Assert.Equal(1, result.ExitCode);
        Assert.Contains("nuget B 2.1.0: licence 'GPL-3.0-only' is not allowed", result.Stdout);
        Assert.DoesNotContain("nuget A", result.Stdout);
        Assert.Contains("licence check failed: 1 package(s)", result.Stdout);
    }

    [Fact]
    public void Packages_of_referenced_projects_are_checked_and_projects_are_visited_once()
    {
        using var f = new LicenceFixture();
        f.Project("App", ["A/1.0.0"], ["../Lib/Lib.csproj"]);
        f.Project("Lib", ["C/3.0.0"], ["../Deep/Deep.csproj"]);
        f.Project("Deep", ["D/4.0.0", "A/1.0.0"], ["../Lib/Lib.csproj"]); // a cycle must not loop
        f.PackageWithExpression("A", "1.0.0", "MIT");
        f.PackageWithExpression("C", "3.0.0", "MIT");
        f.PackageWithExpression("D", "4.0.0", "AGPL-3.0-only");
        var result = f.Run();
        Assert.Equal(1, result.ExitCode);
        Assert.Contains("nuget D 4.0.0: licence 'AGPL-3.0-only' is not allowed", result.Stdout);
        Assert.Contains("licence check failed: 1 package(s)", result.Stdout);
    }

    [Fact]
    public void Referenced_project_outside_the_solution_is_followed()
    {
        using var f = new LicenceFixture();
        f.Project("App", [], ["../Hidden/Hidden.csproj"]);
        var hidden = Path.Combine(f.Root, "src", "Hidden");
        Directory.CreateDirectory(Path.Combine(hidden, "obj"));
        File.WriteAllText(Path.Combine(hidden, "obj", "project.assets.json"),
            $"{{\"libraries\":{{\"X/1.0.0\":{{\"type\":\"package\",\"path\":\"x/1.0.0\"}}}},\"packageFolders\":{{\"{f.PackageCache.Replace("\\", "\\\\")}\":{{}}}}}}");
        f.PackageWithExpression("X", "1.0.0", "SSPL-1.0");
        var result = f.Run();
        Assert.Equal(1, result.ExitCode);
        Assert.Contains("nuget X 1.0.0: licence 'SSPL-1.0' is not allowed", result.Stdout);
    }

    [Fact]
    public void Url_only_nuspec_reports_the_url()
    {
        using var f = new LicenceFixture();
        f.Project("App", ["U/1.2.3"]);
        f.Package("U", "1.2.3", "<licenseUrl>https://example.org/l.txt</licenseUrl>");
        var result = f.Run();
        Assert.Equal(1, result.ExitCode);
        Assert.Contains("nuget U 1.2.3: licence 'url:https://example.org/l.txt' is not allowed", result.Stdout);
    }

    [Fact]
    public void File_licence_reports_the_file_path()
    {
        using var f = new LicenceFixture();
        f.Project("App", ["F/1.0.0"]);
        f.Package("F", "1.0.0", "<license type=\"file\">LICENSE.txt</license>");
        var result = f.Run();
        Assert.Equal(1, result.ExitCode);
        Assert.Contains("nuget F 1.0.0: licence 'file:LICENSE.txt' is not allowed", result.Stdout);
    }

    [Fact]
    public void Nuspec_without_any_licence_reports_none()
    {
        using var f = new LicenceFixture();
        f.Project("App", ["N/1.0.0"]);
        f.Package("N", "1.0.0");
        var result = f.Run();
        Assert.Equal(1, result.ExitCode);
        Assert.Contains("nuget N 1.0.0: licence 'none' is not allowed", result.Stdout);
    }

    [Fact]
    public void Licence_expression_wins_over_the_deprecation_url()
    {
        using var f = new LicenceFixture();
        f.Project("App", ["E/1.0.0"]);
        f.Package("E", "1.0.0", "<licenseUrl>https://aka.ms/deprecateLicenseUrl</licenseUrl><license type=\"expression\">MIT</license>");
        var result = f.Run();
        Assert.Equal(0, result.ExitCode);
        Assert.Equal("licence check passed: 1 NuGet and 0 npm packages", result.Stdout.Trim());
    }

    [Fact]
    public void A_url_exception_allows_exactly_that_package_and_licence()
    {
        using var f = new LicenceFixture(LicenceFixture.DefaultAllow +
            "exception: nuget | U | url:https://example.org/l.txt | MIT at that URL\n");
        f.Project("App", ["U/1.2.3", "V/1.0.0"]);
        f.Package("U", "1.2.3", "<licenseUrl>https://example.org/l.txt</licenseUrl>");
        f.Package("V", "1.0.0", "<licenseUrl>https://example.org/l.txt</licenseUrl>");
        var result = f.Run();
        Assert.Equal(1, result.ExitCode);
        Assert.DoesNotContain("nuget U", result.Stdout);
        Assert.Contains("nuget V 1.0.0: licence 'url:https://example.org/l.txt' is not allowed", result.Stdout);
    }

    [Fact]
    public void Not_restored_project_fails_with_the_restore_hint()
    {
        using var f = new LicenceFixture();
        f.Project("App", restored: false);
        var result = f.Run();
        Assert.Equal(1, result.ExitCode);
        Assert.Contains("src/App/App.csproj", result.Stdout.Replace('\\', '/'));
        Assert.Contains("run 'dotnet restore Karu.slnx'", result.Stdout);
        Assert.Contains("licence check failed: 1 package(s)", result.Stdout);
    }

    [Fact]
    public void Missing_nuspec_fails_with_the_restore_hint()
    {
        using var f = new LicenceFixture();
        f.Project("App", ["Gone/1.0.0"]);
        var result = f.Run();
        Assert.Equal(1, result.ExitCode);
        Assert.Contains("nuget Gone 1.0.0: .nuspec not found", result.Stdout);
        Assert.Contains("run 'dotnet restore Karu.slnx'", result.Stdout);
    }

    [Fact]
    public void Missing_solution_fails()
    {
        using var f = new LicenceFixture();
        File.Delete(Path.Combine(f.Root, "Karu.slnx"));
        var result = f.Run();
        Assert.Equal(1, result.ExitCode);
        Assert.Contains("solution file not found", result.Stdout);
    }

    [Fact]
    public void Nuget_packages_are_deduplicated_across_projects_in_the_count()
    {
        using var f = new LicenceFixture();
        f.Project("One", ["A/1.0.0", "B/1.0.0"]);
        f.Project("Two", ["A/1.0.0"]);
        f.PackageWithExpression("A", "1.0.0", "MIT");
        f.PackageWithExpression("B", "1.0.0", "ISC");
        var result = f.Run();
        Assert.Equal(0, result.ExitCode);
        Assert.Equal("licence check passed: 2 NuGet and 0 npm packages", result.Stdout.Trim());
    }

    // ---- npm -----------------------------------------------------------------------------------

    [Fact]
    public void Nested_scoped_package_with_a_disallowed_licence_fails()
    {
        using var f = new LicenceFixture();
        f.Npm("a", "a", "1.0.0", "MIT");
        f.Npm("a/node_modules/@s/b", "@s/b", "1.0.0", "SSPL-1.0");
        var result = f.Run();
        Assert.Equal(1, result.ExitCode);
        Assert.Contains("npm @s/b 1.0.0: licence 'SSPL-1.0' is not allowed", result.Stdout);
        Assert.DoesNotContain("npm a ", result.Stdout);
    }

    [Fact]
    public void Packages_are_found_at_any_nesting_depth()
    {
        using var f = new LicenceFixture();
        f.Npm("a", "a", "1.0.0", "MIT");
        f.Npm("a/node_modules/b", "b", "1.0.0", "MIT");
        f.Npm("a/node_modules/b/node_modules/c", "c", "1.0.0", "MIT");
        f.Npm("a/node_modules/b/node_modules/c/node_modules/@t/d", "@t/d", "2.0.0", "Proprietary");
        var result = f.Run();
        Assert.Equal(1, result.ExitCode);
        Assert.Contains("npm @t/d 2.0.0: licence 'Proprietary' is not allowed", result.Stdout);
    }

    [Fact]
    public void Missing_node_modules_fails_with_the_npm_ci_hint()
    {
        using var f = new LicenceFixture();
        Directory.Delete(Path.Combine(f.Root, "web", "node_modules"));
        var result = f.Run();
        Assert.Equal(1, result.ExitCode);
        Assert.Contains("run 'npm ci' in web/", result.Stdout);
    }

    [Fact]
    public void Dot_entries_and_the_root_package_are_not_checked_and_directories_without_a_manifest_are_ignored()
    {
        using var f = new LicenceFixture();
        File.WriteAllText(Path.Combine(f.Root, "web", "package.json"), "{\"name\":\"app\",\"version\":\"0.0.0\",\"license\":\"GPL-3.0-only\"}");
        f.Npm(".bin", "bin", "1.0.0", "GPL-3.0-only");
        f.Npm(".cache/x", "x", "1.0.0", "GPL-3.0-only");
        File.WriteAllText(Path.Combine(f.Root, "web", "node_modules", ".package-lock.json"), "{\"license\":\"GPL-3.0-only\"}");
        Directory.CreateDirectory(Path.Combine(f.Root, "web", "node_modules", "empty"));
        f.Npm("real", "real", "1.0.0", "MIT");
        var result = f.Run();
        Assert.Equal(0, result.ExitCode);
        Assert.Equal("licence check passed: 0 NuGet and 1 npm packages", result.Stdout.Trim());
    }

    [Fact]
    public void Symlinked_packages_are_checked_but_not_followed()
    {
        using var f = new LicenceFixture();
        var outside = Path.Combine(f.Root, "outside");
        Directory.CreateDirectory(Path.Combine(outside, "node_modules", "inner"));
        File.WriteAllText(Path.Combine(outside, "package.json"), "{\"name\":\"linked\",\"version\":\"1.0.0\",\"license\":\"MIT\"}");
        File.WriteAllText(Path.Combine(outside, "node_modules", "inner", "package.json"), "{\"name\":\"inner\",\"version\":\"1.0.0\",\"license\":\"GPL-3.0-only\"}");
        try { Directory.CreateSymbolicLink(Path.Combine(f.Root, "web", "node_modules", "linked"), outside); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return; } // no symlink right on this host
        var result = f.Run();
        Assert.Equal(0, result.ExitCode);
        Assert.Equal("licence check passed: 0 NuGet and 1 npm packages", result.Stdout.Trim());
    }

    [Fact]
    public void Legacy_licence_forms_are_read()
    {
        using var f = new LicenceFixture();
        f.NpmRaw("obj", "obj", "1.0.0", "\"license\":{\"type\":\"MIT\",\"url\":\"https://x\"}");
        f.NpmRaw("both", "both", "1.0.0", "\"licenses\":[{\"type\":\"MIT\"},{\"type\":\"ISC\"}]");
        f.NpmRaw("mixed", "mixed", "1.0.0", "\"licenses\":[{\"type\":\"MIT\"},{\"type\":\"GPL-2.0\"}]");
        f.NpmRaw("silent", "silent", "1.0.0", null);
        var result = f.Run();
        Assert.Equal(1, result.ExitCode);
        var lines = result.Stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        Assert.Contains("npm mixed 1.0.0: licence 'MIT AND GPL-2.0' is not allowed", lines);
        Assert.Contains("npm silent 1.0.0: licence 'none' is not allowed", lines);
        Assert.DoesNotContain(lines, l => l.StartsWith("npm obj") || l.StartsWith("npm both"));
        Assert.Contains("licence check failed: 2 package(s)", lines);
    }

    [Fact]
    public void Npm_packages_are_deduplicated_by_name_and_version()
    {
        using var f = new LicenceFixture();
        f.Npm("a", "a", "1.0.0", "MIT");
        f.Npm("b/node_modules/a", "a", "1.0.0", "MIT");
        f.Npm("c/node_modules/a", "a", "2.0.0", "MIT");
        f.Npm("d", "d", "1.0.0", "GPL-3.0-only");
        f.Npm("e/node_modules/d", "d", "1.0.0", "GPL-3.0-only");
        f.Npm("b", "b", "1.0.0", "MIT");
        f.Npm("c", "c", "1.0.0", "MIT");
        f.Npm("e", "e", "1.0.0", "MIT");
        var result = f.Run();
        Assert.Equal(1, result.ExitCode);
        Assert.Equal(1, result.Stdout.Split('\n').Count(l => l.StartsWith("npm d 1.0.0")));
        Assert.Contains("licence check failed: 1 package(s)", result.Stdout);
    }

    // ---- licence expressions -------------------------------------------------------------------

    [Theory]
    [InlineData("(MIT OR GPL-3.0-only)", true)] // dual licence
    [InlineData("(GPL-3.0-only OR MIT)", true)]
    [InlineData("(Apache-2.0 AND BSD-3-Clause)", true)] // conjunctive
    [InlineData("MIT AND GPL-3.0-only", false)]
    [InlineData("GPL-3.0-only OR AGPL-3.0-only", false)]
    [InlineData("MIT OR GPL-3.0-only AND AGPL-3.0-only", true)] // AND binds tighter: MIT OR (GPL AND AGPL)
    [InlineData("(MIT OR GPL-3.0-only) AND AGPL-3.0-only", false)]
    [InlineData("(MIT OR GPL-3.0-only) AND (ISC OR AGPL-3.0-only)", true)]
    [InlineData("((MIT))", true)]
    [InlineData("mit", true)] // ids are case-insensitive
    [InlineData("apache-2.0 and bsd-3-clause", true)]
    [InlineData("Mit Or Gpl-3.0-only", true)]
    [InlineData("MIT WITH Classpath-exception-2.0", false)] // only a listed whole term passes
    [InlineData("Classpath-exception-2.0", false)]
    [InlineData("MIT OR", false)] // unparsable
    [InlineData("(MIT", false)]
    [InlineData("MIT)", false)]
    [InlineData("MIT ISC", false)]
    [InlineData("AND MIT", false)]
    [InlineData("MIT OR (GPL-3.0-only", false)]
    [InlineData("MIT WITH", false)]
    [InlineData("()", false)]
    [InlineData("UNLICENSED", false)]
    [InlineData("SEE LICENSE IN LICENSE.md", false)]
    public void Expression_evaluation(string licence, bool passes)
    {
        using var f = new LicenceFixture();
        f.Npm("p", "p", "1.0.0", licence);
        var result = f.Run();
        if (passes)
        {
            Assert.Equal(0, result.ExitCode);
            Assert.Equal("licence check passed: 0 NuGet and 1 npm packages", result.Stdout.Trim());
        }
        else
        {
            Assert.Equal(1, result.ExitCode);
            Assert.Contains($"npm p 1.0.0: licence '{licence}' is not allowed", result.Stdout);
        }
    }

    [Fact]
    public void A_listed_with_term_passes_as_a_whole_only()
    {
        using var f = new LicenceFixture(LicenceFixture.DefaultAllow + "Apache-2.0 WITH LLVM-exception\n");
        f.Npm("a", "a", "1.0.0", "Apache-2.0 WITH LLVM-exception");
        f.Npm("b", "b", "1.0.0", "Apache-2.0 WITH Other-exception");
        var result = f.Run();
        Assert.Equal(1, result.ExitCode);
        Assert.DoesNotContain("npm a ", result.Stdout);
        Assert.Contains("npm b 1.0.0: licence 'Apache-2.0 WITH Other-exception' is not allowed", result.Stdout);
    }

    [Fact]
    public void An_exception_rescues_an_unparsable_expression()
    {
        using var f = new LicenceFixture(LicenceFixture.DefaultAllow + "exception: npm | odd | MIT OR (| reviewed by hand\n");
        f.Npm("odd", "odd", "1.0.0", "MIT OR (");
        var result = f.Run();
        Assert.Equal(0, result.ExitCode);
    }

    [Fact]
    public void An_exception_applies_to_its_exact_licence_only()
    {
        using var f = new LicenceFixture(LicenceFixture.DefaultAllow + "exception: npm | caniuse-lite | CC-BY-4.0 | browser data\n");
        f.Npm("caniuse-lite", "caniuse-lite", "1.0.30001", "CC-BY-SA-4.0");
        var result = f.Run();
        Assert.Equal(1, result.ExitCode);
        Assert.Contains("npm caniuse-lite 1.0.30001: licence 'CC-BY-SA-4.0' is not allowed", result.Stdout);
    }

    [Fact]
    public void An_exception_covers_every_version_and_nesting_of_its_package()
    {
        using var f = new LicenceFixture(LicenceFixture.DefaultAllow + "exception: npm | caniuse-lite | CC-BY-4.0 | browser data\n");
        f.Npm("caniuse-lite", "caniuse-lite", "1.0.30001", "CC-BY-4.0");
        f.Npm("x", "x", "1.0.0", "MIT");
        f.Npm("x/node_modules/caniuse-lite", "caniuse-lite", "1.0.1", "CC-BY-4.0");
        var result = f.Run();
        Assert.Equal(0, result.ExitCode);
        Assert.DoesNotContain("warning", result.Stdout);
    }

    [Fact]
    public void An_exception_is_ecosystem_specific()
    {
        using var f = new LicenceFixture(LicenceFixture.DefaultAllow + "exception: nuget | lru-cache | BlueOak-1.0.0 | wrong ecosystem\n");
        f.Npm("lru-cache", "lru-cache", "10.0.0", "BlueOak-1.0.0");
        var result = f.Run();
        Assert.Equal(1, result.ExitCode);
        Assert.Contains("npm lru-cache 10.0.0: licence 'BlueOak-1.0.0' is not allowed", result.Stdout);
        Assert.Contains("warning: exception for nuget lru-cache matched no package", result.Stdout);
    }

    // ---- output --------------------------------------------------------------------------------

    [Fact]
    public void Unused_exception_prints_a_warning_and_does_not_fail()
    {
        using var f = new LicenceFixture(LicenceFixture.DefaultAllow + "exception: npm | not-installed | MPL-2.0 | never used\n");
        f.Npm("a", "a", "1.0.0", "MIT");
        var result = f.Run();
        Assert.Equal(0, result.ExitCode);
        Assert.Contains("warning: exception for npm not-installed matched no package", result.Stdout);
        Assert.Contains("licence check passed: 0 NuGet and 1 npm packages", result.Stdout);
    }

    [Fact]
    public void Failures_are_sorted_and_the_failure_line_counts_them()
    {
        using var f = new LicenceFixture();
        f.Project("App", ["Zed/1.0.0", "Alpha/2.0.0"]);
        f.PackageWithExpression("Zed", "1.0.0", "GPL-3.0-only");
        f.PackageWithExpression("Alpha", "2.0.0", "GPL-3.0-only");
        f.Npm("zz", "zz", "1.0.0", "AGPL-3.0-only");
        f.Npm("aa", "aa", "1.0.0", "AGPL-3.0-only");
        f.Npm("mm", "mm", "1.0.0", "MIT");
        var result = f.Run();
        Assert.Equal(1, result.ExitCode);
        Assert.Equal(
        [
            "npm aa 1.0.0: licence 'AGPL-3.0-only' is not allowed",
            "npm zz 1.0.0: licence 'AGPL-3.0-only' is not allowed",
            "nuget Alpha 2.0.0: licence 'GPL-3.0-only' is not allowed",
            "nuget Zed 1.0.0: licence 'GPL-3.0-only' is not allowed",
            "licence check failed: 4 package(s)",
        ], result.Stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
    }

    [Fact]
    public void Success_prints_the_counts_line_for_both_ecosystems()
    {
        using var f = new LicenceFixture();
        f.Project("App", ["A/1.0.0", "B/1.0.0", "C/1.0.0"]);
        foreach (var name in new[] { "A", "B", "C" }) f.PackageWithExpression(name, "1.0.0", "MIT");
        f.Npm("a", "a", "1.0.0", "MIT");
        f.Npm("@s/b", "@s/b", "1.0.0", "ISC");
        var result = f.Run();
        Assert.Equal(0, result.ExitCode);
        Assert.Equal("licence check passed: 3 NuGet and 2 npm packages", result.Stdout.Trim());
    }

    [Fact]
    public void Default_root_is_the_working_directory_and_default_allow_list_is_under_tools()
    {
        using var f = new LicenceFixture();
        f.Npm("a", "a", "1.0.0", "MIT");
        Directory.CreateDirectory(Path.Combine(f.Root, "tools"));
        File.Copy(f.AllowFile, Path.Combine(f.Root, "tools", "licences.allow.txt"));
        var result = ToolRunner.RunIn(f.Root, "licence-check");
        Assert.Equal(0, result.ExitCode);
        Assert.Equal("licence check passed: 0 NuGet and 1 npm packages", result.Stdout.Trim());
    }
}
