using System.Net;
using Microsoft.Extensions.Logging;

namespace Karu.Runtime.Tests;

/// <summary>
/// add-extension-sdk task 9.1 (extension-loading "Validate and startup match extensions", "Runtime refuses a contract
/// without implementation"; design D11): the runtime loads the extensions of fixtures/extensions at startup, refuses to
/// start (exit 2) on any extension error and logs a KARU913 warning without failing. Every test works on a temp copy.
/// </summary>
public class ExtensionStartupTests
{
    private const string Fixture = "extensions";
    private const string Project = "Runtime.Extensions";
    private const string FixLine = "model has errors; fix them (see `karu validate`) before starting the runtime";

    private static string ProjectDir(string model) => Path.Combine(model, "extensions", Project);

    private static string AppYaml(string model) => Path.Combine(model, "features", "catalogue", "catalogue.app.yaml");

    private static Func<string, string?> Env => n => n == "KARU_MODEL_COMMIT" ? "test" : null;

    private static RuntimeStartupException Fails(string model)
    {
        var ex = Assert.Throws<RuntimeStartupException>(() => RuntimeHost.Build(new RuntimeOptions(model), [], null, Env));
        Assert.True(ex.ExitCode == 2, $"exit {ex.ExitCode}: {ex.Message}");
        Assert.Equal(FixLine, ex.Messages[^1]);
        return ex;
    }

    /// <summary>A migrated copy of the fixture whose sources are older than its build (the copy's file times are those
    /// of the copy), after <paramref name="prepare"/>.</summary>
    internal static string Copy(Action<string>? prepare = null)
    {
        var model = TestSupport.CopyFixture(Fixture, m =>
        {
            ExtensionFixture.SourcesBeforeBuild(m);
            prepare?.Invoke(m);
        });
        TestSupport.Migrate(model);
        return model;
    }

    [Fact]
    public void Fixture_starts_with_its_extension_and_logs_the_project()
    {
        var model = Copy();
        var logs = new CapturingLoggerProvider();
        using var app = RuntimeHost.Build(new RuntimeOptions(model), [], b => b.AddProvider(logs), Env);
        Assert.Contains(logs.Messages, m => m.StartsWith("Karu runtime starting"));
        var line = Assert.Single(logs.Messages, m => m.StartsWith($"Extension project {Project} loaded from "));
        Assert.EndsWith($"{Project}.dll", line);
        Assert.StartsWith($"Extension project {Project} loaded from {ProjectDir(model)}", line);
        Assert.DoesNotContain(logs.Messages, m => m.Contains("KARU9"));
    }

    [Fact]
    public void Deleted_implementation_dll_exits_with_2_and_KARU912()
    {
        var model = Copy(m => Directory.Delete(Path.Combine(m, "extensions", Project, "bin"), recursive: true));
        var ex = Fails(model);
        Assert.Equal(
        [
            $"extensions/{Project}/{Project}.csproj:1:1: error KARU912: extension project {Project} is not built " +
            $"(no bin/Debug or bin/Release net10.0 {Project}.dll); run dotnet build extensions/{Project}",
            FixLine,
        ], ex.Messages);
    }

    [Fact]
    public void Yaml_only_contract_exits_with_2_and_KARU915()
    {
        var model = Copy(m => File.AppendAllText(AppYaml(m), "  Extra:        { kind: rule, input: Product }\n"));
        var ex = Fails(model);
        Assert.Contains("features/catalogue/catalogue.app.yaml:16:3: error KARU915: contract 'Catalogue.Extra' (rule) has no " +
                        $"implementation in {Project}", ex.Messages);
        Assert.DoesNotContain(ex.Messages, m => m.Contains("KARU912") || m.Contains("KARU913"));
    }

    [Fact]
    public async Task Stale_build_logs_KARU913_and_still_serves()
    {
        using var factory = new ExtensionRuntimeFactory(m =>
        {
            // Only the Debug build, so the warning names it.
            var release = Path.Combine(m, "extensions", Project, "bin", "Release");
            if (Directory.Exists(release)) Directory.Delete(release, recursive: true);
            var dll = Path.Combine(m, "extensions", Project, "bin", "Debug", "net10.0", Project + ".dll");
            File.SetLastWriteTimeUtc(Path.Combine(m, "extensions", Project, "IsPremium.cs"), File.GetLastWriteTimeUtc(dll).AddMinutes(1));
        });
        Assert.Contains(factory.Logs.Messages, m => m ==
            $"extensions/{Project}/{Project}.csproj:1:1: warning KARU913: bin/Debug/net10.0/{Project}.dll is older than " +
            $"IsPremium.cs; run dotnet build extensions/{Project}");
        using var r = await factory.CreateClient().GetAsync("/api/data/catalogue/Product");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
    }
}

/// <summary>Helpers for copies of fixtures/extensions.</summary>
internal static class ExtensionFixture
{
    /// <summary>Sets every source file of the copy's extension projects (outside bin/ and obj/) one hour before the
    /// oldest build output, so a copy never reports KARU913 by the order its files were copied in.</summary>
    public static void SourcesBeforeBuild(string model)
    {
        foreach (var project in Directory.GetDirectories(Path.Combine(model, "extensions")))
        {
            var outputs = new[] { "Debug", "Release" }
                .Select(c => Path.Combine(project, "bin", c, "net10.0", Path.GetFileName(project) + ".dll"))
                .Where(File.Exists).ToList();
            if (outputs.Count == 0) continue;
            var before = outputs.Min(File.GetLastWriteTimeUtc).AddHours(-1);
            foreach (var file in Directory.GetFiles(project))
                File.SetLastWriteTimeUtc(file, before);
        }
    }
}
