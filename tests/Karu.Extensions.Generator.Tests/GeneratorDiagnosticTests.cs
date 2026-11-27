using Karu.Model.Diagnostics;
using Karu.Model.Yaml;
using Microsoft.CodeAnalysis;

namespace Karu.Extensions.Generator.Tests;

public class GeneratorDiagnosticTests
{
    [Theory]
    [InlineData("catalogue")]
    [InlineData("order-management")]
    [InlineData("HTTP-api")]
    [InlineData("myXMLFeature")]
    public void Feature_qualifiers_match_the_actual_metamodel(string feature)
    {
        var (driver, compilation) = GeneratorTest.Run("entities: {Product: {}}", path: "/models/" + feature + ".app.yaml");
        GeneratorTest.Success(driver, compilation);
        Assert.NotNull(compilation.GetTypeByMetadataName("Karu.Generated." + Karu.Metamodel.Naming.PascalCase(feature) + ".Product"));
    }

    [Fact]
    public void Keyword_identifiers_and_identical_entity_names_in_separate_features_compile()
    {
        var driver = GeneratorTest.Driver(new ModelText("/catalogue.app.yaml", "entities: {class: {fields: {namespace: {type: enum, values: [class, default]}}}, Product: {}}"),
            new ModelText("/orders.app.yaml", "entities: {Product: {}}"));
        driver = driver.RunGeneratorsAndUpdateCompilation(GeneratorTest.Compilation("""
            public static class Probe
            {
                public static string Name() => Karu.Generated.Catalogue.@class.Fields.Namespace;
                public static bool Read(Karu.Generated.Catalogue.Product left, Karu.Generated.Orders.Product right) => left.Id == right.Id;
            }
            """), out var compilation, out _);
        GeneratorTest.Success(driver, compilation);
        Assert.Equal("namespace", GeneratorTest.Invoke(compilation, "Probe", "Name"));
    }

    [Theory]
    [InlineData("entities: []")]
    [InlineData("entities: { Product: [] }")]
    [InlineData("entities: { Product: { fields: [] } }")]
    [InlineData("entities: { Product: { fields: { price: Money } } }")]
    [InlineData("entities: { Product: { fields: { price: 3 } } }")]
    [InlineData("entities: { Product: { fields: { price: {type: money} } } }")]
    [InlineData("entities: { Product: { fields: { price: {type: int, required: 'yes'} } } }")]
    [InlineData("entities: { Product: { fields: { status: {type: enum, values: []} } } }")]
    [InlineData("entities: { Product: { fields: { brand: {ref: Missing} } } }")]
    [InlineData("contracts: { Check: {kind: calculation, input: Missing, output: bool} }")]
    [InlineData("entities: {Product: {}}\ncontracts: { Check: {kind: calculation, input: Product, output: enum} }")]
    [InlineData("contracts: { Check: {kind: unknown} }")]
    [InlineData("[a, b]")]
    public void Unsupported_projection_is_a_positioned_error_not_silently_ignored(string yaml)
    {
        var (driver, _) = GeneratorTest.Run(yaml);
        var diagnostics = driver.GetRunResult().Diagnostics;
        Assert.DoesNotContain(diagnostics, d => d.Id is "CS8785" or "CS8784");
        Assert.Contains(diagnostics, d => d.Id == "KARUG002" && d.Severity == DiagnosticSeverity.Error
            && d.Location.GetLineSpan().Path == "/models/catalogue.app.yaml");
    }

    [Theory]
    [InlineData("record")]
    [InlineData("id")]
    [InlineData("fields")]
    [InlineData("entityName")]
    [InlineData("wrap")]
    [InlineData("product")]
    [InlineData("toString")]
    [InlineData("getHashCode")]
    public void Infrastructure_collisions_point_to_the_exact_field_token(string field)
    {
        var yaml = "entities:\n  Product:\n    fields:\n      " + field + ": {type: string}\n";
        var (driver, _) = GeneratorTest.Run(yaml);
        var diagnostic = Assert.Single(driver.GetRunResult().Diagnostics);
        Assert.Equal("KARUG003", diagnostic.Id);
        Assert.Equal(field, yaml.Substring(diagnostic.Location.SourceSpan.Start, diagnostic.Location.SourceSpan.Length));
        Assert.Equal(new Microsoft.CodeAnalysis.Text.LinePosition(3, 6), diagnostic.Location.GetLineSpan().StartLinePosition);
        Assert.Contains(field, diagnostic.GetMessage());
        Assert.Empty(GeneratorTest.Sources(driver));
    }

    [Theory]
    [InlineData("a: 1\na: 2\n")]
    [InlineData("a: [x\n")]
    [InlineData("a: &x 1\n")]
    [InlineData("a: *x\n")]
    [InlineData("a: {<<: {b: 1}}\n")]
    [InlineData("a: 1\n---\nb: 2\n")]
    [InlineData("a:\n\tb: 1\n")]
    public void Shared_reader_diagnostic_code_message_and_position_match_runtime(string yaml)
    {
        var runtime = new List<Karu.Model.Diagnostics.Diagnostic>();
        YamlTreeLoader.LoadText(yaml, "/models/catalogue.app.yaml", runtime);
        Assert.NotEmpty(runtime);
        var (driver, _) = GeneratorTest.Run(yaml);
        var generated = driver.GetRunResult().Diagnostics;
        Assert.Equal(runtime.Count, generated.Length);
        for (var i = 0; i < runtime.Count; i++)
        {
            Assert.Equal("KARUG001", generated[i].Id);
            Assert.Contains(runtime[i].Code + ": " + runtime[i].Message, generated[i].GetMessage());
            Assert.Equal((runtime[i].Line - 1, runtime[i].Col - 1),
                (generated[i].Location.GetLineSpan().StartLinePosition.Line, generated[i].Location.GetLineSpan().StartLinePosition.Character));
        }
    }

