using System.Security.Cryptography;
using Xunit.Abstractions;

namespace Karu.Extensions.Generator.Tests;

[Collection("Consumer processes")]
public sealed class ResolverConsumerRenameTests(ITestOutputHelper output)
{
    [Fact]
    public async Task Resolver_field_rename_fails_on_actual_member_then_restored_rebuild_exposes_only_original_member()
    {
        using var harness = new ConsumerBuildHarness(output);
        var tracked = Path.Combine(harness.Repo, "tests/Karu.Extensions.Generator.Tests/fixtures/consumers/all-kinds/catalogue.app.yaml");
        var hash = SHA256.HashData(File.ReadAllBytes(tracked));
        var directory = harness.Consumer();
        (await harness.Build(directory)).AssertSuccess();
        var yaml = Path.Combine(directory, "catalogue.app.yaml");
        var original = await File.ReadAllTextAsync(yaml);
        Assert.Contains("      price:", original);
        await File.WriteAllTextAsync(yaml, original.Replace("      price:", "      amount:", StringComparison.Ordinal));
        var broken = await harness.Build(directory);
        Assert.NotEqual(0, broken.ExitCode);
        var line = Array.FindIndex(File.ReadAllLines(Path.Combine(directory, "Program.cs")), s => s.Contains("Resolve(Product record) =>", StringComparison.Ordinal)) + 1;
        Assert.True(line > 0);
        var diagnostics = broken.Output.Split('\n').Where(s => s.Contains("error CS1061:", StringComparison.Ordinal)
            && s.Contains($"Program.cs({line},", StringComparison.Ordinal) && s.Contains("Price", StringComparison.Ordinal)).ToArray();
        Assert.NotEmpty(diagnostics);
        foreach (var diagnostic in diagnostics) output.WriteLine(diagnostic);
        await File.WriteAllTextAsync(yaml, original);
        (await harness.Build(directory)).AssertSuccess();
        (await harness.Execute(directory)).AssertSuccess();
        var generated = Path.Combine(harness.Artifacts(directory), "obj", "generated");
        (await harness.Build(directory, "Consumer.csproj", "-t:Rebuild", "-p:EmitCompilerGeneratedFiles=true", "-p:CompilerGeneratedFilesOutputPath=" + generated)).AssertSuccess();
        var files = Directory.GetFiles(generated, "*.g.cs", SearchOption.AllDirectories).Select(File.ReadAllText).ToArray();
        Assert.Contains(files, s => s.Contains("class PickApproverApproverResolver", StringComparison.Ordinal));
        Assert.Contains(files, s => s.Contains(" Price =>", StringComparison.Ordinal));
        Assert.DoesNotContain(files, s => s.Contains(" Amount =>", StringComparison.Ordinal));
        Assert.Empty(Directory.GetFiles(directory, "*.g.cs", SearchOption.AllDirectories));
        Assert.Equal(hash, SHA256.HashData(File.ReadAllBytes(tracked)));
    }
}
