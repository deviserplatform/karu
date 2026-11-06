using System.IO.Compression;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Xunit.Abstractions;

namespace Karu.Extensions.Generator.Tests;

[Collection("Consumer processes")]
public sealed class ConsumerBuildTests(ITestOutputHelper output)
{
    [Fact]
    public async Task Project_reference_consumer_builds_all_five_generated_contract_kinds_and_runs()
    {
        using var harness = new ConsumerBuildHarness(output);
        var directory = harness.Consumer();
        var build = await harness.Build(directory);
        build.AssertSuccess();
        // Normal-verbosity nonshared csc logs expose the actual /analyzer arguments without dumping environment variables.
        Assert.Matches(@"/analyzer:[^\r\n ]*Karu\.Extensions\.Generator\.dll", build.Output);
        Assert.Matches(@"/analyzer:[^\r\n ]*YamlDotNet\.dll", build.Output);
        (await harness.Execute(directory)).AssertSuccess();
        NoRuntimeTooling(harness, directory);
    }

    [Fact]
    public async Task Cold_local_package_consumer_builds_all_five_contract_kinds_and_runs_without_generator_project_reference()
    {
        using var harness = new ConsumerBuildHarness(output);
        await harness.Pack();
        var directory = harness.Consumer(package: true);
        Assert.DoesNotContain(XDocument.Load(Path.Combine(directory, "Consumer.csproj")).Descendants("ProjectReference"),
            reference => ((string?)reference.Attribute("Include"))?.Contains("Karu.Extensions.Generator", StringComparison.Ordinal) == true);
        (await harness.Build(directory)).AssertSuccess();
        (await harness.Execute(directory)).AssertSuccess();
        using var assets = JsonDocument.Parse(File.ReadAllText(harness.Assets(directory)));
        Assert.True(assets.RootElement.GetProperty("libraries").TryGetProperty("Karu.Extensions.Generator/" + harness.Version, out var library));
        Assert.Contains("analyzers/dotnet/cs/YamlDotNet.dll", library.GetProperty("files").EnumerateArray().Select(f => f.GetString()));
        foreach (var target in assets.RootElement.GetProperty("targets").EnumerateObject())
        {
            var package = target.Value.GetProperty("Karu.Extensions.Generator/" + harness.Version);
            Assert.False(package.TryGetProperty("runtime", out _));
            Assert.False(package.TryGetProperty("compile", out _));
        }
        NoRuntimeTooling(harness, directory);
    }

    [Fact]
    public async Task Package_without_parser_fails_with_actual_generator_dependency_diagnostic_in_a_fresh_cache()
    {
        using var harness = new ConsumerBuildHarness(output);
        var package = await harness.Pack();
        var strippedFeed = Path.Combine(harness.Root, "stripped-feed");
        Directory.CreateDirectory(strippedFeed);
        using (var original = ZipFile.OpenRead(package))
        using (var stripped = ZipFile.Open(Path.Combine(strippedFeed, Path.GetFileName(package)), ZipArchiveMode.Create))
            foreach (var entry in original.Entries.Where(e => e.FullName != "analyzers/dotnet/cs/YamlDotNet.dll"))
            {
                using var input = entry.Open();
                using var target = stripped.CreateEntry(entry.FullName).Open();
                input.CopyTo(target);
            }
        // Packing restores the tooling only; this unique version of our package has never been restored.
        Assert.False(Directory.Exists(Path.Combine(harness.Packages, "karu.extensions.generator")));
        var directory = harness.Consumer(package: true, feed: strippedFeed);
        var build = await harness.Build(directory);
        Assert.NotEqual(0, build.ExitCode);
        Assert.Contains(build.Output.Split('\n'), line => Regex.IsMatch(line, @"error CS(8784|8785|8032):", RegexOptions.CultureInvariant)
            && line.Contains("YamlDotNet", StringComparison.Ordinal));
        Assert.False(File.Exists(Path.Combine(harness.Packages, "karu.extensions.generator", harness.Version, "analyzers/dotnet/cs/YamlDotNet.dll")));
    }

    static void NoRuntimeTooling(ConsumerBuildHarness harness, string directory)
    {
        var assembly = harness.Assembly(directory);
        using var pe = new PEReader(File.OpenRead(assembly));
        var metadata = pe.GetMetadataReader();
        var names = metadata.AssemblyReferences.Select(handle => metadata.GetString(metadata.GetAssemblyReference(handle).Name));
        Assert.DoesNotContain(names, IsTooling);
        Assert.DoesNotContain(Directory.GetFiles(Path.GetDirectoryName(assembly)!, "*.dll").Select(Path.GetFileNameWithoutExtension), name => IsTooling(name!));
        using var assets = JsonDocument.Parse(File.ReadAllText(harness.Assets(directory)));
        Assert.DoesNotContain(assets.RootElement.GetProperty("libraries").EnumerateObject(), library =>
            library.Name.StartsWith("YamlDotNet/", StringComparison.Ordinal) || library.Name.StartsWith("Microsoft.CodeAnalysis", StringComparison.Ordinal));
    }

    static bool IsTooling(string name) => name is "YamlDotNet" or "Karu.Extensions.Generator" || name.StartsWith("Microsoft.CodeAnalysis", StringComparison.Ordinal);
}