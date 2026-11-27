using Microsoft.CodeAnalysis;

namespace Karu.Extensions.Generator.Tests;

public class IncrementalGenerationTests
{
    [Fact]
    public void Changing_one_file_does_not_reparse_an_unchanged_sibling()
    {
        var first = new ModelText("/catalogue.app.yaml", EntityViewTests.Model);
        var second = new ModelText("/orders.app.yaml", "entities: {Order: {}}");
        var compilation = GeneratorTest.Compilation();
        var driver = GeneratorTest.Driver(first, second).RunGenerators(compilation);
        driver = driver.ReplaceAdditionalText(first, new ModelText(first.Path, EntityViewTests.Model.Replace("warrantyMonths", "warrantyPeriodMonths"))).RunGenerators(compilation);
        var reasons = Assert.Single(driver.GetRunResult().Results).TrackedSteps["Parse"].SelectMany(s => s.Outputs).Select(o => o.Reason).ToArray();
        Assert.Equal(1, reasons.Count(r => r == IncrementalStepRunReason.Cached));
        Assert.Equal(1, reasons.Count(r => r == IncrementalStepRunReason.Modified));
    }

    [Fact]
    public void Generator_assembly_targets_netstandard_and_has_no_runtime_model_or_SDK_dependency()
    {
        var assembly = typeof(ModelGenerator).Assembly;
        Assert.Equal(".NETStandard,Version=v2.0", assembly.GetCustomAttributes(typeof(System.Runtime.Versioning.TargetFrameworkAttribute), false)
            .Cast<System.Runtime.Versioning.TargetFrameworkAttribute>().Single().FrameworkName);
        Assert.DoesNotContain(assembly.GetReferencedAssemblies(), a => a.Name is "Karu.Model" or "Karu.Metamodel" or "Karu.Extensions.Sdk" or "Newtonsoft.Json" or "NJsonSchema");
    }

    [Fact]
    public void Unchanged_content_reuses_the_parse_projection_including_replaced_text_objects()
    {
        var input = new ModelText("/catalogue.app.yaml", EntityViewTests.Model);
        var compilation = GeneratorTest.Compilation();
        var driver = GeneratorTest.Driver(input).RunGenerators(compilation);
        driver = driver.ReplaceAdditionalText(input, new ModelText(input.Path, EntityViewTests.Model)).RunGenerators(compilation);
        var steps = Assert.Single(driver.GetRunResult().Results).TrackedSteps["Parse"];
        Assert.All(steps.SelectMany(s => s.Outputs), o => Assert.Equal(IncrementalStepRunReason.Cached, o.Reason));
    }

    [Fact]
    public void Change_add_remove_and_reorder_update_outputs_without_stale_declarations()
    {
        var first = new ModelText("/catalogue.app.yaml", EntityViewTests.Model);
        var second = new ModelText("/orders.app.yaml", "entities: { Order: {} }");
        var compilation = GeneratorTest.Compilation();
        var driver = GeneratorTest.Driver(first).RunGenerators(compilation);
        Assert.Contains("Catalogue.Product.g.cs", GeneratorTest.Sources(driver).Keys);
        driver = driver.AddAdditionalTexts([second]).RunGenerators(compilation);
        Assert.Contains("Orders.Order.g.cs", GeneratorTest.Sources(driver).Keys);
        var expected = GeneratorTest.Sources(driver);
        var reordered = GeneratorTest.Driver(second, first).RunGenerators(compilation);
        Assert.Equal(expected, GeneratorTest.Sources(reordered));
        var renamed = new ModelText(first.Path, EntityViewTests.Model.Replace("warrantyMonths", "warrantyPeriodMonths").Replace("Brand:", "Maker:").Replace("ref: Brand", "ref: Maker"));
        driver = driver.ReplaceAdditionalText(first, renamed).RunGenerators(compilation);
        Assert.DoesNotContain("WarrantyMonths", string.Join("\n", GeneratorTest.Sources(driver).Values));
        Assert.DoesNotContain("Catalogue.Brand.g.cs", GeneratorTest.Sources(driver).Keys);
        driver = driver.RemoveAdditionalTexts([renamed]).RunGenerators(compilation);
        Assert.All(GeneratorTest.Sources(driver).Keys, key => Assert.StartsWith("Orders.", key));
        driver = driver.RemoveAdditionalTexts([second]).RunGenerators(compilation);
        Assert.Empty(GeneratorTest.Sources(driver));
    }

