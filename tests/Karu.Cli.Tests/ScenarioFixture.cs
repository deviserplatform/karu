using System.Runtime.CompilerServices;
using System.Diagnostics;
using System.Xml.Linq;

namespace Karu.Cli.Tests;

/// <summary>A disposable copy of the real, explicitly prebuilt sample. The runner must not build or rewrite it.</summary>
internal sealed class ScenarioFixture : IDisposable
{
    public string Root { get; } = Path.Combine(Path.GetTempPath(), "karu-scenario-fixture-" + Guid.NewGuid().ToString("N"));
    public string DeploymentFile => Path.Combine(Root, "data", "backoffice.db");
    public ScenarioFixture(string? fixture = null, bool preserveSampleScenarios = false)
    {
        Copy(fixture == null ? Path.Combine(Repository(), "samples", "backoffice")
            : Path.Combine(Repository(), "tests", "Karu.Cli.Tests", "fixtures", "scenarios", fixture), Root);
        Directory.CreateDirectory(Path.GetDirectoryName(DeploymentFile)!);
        File.WriteAllText(DeploymentFile, "DEPLOYMENT SENTINEL, NOT SQLITE");
        if (fixture == null && !preserveSampleScenarios)
        {
            // Foundation cases explicitly model one review; TwoSteps opts into sequential review.
            // Tests of the actual sample opt into preserveSampleScenarios, including its declarations.
            var catalogue = Path.Combine(Root, "features/catalogue/catalogue.app.yaml");
            File.WriteAllText(catalogue, File.ReadAllText(catalogue).Replace(
                "      - name: FinanceReview\n        approvers: { role: Finance }\n        rule: any\n", ""));
            foreach (var scenario in Directory.GetFiles(Path.Combine(Root, "features"), "*.scenarios.yaml", SearchOption.AllDirectories)) File.Delete(scenario);
            Write("features/catalogue/catalogue.scenarios.yaml", """
            scenarios:
              - name: Foundation
                given: {}
                when: { create: { entity: Product, set: {} }, as: { role: Manager } }
                expect: { rejected: true, errors: [{ field: sku }] }
            """ + "\n");
        }
    }
    public void Write(string relative, string text)
    {
        var path = Path.Combine(Root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }
    public void ImportBuild(ScenarioFixture source, string project)
    {
        var target = Path.Combine(Root, "extensions", project, "bin");
        if (Directory.Exists(target)) Directory.Delete(target, true);
        Copy(Path.Combine(source.Root, "extensions", project, "bin"), target);
    }

    public void ImportProject(string source, string project) =>
        Copy(Path.Combine(source, "extensions", project), Path.Combine(Root, "extensions", project));

    // An explicit developer build in test setup, never part of ScenarioPreparation or OpenCase.
    public void BuildExtension(string project, string? sourceRoot = null)
    {
        var relative = Path.Combine("extensions", project, project + ".csproj");
        var path = Path.Combine(Root, relative);
        var xml = XDocument.Load(path);
        foreach (var reference in xml.Descendants("ProjectReference"))
        {
            var original = Path.Combine(sourceRoot ?? Path.Combine(Repository(), "samples", "backoffice"), relative);
            var include = reference.Attribute("Include")!.Value.Replace('\\', Path.DirectorySeparatorChar);
            reference.SetAttributeValue("Include", Path.GetFullPath(Path.Combine(Path.GetDirectoryName(original)!, include)));
        }
        xml.Root!.Add(new XElement("PropertyGroup", new XElement("TargetFramework", "net10.0"),
            new XElement("ImplicitUsings", "enable"), new XElement("Nullable", "enable")));
        xml.Save(path);
        var start = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
            { WorkingDirectory = Root, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (var arg in new[] { "build", path, "--disable-build-servers", "-v:q", "--nologo" }) start.ArgumentList.Add(arg);
        using var process = Process.Start(start)!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(TimeSpan.FromMinutes(2)))
        {
            process.Kill(entireProcessTree: true);
            throw new InvalidOperationException("The explicit fixture extension build timed out.");
        }
        Assert.True(process.ExitCode == 0, stdout.GetAwaiter().GetResult() + stderr.GetAwaiter().GetResult());
    }
    public static string Repository([CallerFilePath] string file = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, "..", ".."));
    static void Copy(string source, string target)
    {
        Directory.CreateDirectory(target);
        foreach (var path in Directory.GetFiles(source))
        {
            var to = Path.Combine(target, Path.GetFileName(path));
            File.Copy(path, to);
            File.SetLastWriteTimeUtc(to, File.GetLastWriteTimeUtc(path));
        }
        foreach (var directory in Directory.GetDirectories(source))
            if (Path.GetFileName(directory) is not ("obj" or "data" or ".git"))
                Copy(directory, Path.Combine(target, Path.GetFileName(directory)));
    }
    public void Dispose() => Directory.Delete(Root, true);
}
