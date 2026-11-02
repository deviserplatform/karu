using Karu.Model.Diagnostics;

namespace Karu.Extensions.Tests;

public sealed class SourceLocationTests : IDisposable
{
    readonly Fixture _fixture = new();

    public void Dispose() => _fixture.Dispose();

    /// <summary>The 1-based line of the first line of <paramref name="file"/> that contains <paramref name="text"/>.</summary>
    public static int LineOf(string file, string text) =>
        Array.FindIndex(File.ReadAllLines(file), l => l.Contains(text, StringComparison.Ordinal)) + 1;

    [Fact]
    public void SourceLineFromThePdb()
    {
        var source = Path.Combine(Fixture.Mismatch, "extensions", "Mismatch.Extensions", "IsPremium.cs");
        var line = LineOf(source, "Calculate(");
        Assert.True(line > 1);
        var d = Fixture.Load(Fixture.Mismatch).Diagnostics.Single(x => x.Code == Codes.ContractOutput);
        Assert.Equal($"extensions/Mismatch.Extensions/IsPremium.cs:{line}:1: error KARU918: " +
                     "IsPremium returns decimal, but contract 'Catalogue.IsPremium' declares output bool", d.ToString());
    }

    [Fact]
    public void RuleLineIsTheCheckMethod()
    {
        var source = Path.Combine(Fixture.Mismatch, "extensions", "Mismatch.Extensions", "HasWarranty.cs");
        var d = Fixture.Load(Fixture.Mismatch).Diagnostics.Single(x => x.Code == Codes.ContractKind);
        Assert.Equal(("extensions/Mismatch.Extensions/HasWarranty.cs", LineOf(source, "Check("), 1), (d.File, d.Line, d.Col));
    }

    [Fact]
    public void WithoutPdbTheLocationIsTheDll()
    {
        var model = _fixture.Copy(Fixture.Mismatch);
        var dll = Fixture.DebugDll(model, "Mismatch.Extensions");
        File.Delete(Path.ChangeExtension(dll, ".pdb"));
        var d = Fixture.Load(model).Diagnostics.Single(x => x.Code == Codes.ContractOutput);
        Assert.Equal(("extensions/Mismatch.Extensions/bin/Debug/net10.0/Mismatch.Extensions.dll", 1, 1), (d.File, d.Line, d.Col));
    }

    [Fact]
    public void ShowIsRelativeInsideTheModelRootOnly()
    {
        var root = Path.Combine(Path.GetTempPath(), "model");
        Assert.Equal("extensions/A/A.cs", SourceLocator.Show(Path.Combine(root, "extensions", "A", "A.cs"), root));
        var outside = Path.Combine(Path.GetTempPath(), "model-other", "A.cs");
        Assert.Equal(Path.GetFullPath(outside).Replace('\\', '/'), SourceLocator.Show(outside, root));
        Assert.Equal(Path.GetFullPath(outside).Replace('\\', '/'), SourceLocator.Show(outside, null));
    }
}
