using System.Diagnostics;
using System.Text.Json;
using System.Xml.Linq;
using Xunit.Abstractions;

namespace Karu.Extensions.Generator.Tests;

[CollectionDefinition("Consumer processes", DisableParallelization = true)]
public sealed class ConsumerProcessCollection;

internal sealed record ConsumerProcessResult(int ExitCode, string Output, string Command, string LogPath)
{
    internal void AssertSuccess()
    {
        Assert.True(ExitCode == 0, Output);
        Assert.DoesNotMatch(@"(?im)\b(warning|error)\s+CS(8784|8785|8032)\s*:", Output);
    }
}

/// <summary>Owns only its unique scratch tree; process logs survive under ignored TestResults/.</summary>
internal sealed class ConsumerBuildHarness : IDisposable
{
    readonly ITestOutputHelper _output;
    int _process;
    internal string Root { get; } = Path.Combine(Path.GetTempPath(), "karu-consumer-" + Guid.NewGuid().ToString("N"));
    internal string Version { get; } = "0.0.0-test." + Guid.NewGuid().ToString("N");
    internal string Repo { get; } = FindRepo();
    internal string Packages => Path.Combine(Root, "packages");
    internal string Feed => Path.Combine(Root, "feed");
    internal string GeneratorProject => Path.Combine(Repo, "src/Karu.Extensions.Generator/Karu.Extensions.Generator.csproj");
    internal string Evidence { get; }

    internal ConsumerBuildHarness(ITestOutputHelper output)
    {
        _output = output;
        Evidence = Path.Combine(Repo, "tests/Karu.Extensions.Generator.Tests/TestResults/consumers", Path.GetFileName(Root));
        Directory.CreateDirectory(Root);
        Directory.CreateDirectory(Evidence);
    }

    internal static string FindRepo()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory != null; directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, "Karu.slnx"))) return directory.FullName;
        throw new DirectoryNotFoundException("Could not locate Karu.slnx above the test assembly.");
    }

    internal async Task<ConsumerProcessResult> Run(string directory, params string[] args)
    {
        if (args[0] is "build" or "pack") Assert.Contains("-p:UseSharedCompilation=false", args);
        var command = "dotnet " + string.Join(" ", args.Select(arg => "\"" + arg.Replace("\"", "\\\"") + "\""));
        var start = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = directory, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false
        };
        start.Environment["NUGET_PACKAGES"] = Packages;
        start.Environment["NUGET_HTTP_CACHE_PATH"] = Path.Combine(Root, "http-cache");
        start.Environment["MSBUILDDISABLENODEREUSE"] = "1";
        foreach (var arg in args) start.ArgumentList.Add(arg);
        using var process = Process.Start(start) ?? throw new InvalidOperationException("dotnet did not start.");
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(4));
        var timedOut = false;
        try { await process.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException)
        {
            timedOut = true;
            if (!process.HasExited) process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync();
        }
        var code = timedOut ? -1 : process.ExitCode;
        var output = $"COMMAND: {command}\nEXIT: {code}\n" + (timedOut ? "TIMEOUT: killed process tree.\n" : "") + await stdout + "\n" + await stderr;
        var log = Path.Combine(Evidence, Interlocked.Increment(ref _process).ToString("D2") + ".log");
        File.WriteAllText(log, output);
        _output.WriteLine($"{command}\nEXIT: {code}\nEvidence: {log}");
        foreach (var line in output.Split('\n').Where(line => line.Contains("error CS878", StringComparison.Ordinal)
            || line.Contains("error CS8032", StringComparison.Ordinal) || line.Contains("All five typed contracts", StringComparison.Ordinal)))
            _output.WriteLine(line.Trim());
        return new ConsumerProcessResult(code, output, command, log);
    }

    internal string Artifacts(string directory) => Path.Combine(Root, "artifacts", Path.GetFileName(directory));

    internal Task<ConsumerProcessResult> Build(string directory, string project = "Consumer.csproj", params string[] properties) => Run(directory,
        new[] { "build", Path.Combine(directory, project), "-c", "Release", "-v:normal", "-p:UseSharedCompilation=false", "-p:ArtifactsPath=" + Artifacts(directory) }.Concat(properties).ToArray());

    internal string Assembly(string directory, string name = "Consumer") => Directory.GetFiles(Path.Combine(Artifacts(directory), "bin"), name + ".dll", SearchOption.AllDirectories).Single();

    internal Task<ConsumerProcessResult> Execute(string directory) => Run(directory, Assembly(directory));

    internal async Task<string> Pack()
    {
        Directory.CreateDirectory(Feed);
        var result = await Run(Repo, "pack", GeneratorProject, "-c", "Release", "-o", Feed,
            "-p:PackageVersion=" + Version, "-p:ArtifactsPath=" + Path.Combine(Root, "pack-artifacts"), "-p:UseSharedCompilation=false");
        result.AssertSuccess();
        return Directory.GetFiles(Feed, "*.nupkg").Single();
    }

    internal string Consumer(bool package = false, string? feed = null, string fixture = "fixtures/consumers/all-kinds", string yamlFile = "catalogue.app.yaml")
    {
        var directory = Path.Combine(Root, package ? "package-consumer" : "project-consumer");
        Directory.CreateDirectory(directory);
        var fixtureDirectory = Path.Combine(Repo, "tests/Karu.Extensions.Generator.Tests", fixture);
        foreach (var file in new[] { "Consumer.csproj", "Program.cs", yamlFile }) File.Copy(Path.Combine(fixtureDirectory, file), Path.Combine(directory, file));
        var document = XDocument.Load(Path.Combine(directory, "Consumer.csproj"));
        var references = new XElement("ItemGroup", new XElement("ProjectReference", new XAttribute("Include", Path.Combine(Repo, "src/Karu.Extensions.Sdk/Karu.Extensions.Sdk.csproj"))));
        if (package)
            references.Add(new XElement("PackageReference", new XAttribute("Include", "Karu.Extensions.Generator"), new XAttribute("Version", Version), new XAttribute("PrivateAssets", "all")));
        else references.Add(new XElement("ProjectReference", new XAttribute("Include", GeneratorProject), new XAttribute("OutputItemType", "Analyzer"), new XAttribute("ReferenceOutputAssembly", "false")));
        document.Root!.Add(references);
        document.Save(Path.Combine(directory, "Consumer.csproj"));
        var sources = new XElement("packageSources", new XElement("clear"));
        if (package) sources.Add(new XElement("add", new XAttribute("key", "isolated-local"), new XAttribute("value", feed ?? Feed)));
        sources.Add(new XElement("add", new XAttribute("key", "nuget.org"), new XAttribute("value", "https://api.nuget.org/v3/index.json")));
        new XDocument(new XElement("configuration", sources)).Save(Path.Combine(directory, "NuGet.Config"));
        return directory;
    }

    internal string Assets(string directory)
    {
        foreach (var file in Directory.GetFiles(Path.Combine(Artifacts(directory), "obj"), "project.assets.json", SearchOption.AllDirectories))
        {
            using var assets = JsonDocument.Parse(File.ReadAllText(file));
            if (assets.RootElement.GetProperty("project").GetProperty("restore").GetProperty("projectPath").GetString() == Path.Combine(directory, "Consumer.csproj")) return file;
        }
        throw new FileNotFoundException("Consumer restore assets were not produced.");
    }

    public void Dispose() => Directory.Delete(Root, recursive: true);
}