    [Fact]
    public void Non_application_inputs_are_ignored_and_empty_application_input_is_valid()
    {
        var driver = GeneratorTest.Driver(new ModelText("/catalogue.ui.yaml", "broken: ["),
            new ModelText("/infra.yaml", "broken: ["), new ModelText("/empty.app.yaml", ""))
            .RunGenerators(GeneratorTest.Compilation());
        Assert.Empty(driver.GetRunResult().Diagnostics);
        Assert.Empty(GeneratorTest.Sources(driver));
    }

    [Fact]
    public void Absolute_input_paths_do_not_change_generated_source_or_hint_names()
    {
        var one = GeneratorTest.Run(EntityViewTests.Model, path: "/machine-one/catalogue.app.yaml").Driver;
        var two = GeneratorTest.Run(EntityViewTests.Model, path: "/different/machine-two/catalogue.app.yaml").Driver;
        Assert.Equal(GeneratorTest.Sources(one), GeneratorTest.Sources(two));
        Assert.DoesNotContain("machine", string.Join("\n", GeneratorTest.Sources(one).Values));
    }

    [Fact]
    public void Field_rename_rebuild_removes_the_member_and_reports_CS1061_at_implementation()
    {
        const string source = "public static class Probe { public static int? Read(Karu.Generated.Catalogue.Product p) => p.WarrantyMonths; }";
        var input = new ModelText("/catalogue.app.yaml", EntityViewTests.Model);
        var compilation = GeneratorTest.Compilation(source);
        var driver = GeneratorTest.Driver(input).RunGeneratorsAndUpdateCompilation(compilation, out var baseline, out _);
        GeneratorTest.Success(driver, baseline);
        driver = driver.ReplaceAdditionalText(input, new ModelText(input.Path, EntityViewTests.Model.Replace("warrantyMonths", "warrantyPeriodMonths")))
            .RunGeneratorsAndUpdateCompilation(compilation, out var changed, out _);
        Assert.Empty(driver.GetRunResult().Diagnostics);
        var error = Assert.Single(changed.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
        Assert.Equal("CS1061", error.Id);
        Assert.Contains("WarrantyMonths", error.GetMessage());
        Assert.Equal("Implementation.cs", error.Location.GetLineSpan().Path);
    }

    [Fact]
    public void Removed_application_input_invalidates_old_typed_references()
    {
        var input = new ModelText("/catalogue.app.yaml", EntityViewTests.Model);
        var compilation = GeneratorTest.Compilation("public class Probe { public Karu.Generated.Catalogue.Product Value; }");
        var driver = GeneratorTest.Driver(input).RunGeneratorsAndUpdateCompilation(compilation, out var baseline, out _);
        GeneratorTest.Success(driver, baseline);
        driver = driver.RemoveAdditionalTexts([input]).RunGeneratorsAndUpdateCompilation(compilation, out var changed, out _);
        Assert.Empty(GeneratorTest.Sources(driver));
        Assert.Contains(changed.GetDiagnostics(), d => d.Id == "CS0234");
    }

    [Fact]
    public void Cancellation_propagates_without_becoming_a_yaml_diagnostic()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => GeneratorTest.Driver(new ModelText("/catalogue.app.yaml", EntityViewTests.Model))
            .RunGenerators(GeneratorTest.Compilation(), cancellation.Token));
    }

    [Fact]
    public void Editing_a_query_reparses_only_its_file()
    {
        const string catalogue = "entities: {Stock: {fields: {onHand: {type: int}}}}\nqueries: {StockByProduct: {from: Stock, select: [id], params: {productId: {type: int}}}}";
        var first = new ModelText("/catalogue.app.yaml", catalogue);
        var second = new ModelText("/sales.app.yaml",
            "entities: {Cart: {}}\ncontracts: {PlaceOrder: {kind: commandHandler, input: Cart, data: {queries: [Catalogue.StockByProduct]}}}\ncommands: {Checkout: {on: Cart, handler: PlaceOrder}}");
        var compilation = GeneratorTest.Compilation();
        var driver = GeneratorTest.Driver(first, second).RunGenerators(compilation);
        driver = driver.ReplaceAdditionalText(first, new ModelText(first.Path, catalogue.Replace("type: int", "type: string"))).RunGenerators(compilation);
        var outputs = Assert.Single(driver.GetRunResult().Results).TrackedSteps["Parse"].SelectMany(s => s.Outputs).ToArray();
        Assert.Equal(1, outputs.Count(o => o.Reason == IncrementalStepRunReason.Cached));
        Assert.Equal(1, outputs.Count(o => o.Reason == IncrementalStepRunReason.Modified));
    }
}
