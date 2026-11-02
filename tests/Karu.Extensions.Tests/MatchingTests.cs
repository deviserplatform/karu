using Karu.Extensions.Sdk;
using Karu.Model.Diagnostics;
using Karu.Model.Extensions;

namespace Karu.Extensions.Tests;

/// <summary>Not public: KARU920 when matched (only in <see cref="MatchingTests.ClassesOfALoadedAssembly"/>).</summary>
[KaruContract("Catalogue.IsPremium")]
sealed class HiddenPremium : Calculation<bool>
{
    public override bool Calculate(EntityRecord record) => true;
}

/// <summary>Abstract: skipped silently.</summary>
[KaruContract("Catalogue.PremiumNeedsWarranty")]
public abstract class AbstractWarrantyRule : Rule;

public sealed class MatchingTests : IDisposable
{
    readonly Fixture _fixture = new();

    public void Dispose() => _fixture.Dispose();

    [Fact]
    public void AllMismatchesReportedAtOnce()
    {
        var result = Fixture.Load(Fixture.Mismatch);
        Assert.Equal(
        [
            (Codes.ContractKind, "extensions/Mismatch.Extensions/HasWarranty.cs",
                "HasWarranty implements contract 'Catalogue.HasWarranty' as a rule, but the model declares it as a calculation"),
            (Codes.ContractOutput, "extensions/Mismatch.Extensions/IsPremium.cs",
                "IsPremium returns decimal, but contract 'Catalogue.IsPremium' declares output bool"),
            (Codes.UnknownContract, "extensions/Mismatch.Extensions/IsPremum.cs",
                "IsPremum implements contract 'Catalogue.IsPremum', which the model does not declare; did you mean 'Catalogue.IsPremium'?"),
            (Codes.UnusableImplementation, "extensions/Mismatch.Extensions/SkuIsUpper.cs",
                "SkuIsUpper derives from Rule but has no public parameterless constructor"),
            (Codes.UnusableImplementation, "extensions/Mismatch.Extensions/WarrantyHelper.cs",
                "WarrantyHelper derives from Rule but has no [KaruContract] attribute"),
            (Codes.ContractNotImplemented, "features/catalogue/catalogue.app.yaml",
                "contract 'Catalogue.PremiumNeedsWarranty' (rule) has no implementation in Mismatch.Extensions"),
        ], result.Diagnostics.Select(d => (d.Code, d.File, d.Message)));
        Assert.All(result.Diagnostics, d => Assert.Equal(Severity.Error, d.Severity));
        Assert.Null(result.Invoker);
    }

    [Fact]
    public void ContractWithoutImplementationIsAtTheYamlContract()
    {
        var d = Fixture.Load(Fixture.Mismatch).Diagnostics.Single(x => x.Code == Codes.ContractNotImplemented);
        var lines = File.ReadAllLines(Path.Combine(Fixture.Mismatch, "features", "catalogue", "catalogue.app.yaml"));
        var line = Array.FindIndex(lines, l => l.TrimStart().StartsWith("PremiumNeedsWarranty:", StringComparison.Ordinal)) + 1;
        Assert.Equal((line, 3), (d.Line, d.Col));
    }

    [Fact]
    public void TwoImplementations()
    {
        var model = _fixture.Copy(Fixture.Good);
        Fixture.CopyDir(Path.Combine(Fixture.Twin, "extensions", "Twin.Extensions"), Path.Combine(model, "extensions", "Twin.Extensions"));
        var result = Fixture.Load(model);
        var d = Assert.Single(result.Diagnostics);
        Assert.Equal(Codes.DuplicateImplementation, d.Code);
        // The PDBs name the fixture sources, which lie outside the temp model: full paths then.
        var good = Path.Combine(Fixture.Good, "extensions", "Good.Extensions", "IsPremium.cs").Replace('\\', '/');
        var twin = Path.Combine(Fixture.Twin, "extensions", "Twin.Extensions", "IsPremiumTwin.cs").Replace('\\', '/');
        Assert.Equal(twin, d.File);
        Assert.Equal($"contract 'Catalogue.IsPremium' is already implemented by Good.Extensions.IsPremium ({good}:{SourceLocationTests.LineOf(good, "Calculate(")})", d.Message);
        Assert.Null(result.Invoker);
        Assert.Equal(["Good.Extensions", "Twin.Extensions"], result.Projects.Select(p => p.Name));
    }

    [Fact]
    public void ClassesOfALoadedAssembly()
    {
        // The test helpers' path: one assembly already loaded in this context, no load context, unimplemented
        // contracts are fine. This test assembly holds IsPremium and PremiumNeedsWarranty (InvokerTests) and more.
        var (_, model) = Fixture.Build(Fixture.Good);
        var assembly = ExtensionAssembly.FromLoaded(typeof(MatchingTests).Assembly);
        Assert.NotNull(assembly.Pdb);
        var match = ContractMatcher.Match(model, [assembly], requireAll: false);

        var hidden = Assert.Single(match.Problems, p => p.Type == typeof(HiddenPremium));
        Assert.Equal(MatchProblemKind.NotPublic, hidden.Kind);
        Assert.Equal("HiddenPremium derives from Calculation but is not public", hidden.Message(null));
        Assert.EndsWith("MatchingTests.cs", hidden.Location!.File);
        Assert.DoesNotContain(match.Problems, p => p.Type == typeof(AbstractWarrantyRule));
        Assert.DoesNotContain(match.Problems, p => p.Kind is MatchProblemKind.NotImplemented or MatchProblemKind.Duplicate);
        Assert.Contains(match.Problems, p => p.Type == typeof(BigTotal) && p.Kind == MatchProblemKind.UnknownContract);
        Assert.Equal(["Catalogue.IsPremium", "Catalogue.PremiumNeedsWarranty"], match.Bound.Select(b => b.Schema.QualifiedName).Order());
        Assert.IsType<IsPremium>(match.Bound.Single(b => b.Schema.QualifiedName == "Catalogue.IsPremium").Implementation);
    }

    [Fact]
    public void RequireAllFalseIgnoresUnimplementedContracts()
    {
        var (_, model) = Fixture.Build(Fixture.Mismatch);
        var assembly = ExtensionAssemblyLoader.Load(Fixture.DebugDll(Fixture.Mismatch, "Mismatch.Extensions"));
        Assert.DoesNotContain(ContractMatcher.Match(model, [assembly], requireAll: false).Problems, p => p.Kind == MatchProblemKind.NotImplemented);
        var all = ContractMatcher.Match(model, [assembly]);
        var missing = Assert.Single(all.Problems, p => p.Kind == MatchProblemKind.NotImplemented);
        Assert.Equal("Catalogue.PremiumNeedsWarranty", missing.Contract);
    }

    [Fact]
    public void UnbuiltProjectSuppressesNotImplemented()
    {
        var model = _fixture.Copy(Fixture.Good);
        Fixture.CopyDir(Path.Combine(Fixture.Twin, "extensions", "Twin.Extensions"), Path.Combine(model, "extensions", "Twin.Extensions"), withBuild: false);
        Directory.Delete(Path.Combine(model, "extensions", "Good.Extensions", "bin"), true);
        var result = Fixture.Load(model);
        Assert.Equal([Codes.ExtensionNotBuilt, Codes.ExtensionNotBuilt], result.Diagnostics.Select(d => d.Code));
    }
}
