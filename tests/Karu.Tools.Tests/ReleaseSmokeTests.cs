namespace Karu.Tools.Tests;

/// <summary>A fact that runs only when <c>KARU_TEST_BUNDLE</c> names an unpacked release bundle for this machine
/// (for example one made by <c>dotnet publish</c> as in .github/workflows/release.yml).</summary>
public sealed class BundleFactAttribute : FactAttribute
{
    public BundleFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("KARU_TEST_BUNDLE")))
            Skip = "KARU_TEST_BUNDLE is not set; point it at an unpacked release bundle to smoke-test it.";
    }
}

/// <summary>tools/release-smoke.cs (ADR-0029, ADR-0040, release-packaging spec).</summary>
[Collection("tools")]
public sealed class ReleaseSmokeTests : IDisposable
{
    readonly string _temp = Path.Combine(Path.GetTempPath(), "karu-release-smoke-tests-" + Guid.NewGuid().ToString("N"));
    static string Sample => Path.Combine(ToolRunner.Repository(), "samples", "backoffice");

    public ReleaseSmokeTests() => Directory.CreateDirectory(_temp);

    public void Dispose() => Directory.Delete(_temp, recursive: true);

    [Fact]
    public void Usage_errors_exit_2()
    {
        foreach (var args in new[] { Array.Empty<string>(), ["bundle", _temp], ["publish", _temp, Sample], ["bundle", _temp, Sample, "--extra"], ["packages", _temp, Sample], ["tool", _temp, Sample] })
        {
            var r = ToolRunner.Run("release-smoke", args);
            Assert.True(r.ExitCode == 2, $"{string.Join(' ', args)}: {r.Output}");
            Assert.Contains("usage: release-smoke bundle <bundle-dir> <model-dir>", r.Stderr);
        }
        var help = ToolRunner.Run("release-smoke", "--help");
        Assert.Equal(0, help.ExitCode);
        Assert.Contains("release-smoke packages <feed-dir> <model-dir> --version <v>", help.Stdout);
        Assert.Contains("release-smoke tool <feed-dir> <model-dir> --version <v>", help.Stdout);

        var tool = ToolRunner.Run("release-smoke", "tool", _temp, Sample);
        Assert.Contains("(tool needs --version <v>)", tool.Stderr);
    }

    [Fact]
    public void An_incomplete_bundle_names_every_missing_file()
    {
        Directory.CreateDirectory(Path.Combine(_temp, "web"));
        File.WriteAllText(Path.Combine(_temp, "web", "index.html"), "<!doctype html>");
        File.WriteAllText(Path.Combine(_temp, "LICENSE"), "MIT");
        var r = ToolRunner.Run("release-smoke", "bundle", _temp, Sample);
        Assert.Equal(1, r.ExitCode);
        var exe = OperatingSystem.IsWindows() ? ".exe" : "";
        foreach (var missing in new[] { $"bin{Path.DirectorySeparatorChar}karu{exe}", $"bin{Path.DirectorySeparatorChar}karu-runtime{exe}",
                     Path.Combine("schemas", "manifest.schema.json"), "README.txt" })
            Assert.Contains($"missing {missing}", r.Stdout);
        Assert.DoesNotContain("missing LICENSE", r.Stdout);
        Assert.Contains("release smoke failed: bundle", r.Stdout);
    }

    const string Sni = "Microsoft.Data.SqlClient.SNI.LICENSE.txt";

    // A bundle folder holding every required file but the executables, named like the workflow names it.
    string FakeBundle(string rid, bool sni)
    {
        var dir = Path.Combine(_temp, $"karu-1.0.0-{rid}");
        Directory.CreateDirectory(Path.Combine(dir, "web"));
        Directory.CreateDirectory(Path.Combine(dir, "schemas"));
        File.WriteAllText(Path.Combine(dir, "web", "index.html"), "<!doctype html>");
        File.WriteAllText(Path.Combine(dir, "schemas", "manifest.schema.json"), "{}");
        File.WriteAllText(Path.Combine(dir, "LICENSE"), "MIT");
        File.WriteAllText(Path.Combine(dir, "README.txt"), "readme");
        if (sni) File.WriteAllText(Path.Combine(dir, Sni), "terms");
        return dir;
    }

