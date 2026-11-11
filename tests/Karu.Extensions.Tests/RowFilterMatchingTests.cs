using Karu.Extensions.Sdk;
using ContractKind = Karu.Extensions.Sdk.ContractKind;
using Karu.Model.Diagnostics;
using Karu.Model.Extensions;

namespace Karu.Extensions.Tests;

/// <summary>Row filters through extension loading: fixtures <c>rowfilters</c> (a filter bound through an inherited
/// attribute, one that throws) and <c>rowfilters-mismatch</c> (missing, duplicate, wrong-kind and unusable
/// implementations). Only the extension codes KARU915-920 are compared, so model rules of other groups do not matter.</summary>
public sealed class RowFilterMatchingTests
{
    static string Good => Path.Combine(Fixture.Root, "rowfilters");
    static string Mismatch => Path.Combine(Fixture.Root, "rowfilters-mismatch");
    const string Project = "RowFiltersMismatch.Extensions";

    static readonly string[] ExtensionCodes =
        [Codes.ContractNotImplemented, Codes.UnknownContract, Codes.ContractKind, Codes.ContractOutput, Codes.DuplicateImplementation, Codes.UnusableImplementation];

    static List<Diagnostic> ExtensionDiagnostics(ExtensionLoadResult result) =>
        result.Diagnostics.Where(d => ExtensionCodes.Contains(d.Code)).ToList();

    [Fact]
    public async Task A_row_filter_loads_binds_and_runs()
    {
        var (_, model) = Fixture.Build(Good);
        var contract = model.FindContract("Catalogue.ProductsForRole")!;
        var schema = SchemaMap.Contract(contract, model);
        Assert.Equal(ContractKind.RowFilter, schema.Kind);
        Assert.Equal("Catalogue.Product", schema.Input.QualifiedName);
        Assert.Null(schema.Output);
        Assert.Empty(schema.Commands);
        Assert.Null(schema.Targets);

        var result = Fixture.Load(Good);
        Assert.Empty(ExtensionDiagnostics(result));
        Assert.NotNull(result.Invoker);

        var manager = await result.Invoker!.InvokeAsync(contract.QualifiedName,
            new RowFilterInput(contract.QualifiedName, "Catalogue.Product", "manager.dev", ["Manager", "Sales"]).ToJson());
        Assert.Null(manager.Failure);
        Assert.Null(manager.Condition);

        var sales = await result.Invoker.InvokeAsync(contract.QualifiedName,
            new RowFilterInput(contract.QualifiedName, "Catalogue.Product", "sales.dev", ["Sales"]).ToJson());
        Assert.Equal("""{"field":"status","op":"ne","value":"Draft"}""", sales.Condition!.Value.GetRawText());

        var broken = await result.Invoker.InvokeAsync("Catalogue.BrokenFilter",
            new RowFilterInput("Catalogue.BrokenFilter", "Catalogue.Brand", "sales.dev", ["Sales"]).ToJson());
        Assert.Equal("Contract 'Catalogue.BrokenFilter' failed: filter boom", broken.Failure);
        Assert.Equal(ContractKind.RowFilter, broken.Kind);
    }

    [Fact]
    public void The_matcher_binds_the_filter_with_its_schema()
    {
        var (_, model) = Fixture.Build(Good);
        var assembly = ExtensionAssemblyLoader.Load(Fixture.DebugDll(Good, "RowFilters.Extensions"));
        var match = ContractMatcher.Match(model, [assembly]);
        Assert.Empty(match.Problems);
        var bound = match.Bound.Single(b => b.Schema.QualifiedName == "Catalogue.ProductsForRole");
        Assert.IsAssignableFrom<IRowFilter>(bound.Implementation);
        Assert.Equal(ContractKind.RowFilter, bound.Schema.Kind);
        Assert.Equal(3, match.Bound.Count);
    }