    [Fact]
    public void Unreadable_additional_text_is_an_error()
    {
        var driver = GeneratorTest.Driver(new ModelText("/catalogue.app.yaml", null)).RunGenerators(GeneratorTest.Compilation());
        Assert.Equal("KARUG001", Assert.Single(driver.GetRunResult().Diagnostics).Id);
    }

    [Fact]
    public void Duplicate_feature_identities_do_not_crash_or_emit_duplicate_types()
    {
        var driver = GeneratorTest.Driver(new ModelText("/one/catalogue.app.yaml", EntityViewTests.Model),
            new ModelText("/two/catalogue.app.yaml", EntityViewTests.Model)).RunGenerators(GeneratorTest.Compilation());
        Assert.All(driver.GetRunResult().Diagnostics, d => Assert.Equal("KARUG003", d.Id));
        Assert.NotEmpty(driver.GetRunResult().Diagnostics);
        Assert.Empty(GeneratorTest.Sources(driver));
    }

    [Theory]
    [InlineData("entities: { Product: { fields: { status: {type: enum, values: [Active]} } }, ProductStatus: {} }")]
    [InlineData("entities: { Product: {}, CheckRule: {} }\ncontracts: { Check: {kind: rule, input: Product} }")]
    [InlineData("entities: { Product: {fields: {name: {type: string}, Name: {type: string}}} }")]
    [InlineData("entities: { Product: {}, BuyInput: {} }\ncommands: { Buy: {on: Product} }")]
    [InlineData("entities: { Product: {}, ChangedEvent: {} }\nevents: { Changed: {fields: {price: decimal}} }")]
    public void Converted_type_and_member_collisions_are_generator_errors(string yaml)
    {
        var (driver, _) = GeneratorTest.Run(yaml);
        Assert.Contains(driver.GetRunResult().Diagnostics, d => d.Id == "KARUG003");
        Assert.DoesNotContain(driver.GetRunResult().Diagnostics, d => d.Id == "CS8785");
    }

    [Fact]
    public void Enum_type_names_cannot_be_shadowed_by_an_unrelated_entity_property()
    {
        var (driver, compilation) = GeneratorTest.Run("entities: {Product: {fields: {status: {type: enum, values: [Active]}, productStatus: {type: string}}}}");
        GeneratorTest.Success(driver, compilation);
    }

    // --- typed handler data (add-typed-handler-data design D7) ---

    [Fact]
    public void A_cross_feature_data_target_without_its_file_is_KARUG002_at_the_entry()
    {
        const string yaml = """
            entities:
              Cart: {}
            contracts:
              PlaceOrder: { kind: commandHandler, input: Cart, data: { queries: [Catalogue.StockByProduct] } }
            commands:
              Checkout: { on: Cart, handler: PlaceOrder }
            """;
        var (driver, _) = GeneratorTest.Run(yaml, path: "/models/sales.app.yaml");
        var error = Assert.Single(driver.GetRunResult().Diagnostics);
        Assert.Equal("KARUG002", error.Id);
        Assert.Contains("data target 'Catalogue.StockByProduct' is in feature 'Catalogue', which is not supplied; include that feature's .app.yaml as AdditionalFiles", error.GetMessage());
        var span = error.Location.GetLineSpan();
        Assert.Equal(3, span.StartLinePosition.Line);
        Assert.Equal("Catalogue.StockByProduct", yaml.Split('\n')[3].Substring(span.StartLinePosition.Character, "Catalogue.StockByProduct".Length));
    }

    [Fact]
    public void Supplying_the_target_feature_clears_KARUG002()
    {
        var catalogue = new ModelText("/models/catalogue.app.yaml", "entities: {Stock: {}}\nqueries: {StockByProduct: {from: Stock, select: [id]}}");
        var sales = new ModelText("/models/sales.app.yaml",
            "entities: {Cart: {}}\ncontracts: {PlaceOrder: {kind: commandHandler, input: Cart, data: {queries: [Catalogue.StockByProduct]}}}\ncommands: {Checkout: {on: Cart, handler: PlaceOrder}}");
        var driver = GeneratorTest.Driver(catalogue, sales).RunGeneratorsAndUpdateCompilation(GeneratorTest.Compilation(), out var compilation, out _);
        GeneratorTest.Success(driver, compilation);
    }

    [Theory]
    [InlineData("data: { queries: [Missing] }")]
    [InlineData("data: { creates: [Missing], commands: [Missing] }")]
    [InlineData("data: { queries: [Sales.Missing.Deep] }")]
    public void A_data_target_that_does_not_resolve_is_left_to_the_model_loader(string data)
    {
        var (driver, compilation) = GeneratorTest.Run("entities: {Cart: {}}\ncontracts: {PlaceOrder: {kind: commandHandler, input: Cart, " + data
            + "}}\ncommands: {Checkout: {on: Cart, handler: PlaceOrder}}", path: "/models/sales.app.yaml");
        GeneratorTest.Success(driver, compilation);
    }
}
