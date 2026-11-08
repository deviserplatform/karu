using Karu.Extensions.Sdk;
using Karu.Model.Diagnostics;

namespace Karu.Extensions.Tests;

public sealed class ApproverResolverMatchingTests : IDisposable
{
    readonly Fixture _fixture = new();
    static string Good => Path.Combine(Fixture.Root, "resolvers");
    static string Mismatch => Path.Combine(Fixture.Root, "resolvers-mismatch");
    const string Project = "ResolversMismatch.Extensions";
    public void Dispose() => _fixture.Dispose();

    [Fact]
    public async Task InheritedResolverBindingLoadsAndCountsAsUsed()
    {
        var (loaded, model) = Fixture.Build(Good);
        Assert.Empty(loaded.Diagnostics);
        var contract = Assert.Single(model.Contracts);
        var schema = SchemaMap.Contract(contract, model);
        Assert.Equal(ContractKind.ApproverResolver, schema.Kind);
        Assert.Equal("Catalogue.Product", schema.Input.QualifiedName);
        Assert.Null(schema.Output);
        Assert.Empty(schema.Commands);
        Assert.Null(schema.Targets);
        var result = Fixture.Load(Good);
        Assert.Empty(result.Diagnostics);
        var invocation = await result.Invoker!.InvokeAsync(contract.QualifiedName, TestSchemas.Json("""{"title":"finance"}"""));
        Assert.Null(invocation.Failure);
        Assert.Equal(new[] { "dev:finance.dev" }, invocation.Approvers);
        var assembly = ExtensionAssemblyLoader.Load(Fixture.DebugDll(Good, "Resolvers.Extensions"));
        var match = ContractMatcher.Match(model, [assembly]);
        Assert.Empty(match.Problems);
        Assert.IsAssignableFrom<IApproverResolver>(Assert.Single(match.Bound).Implementation);
    }

    [Fact]
    public void ResolverMismatchesUseExistingDiagnosticsAndSourcePositions()
    {
        var result = Fixture.Load(Mismatch);
        Assert.Null(result.Invoker);
        Assert.Equal(new[] { Codes.DuplicateImplementation, Codes.UnusableImplementation, Codes.UnusableImplementation,
            Codes.ContractKind, Codes.ContractKind, Codes.ContractNotImplemented }, result.Diagnostics.Select(d => d.Code));
        Assert.All(result.Diagnostics, d => Assert.Equal(Severity.Error, d.Severity));
        var wrong = Assert.Single(result.Diagnostics, d => d.File.EndsWith("/WrongKind.cs", StringComparison.Ordinal));
        Assert.Equal("WrongKind implements contract 'Catalogue.WrongKind' as a rule, but the model declares it as an approverResolver", wrong.Message);
        AssertSource(wrong, "WrongKind", "Check(");
        var resolver = Assert.Single(result.Diagnostics, d => d.File.EndsWith("/RuleInstead.cs", StringComparison.Ordinal));
        Assert.Equal("RuleInstead implements contract 'Catalogue.RuleInstead' as an approverResolver, but the model declares it as a rule", resolver.Message);
        AssertSource(resolver, "RuleInstead", "Resolve("); // Helper precedes Resolve: fallback cannot pass this assertion.
        var duplicate = Assert.Single(result.Diagnostics, d => d.Code == Codes.DuplicateImplementation);
        AssertSource(duplicate, "BSecondResolver", "Resolve(");
        var firstLine = SourceLocationTests.LineOf(Source("AFirstResolver"), "Resolve(");
        Assert.Equal($"contract 'Catalogue.AccountManagerOf' is already implemented by ResolversMismatch.Extensions.AFirstResolver (extensions/{Project}/AFirstResolver.cs:{firstLine})", duplicate.Message);
        var missing = Assert.Single(result.Diagnostics, d => d.Code == Codes.ContractNotImplemented);
        Assert.Equal("contract 'Catalogue.MissingResolver' (approverResolver) has no implementation in ResolversMismatch.Extensions", missing.Message);
        var yaml = Path.Combine(Mismatch, "features/catalogue/catalogue.app.yaml");
        Assert.Equal(("features/catalogue/catalogue.app.yaml", SourceLocationTests.LineOf(yaml, "  MissingResolver:"), 3), (missing.File, missing.Line, missing.Col));
        var noAttribute = Assert.Single(result.Diagnostics, d => d.File.EndsWith("/ResolverHelper.cs", StringComparison.Ordinal));
        Assert.Equal("ResolverHelper derives from ApproverResolver but has no [KaruContract] attribute", noAttribute.Message);
        AssertSource(noAttribute, "ResolverHelper", "Resolve(");
        var noConstructor = Assert.Single(result.Diagnostics, d => d.File.EndsWith("/NoConstructor.cs", StringComparison.Ordinal));
        Assert.Equal("NoConstructor derives from ApproverResolver but has no public parameterless constructor", noConstructor.Message);
        AssertSource(noConstructor, "NoConstructor", "Resolve(");
    }

    [Fact]
    public void ResolverWithoutPdbFallsBackToDll()
    {
        var root = _fixture.Copy(Mismatch);
        var dll = Fixture.DebugDll(root, Project);
        File.Delete(Path.ChangeExtension(dll, ".pdb"));
        var diagnostic = Assert.Single(Fixture.Load(root).Diagnostics, d => d.Message.StartsWith("RuleInstead ", StringComparison.Ordinal));
        Assert.Equal(($"extensions/{Project}/bin/Debug/net10.0/{Project}.dll", 1, 1), (diagnostic.File, diagnostic.Line, diagnostic.Col));
    }

    [Fact]
    public void UnbuiltResolverProjectSuppressesSpuriousMissingDiagnostics()
    {
        var root = _fixture.Copy(Good, withBuild: false);
        var result = Fixture.Load(root);
        Assert.Null(result.Invoker);
        Assert.Equal(Codes.ExtensionNotBuilt, Assert.Single(result.Diagnostics).Code);
    }

    [Fact]
    public void ReferencedResolverWithoutExtensionProjectIsMissingAtYaml()
    {
        var root = _fixture.Copy(Good, withBuild: false);
        Directory.Delete(Path.Combine(root, "extensions"), true);
        var result = Fixture.Load(root);
        Assert.Null(result.Invoker);
        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(Codes.ContractNotImplemented, diagnostic.Code);
        Assert.Contains("(approverResolver)", diagnostic.Message);
        var line = SourceLocationTests.LineOf(Path.Combine(root, "features/catalogue/catalogue.app.yaml"), "  AccountManagerOf:");
        Assert.Equal(("features/catalogue/catalogue.app.yaml", line, 3), (diagnostic.File, diagnostic.Line, diagnostic.Col));
    }

    static string Source(string cls) => Path.Combine(Mismatch, "extensions", Project, cls + ".cs");
    static void AssertSource(Diagnostic diagnostic, string cls, string method) =>
        Assert.Equal(($"extensions/{Project}/{cls}.cs", SourceLocationTests.LineOf(Source(cls), method), 1),
            (diagnostic.File, diagnostic.Line, diagnostic.Col));
}