    [Theory]
    [InlineData("win-x64")]
    [InlineData("win-arm64")]
    public void A_windows_bundle_without_the_sni_licence_names_it(string rid)
    {
        var r = ToolRunner.Run("release-smoke", "bundle", FakeBundle(rid, sni: false), Sample);
        Assert.Equal(1, r.ExitCode);
        Assert.Contains($"missing {Sni}", r.Stdout);
        Assert.DoesNotContain("unexpected", r.Stdout);
    }

    [Theory]
    [InlineData("win-x64")]
    [InlineData("win-arm64")]
    public void A_windows_bundle_with_the_sni_licence_does_not_miss_it(string rid)
    {
        var r = ToolRunner.Run("release-smoke", "bundle", FakeBundle(rid, sni: true), Sample);
        Assert.Equal(1, r.ExitCode); // the fake has no executables
        Assert.DoesNotContain(Sni, r.Stdout);
        Assert.Contains("missing bin", r.Stdout);
    }

    [Theory]
    [InlineData("linux-x64")]
    [InlineData("osx-arm64")]
    public void A_non_windows_bundle_refuses_the_sni_licence(string rid)
    {
        var withFile = ToolRunner.Run("release-smoke", "bundle", FakeBundle(rid, sni: true), Sample);
        Assert.Equal(1, withFile.ExitCode);
        Assert.Contains($"unexpected {Sni}", withFile.Stdout);

        var without = ToolRunner.Run("release-smoke", "bundle", FakeBundle(rid + "-clean", sni: false), Sample);
        Assert.Equal(1, without.ExitCode); // the fake has no executables
        Assert.DoesNotContain(Sni, without.Stdout);
    }

    [Fact]
    public void A_feed_without_the_six_packages_at_the_version_names_each_missing_one()
    {
        File.WriteAllText(Path.Combine(_temp, "Karu.Extensions.Sdk.1.2.3.nupkg"), "");
        File.WriteAllText(Path.Combine(_temp, "Karu.Model.1.2.2.nupkg"), "");
        var r = ToolRunner.Run("release-smoke", "packages", _temp, Sample, "--version", "1.2.3");
        Assert.Equal(1, r.ExitCode);
        foreach (var package in new[] { "Karu.Extensions.Generator", "Karu.Extensions.Testing", "Karu.Model", "Karu.Extensions", "Karu.Metamodel" })
            Assert.Contains($"missing {package}.1.2.3.nupkg", r.Stdout);
        Assert.DoesNotContain("missing Karu.Extensions.Sdk.", r.Stdout);
    }

    [Fact]
    public void A_feed_without_the_cli_tool_at_the_version_names_it_and_installs_nothing()
    {
        File.WriteAllText(Path.Combine(_temp, "Karu.Cli.1.2.2.nupkg"), "");
        File.WriteAllText(Path.Combine(_temp, "Karu.Extensions.Sdk.1.2.3.nupkg"), "");
        var r = ToolRunner.Run("release-smoke", "tool", _temp, Sample, "--version", "1.2.3");
        Assert.Equal(1, r.ExitCode);
        Assert.Contains("missing Karu.Cli.1.2.3.nupkg", r.Stdout);
        Assert.DoesNotContain("ok dotnet tool install", r.Stdout);
        Assert.Contains("release smoke failed: feed", r.Stdout);
    }

    [Fact]
    public void A_folder_without_app_yaml_is_not_a_model()
    {
        var r = ToolRunner.Run("release-smoke", "bundle", _temp, _temp);
        Assert.Equal(1, r.ExitCode);
        Assert.Contains("has no app.yaml", r.Stdout);
    }

    [BundleFact]
    public void A_published_bundle_passes_on_the_sample()
    {
        var r = ToolRunner.Run("release-smoke", "bundle", Environment.GetEnvironmentVariable("KARU_TEST_BUNDLE")!, Sample);
        Assert.True(r.ExitCode == 0, r.Output);
        foreach (var line in new[] { "ok karu --version", "ok karu-runtime --version", "ok karu validate", "ok karu migrations check", "ok karu migrate",
                     "ok GET /api/session", "ok GET /", "ok GET /theme.css", "release smoke passed: bundle" })
            Assert.Contains(line, r.Stdout);
    }
}
