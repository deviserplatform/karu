using System.IO.Compression;
using System.Xml.Linq;
using Xunit.Abstractions;

namespace Karu.Extensions.Generator.Tests;

[Collection("Consumer processes")]
public sealed class AnalyzerPackageTests(ITestOutputHelper output)
{
    [Fact]
    public void Workflow_parses_and_runs_the_dotnet10_nonshared_consumer_gate_on_push_and_pull_requests()
    {
        var path = Path.Combine(ConsumerBuildHarness.FindRepo(), ".github/workflows/sdk-consumers.yml");
        var diagnostics = new List<Karu.Model.Diagnostics.Diagnostic>();
        var file = Karu.Model.Yaml.YamlTreeLoader.LoadText(File.ReadAllText(path), path, diagnostics);
        Assert.Empty(diagnostics);
        var root = Assert.IsType<Karu.Model.Yaml.YMap>(file.Root);
        Assert.Equal(["push", "pull_request"], Assert.IsType<Karu.Model.Yaml.YMap>(root["on"]).Entries.Select(e => e.Key.Value));
        var job = Assert.IsType<Karu.Model.Yaml.YMap>(Assert.IsType<Karu.Model.Yaml.YMap>(root["jobs"])["consumers"]);
        var steps = Assert.IsType<Karu.Model.Yaml.YSeq>(job["steps"]).Items.Cast<Karu.Model.Yaml.YMap>().ToArray();
        Assert.Contains(steps, step => step["with"] is Karu.Model.Yaml.YMap settings && settings["dotnet-version"] is Karu.Model.Yaml.YScalar { Value: "10.0.x" });
        var commands = steps.Select(step => step["run"]).OfType<Karu.Model.Yaml.YScalar>().Select(node => node.Value).ToArray();
        Assert.Equal(1, commands.Count(command => command == "dotnet build-server shutdown"));
        foreach (var command in commands.SelectMany(command => command.Split("&&")))
            if (command.Contains("dotnet build ", StringComparison.Ordinal) || command.Contains("dotnet test ", StringComparison.Ordinal))
                Assert.Contains("-p:UseSharedCompilation=false", command);
        Assert.Contains(commands, command => command.Contains("dotnet restore Karu.slnx", StringComparison.Ordinal));
        Assert.Contains(commands, command => command.Contains("dotnet build Karu.slnx", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Package_contains_only_generator_and_private_parser_analyzers_without_runtime_dependencies()
    {
        using var harness = new ConsumerBuildHarness(output);
        var package = await harness.Pack();
        using var zip = ZipFile.OpenRead(package);
        var paths = zip.Entries.Select(e => e.FullName).ToArray();
        Assert.Equal(["analyzers/dotnet/cs/Karu.Extensions.Generator.dll", "analyzers/dotnet/cs/YamlDotNet.dll"],
            paths.Where(p => p.EndsWith(".dll", StringComparison.Ordinal)).Order(StringComparer.Ordinal));
        Assert.DoesNotContain(paths, p => p.StartsWith("lib/", StringComparison.Ordinal) || p.StartsWith("ref/", StringComparison.Ordinal));
        Assert.Contains("README.md", paths);
        using var spec = zip.GetEntry(paths.Single(p => p.EndsWith(".nuspec", StringComparison.Ordinal)))!.Open();
        var nuspec = XDocument.Load(spec);
        XNamespace ns = nuspec.Root!.Name.Namespace;
        Assert.Empty(nuspec.Descendants(ns + "dependency"));
        Assert.Empty(nuspec.Descendants(ns + "group"));
        Assert.Equal(harness.Version, nuspec.Descendants(ns + "version").Single().Value);
        output.WriteLine("Analyzer package payload: " + string.Join(", ", paths.Where(p => p.EndsWith(".dll", StringComparison.Ordinal))));
    }
}