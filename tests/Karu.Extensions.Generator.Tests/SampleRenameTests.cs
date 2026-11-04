using System.Security.Cryptography;
using System.Xml.Linq;
using Xunit.Abstractions;

namespace Karu.Extensions.Generator.Tests;

[Collection("Consumer processes")]
public sealed class SampleRenameTests(ITestOutputHelper output)
{
    [Fact]
    public async Task Sample_field_rename_breaks_build_and_restores()
    {
        using var harness = new ConsumerBuildHarness(output);
        var repo = harness.Repo;
        var model = Path.Combine(repo, "samples/backoffice");
        var sample = Path.Combine(model, "extensions/Catalogue.Extensions");
        var trackedInputs = Directory.GetFiles(model, "*.app.yaml", SearchOption.AllDirectories)
            .Append(Path.Combine(model, "app.yaml")).Where(File.Exists).Distinct().ToDictionary(path => path, Hash);
        var directory = Path.Combine(harness.Root, "sample");
        var copiedModel = Path.Combine(harness.Root, "model");
        Directory.CreateDirectory(directory);
        Directory.CreateDirectory(copiedModel);
        File.Copy(Path.Combine(repo, "Directory.Build.props"), Path.Combine(harness.Root, "Directory.Build.props"));

        try
        {
            foreach (var source in Directory.GetFiles(sample, "*.cs"))
                File.Copy(source, Path.Combine(directory, Path.GetFileName(source)));
            File.Copy(Path.Combine(sample, "Catalogue.Extensions.csproj"), Path.Combine(directory, "Catalogue.Extensions.csproj"));
            foreach (var source in Directory.GetFiles(model, "*.app.yaml", SearchOption.AllDirectories))
            {
                var destination = Path.Combine(copiedModel, Path.GetRelativePath(model, source));
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                File.Copy(source, destination);
            }
            File.Copy(Path.Combine(model, "app.yaml"), Path.Combine(copiedModel, "app.yaml"));

            var projectPath = Path.Combine(directory, "Catalogue.Extensions.csproj");
            var project = XDocument.Load(projectPath);
            foreach (var reference in project.Descendants("ProjectReference"))
            {
                var include = (string)reference.Attribute("Include")!;
                var target = include.Contains("Karu.Extensions.Generator", StringComparison.Ordinal)
                    ? harness.GeneratorProject
                    : Path.Combine(repo, "src/Karu.Extensions.Sdk/Karu.Extensions.Sdk.csproj");
                reference.SetAttributeValue("Include", target);
            }
            project.Save(projectPath);

            var baseline = await harness.Build(directory, "Catalogue.Extensions.csproj", "-p:KaruModelRoot=" + copiedModel);
            baseline.AssertSuccess();
            Assert.DoesNotContain(Directory.GetFiles(directory, "*.g.cs", SearchOption.AllDirectories), _ => true);
            AssertNoGeneratedSourceOutsideBuildDirectories(sample);

            var yaml = Path.Combine(copiedModel, "features/catalogue/catalogue.app.yaml");
            var original = await File.ReadAllTextAsync(yaml);
            Assert.Equal(1, Count(original, "warrantyMonths"));
            await File.WriteAllTextAsync(yaml, original.Replace("warrantyMonths", "warrantyPeriodMonths", StringComparison.Ordinal));

            // Deliberately no clean: the source generator must invalidate stale generated members.
            var renamed = await harness.Build(directory, "Catalogue.Extensions.csproj", "-p:KaruModelRoot=" + copiedModel);
            Assert.NotEqual(0, renamed.ExitCode);
            var ruleLine = Array.FindIndex(File.ReadAllLines(Path.Combine(directory, "PremiumNeedsWarranty.cs")),
                line => line.Contains("input.WarrantyMonths", StringComparison.Ordinal)) + 1;
            Assert.True(ruleLine > 0);
            var diagnostics = renamed.Output.Split('\n').Where(line => line.Contains("error CS1061:", StringComparison.Ordinal)
                && line.Contains("WarrantyMonths", StringComparison.Ordinal)
                && line.Contains($"PremiumNeedsWarranty.cs({ruleLine},", StringComparison.Ordinal)).ToArray();
            Assert.NotEmpty(diagnostics);
            foreach (var diagnostic in diagnostics) output.WriteLine(diagnostic.Trim());

            await File.WriteAllTextAsync(yaml, original);
            var restored = await harness.Build(directory, "Catalogue.Extensions.csproj", "-p:KaruModelRoot=" + copiedModel);
            restored.AssertSuccess();
            Assert.DoesNotContain(Directory.GetFiles(directory, "*.g.cs", SearchOption.AllDirectories), _ => true);

            var generated = Path.Combine(harness.Artifacts(directory), "obj", "generated");
            var inspected = await harness.Build(directory, "Catalogue.Extensions.csproj", "-p:KaruModelRoot=" + copiedModel,
                "-t:Rebuild", "-p:EmitCompilerGeneratedFiles=true", "-p:CompilerGeneratedFilesOutputPath=" + generated);
            inspected.AssertSuccess();
            var declarations = Directory.GetFiles(generated, "*.g.cs", SearchOption.AllDirectories)
                .Select(File.ReadAllText).ToArray();
            Assert.Contains(declarations, text => text.Contains("public readonly partial struct Product", StringComparison.Ordinal));
            Assert.Contains(declarations, text => text.Contains("WarrantyMonths", StringComparison.Ordinal));
            Assert.DoesNotContain(declarations, text => text.Contains("WarrantyPeriodMonths", StringComparison.Ordinal));
            Assert.DoesNotContain(Directory.GetFiles(directory, "*.g.cs", SearchOption.AllDirectories), _ => true);
            AssertNoGeneratedSourceOutsideBuildDirectories(sample);
        }
        finally
        {
            foreach (var (path, hash) in trackedInputs)
                Assert.Equal(hash, Hash(path));
        }
    }

    static void AssertNoGeneratedSourceOutsideBuildDirectories(string sample)
    {
        var generated = Directory.GetFiles(sample, "*.g.cs", SearchOption.AllDirectories)
            .Where(path => !Path.GetRelativePath(sample, path).Split(Path.DirectorySeparatorChar)
                .Any(part => part is "obj" or "bin"));
        Assert.Empty(generated);
    }

    static string Hash(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
    static int Count(string text, string value) => text.Split(value, StringSplitOptions.None).Length - 1;
}