    [Fact]
    public void Mismatches_name_rowFilter_and_use_the_existing_codes()
    {
        var result = Fixture.Load(Mismatch);
        Assert.Null(result.Invoker);
        var diagnostics = ExtensionDiagnostics(result);
        Assert.Equal(new[] { Codes.ContractNotImplemented, Codes.DuplicateImplementation, Codes.ContractKind, Codes.ContractKind, Codes.UnusableImplementation }.Order(),
            diagnostics.Select(d => d.Code).Order());
        Assert.All(diagnostics, d => Assert.Equal(Severity.Error, d.Severity));

        var missing = Assert.Single(diagnostics, d => d.Code == Codes.ContractNotImplemented);
        Assert.Equal($"contract 'Catalogue.BrandVisible' (rowFilter) has no implementation in {Project}", missing.Message);
        var yaml = Path.Combine(Mismatch, "features/catalogue/catalogue.app.yaml");
        Assert.Equal(("features/catalogue/catalogue.app.yaml", SourceLocationTests.LineOf(yaml, "  BrandVisible:"), 3), (missing.File, missing.Line, missing.Col));

        var duplicate = Assert.Single(diagnostics, d => d.Code == Codes.DuplicateImplementation);
        var firstLine = SourceLocationTests.LineOf(Source("AFirstFilter"), "Filter(");
        Assert.Equal($"contract 'Catalogue.ProductsForRole' is already implemented by {Project}.AFirstFilter (extensions/{Project}/AFirstFilter.cs:{firstLine})", duplicate.Message);
        Assert.Equal(($"extensions/{Project}/BSecondFilter.cs", SourceLocationTests.LineOf(Source("BSecondFilter"), "Filter("), 1), (duplicate.File, duplicate.Line, duplicate.Col));

        var wrongRule = Assert.Single(diagnostics, d => d.File.EndsWith("/WrongKind.cs", StringComparison.Ordinal));
        Assert.Equal("WrongKind implements contract 'Catalogue.WrongKind' as a rule, but the model declares it as a rowFilter", wrongRule.Message);
        Assert.Equal(Codes.ContractKind, wrongRule.Code);

        var wrongFilter = Assert.Single(diagnostics, d => d.File.EndsWith("/RuleInstead.cs", StringComparison.Ordinal));
        Assert.Equal("RuleInstead implements contract 'Catalogue.RuleInstead' as a rowFilter, but the model declares it as a rule", wrongFilter.Message);
        Assert.Equal(($"extensions/{Project}/RuleInstead.cs", SourceLocationTests.LineOf(Source("RuleInstead"), "Filter("), 1), (wrongFilter.File, wrongFilter.Line, wrongFilter.Col));

        var helper = Assert.Single(diagnostics, d => d.File.EndsWith("/FilterHelper.cs", StringComparison.Ordinal));
        Assert.Equal("FilterHelper derives from RowFilter but has no [KaruContract] attribute", helper.Message);
        Assert.Equal(Codes.UnusableImplementation, helper.Code);
    }

    [Fact]
    public void Matcher_problems_carry_the_kind_names()
    {
        var (_, model) = Fixture.Build(Mismatch);
        var assembly = ExtensionAssemblyLoader.Load(Fixture.DebugDll(Mismatch, Project));
        var match = ContractMatcher.Match(model, [assembly]);
        var wrong = match.Problems.Single(p => p.Kind == MatchProblemKind.WrongKind && p.Contract == "Catalogue.WrongKind");
        Assert.Equal(("rowFilter", "rule"), (wrong.Expected, wrong.Actual));
        var reverse = match.Problems.Single(p => p.Kind == MatchProblemKind.WrongKind && p.Contract == "Catalogue.RuleInstead");
        Assert.Equal(("rule", "rowFilter"), (reverse.Expected, reverse.Actual));
        var missing = match.Problems.Single(p => p.Kind == MatchProblemKind.NotImplemented);
        Assert.Equal(("Catalogue.BrandVisible", "rowFilter"), (missing.Contract, missing.Expected));
        Assert.Equal("RowFilter", match.Problems.Single(p => p.Kind == MatchProblemKind.NoAttribute).Actual);
    }

    [Fact]
    public void Matching_without_requireAll_ignores_the_unimplemented_filter()
    {
        var (_, model) = Fixture.Build(Mismatch);
        var assembly = ExtensionAssemblyLoader.Load(Fixture.DebugDll(Mismatch, Project));
        Assert.DoesNotContain(ContractMatcher.Match(model, [assembly], requireAll: false).Problems, p => p.Kind == MatchProblemKind.NotImplemented);
    }

    static string Source(string cls) => Path.Combine(Mismatch, "extensions", Project, cls + ".cs");
}
