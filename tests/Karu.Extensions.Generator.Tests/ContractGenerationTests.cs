using Karu.Extensions.Sdk;
using Microsoft.CodeAnalysis;

namespace Karu.Extensions.Generator.Tests;

public class ContractGenerationTests
{
    [Theory]
    [InlineData("string", "string", "\"hello\"")]
    [InlineData("int", "int", "42")]
    [InlineData("decimal", "decimal", "1299.123456789012345678m")]
    [InlineData("bool", "bool", "true")]
    [InlineData("date", "System.DateOnly", "new System.DateOnly(2026, 1, 2)")]
    [InlineData("datetime", "System.DateTime", "new System.DateTime(2026, 1, 2, 3, 4, 5, System.DateTimeKind.Utc)")]
    public void All_calculation_outputs_are_nullable_and_execute_through_existing_interfaces(string modelType, string clrType, string value)
    {
        var yaml = "entities: {Product: {}}\ncontracts: {Compute: {kind: calculation, input: Product, output: " + modelType + "}}";
        foreach (var expression in new[] { value, "null" })
        {
            var (driver, compilation) = GeneratorTest.Run(yaml, $$"""
                using Karu.Generated.Catalogue;
                using Karu.Extensions.Sdk;
                public class Implementation : ComputeCalculation { public override {{clrType}}? Calculate(Product input) => {{expression}}; }
                public static class Probe
                {
                    public static object? Value(EntityRecord r) => ((ICalculation)new Implementation()).Calculate(r);
                    public static System.Type Output() => ((ICalculation)new Implementation()).OutputType;
                }
                """);
            GeneratorTest.Success(driver, compilation);
            var record = EntityRecord.Create(new EntitySchema("Catalogue.Product", []), new Dictionary<string, object?>());
            var actual = GeneratorTest.Invoke(compilation, "Probe", "Value", record);
            if (expression == "null") Assert.Null(actual);
            else
            {
                object expected = modelType switch
                {
                    "string" => "hello", "int" => 42, "decimal" => 1299.123456789012345678m, "bool" => true,
                    "date" => new DateOnly(2026, 1, 2), _ => new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc)
                };
                Assert.Equal(expected, actual);
            }
            var outputType = (Type)GeneratorTest.Invoke(compilation, "Probe", "Output")!;
            Assert.NotNull(ContractMatcher.OutputKind(outputType));
        }
    }

    [Theory]
    [InlineData("output: bool", "output: decimal", "CS0508")]
    [InlineData("input: Product", "input: Brand", "CS0115")]
    [InlineData("IsPremium:", "Renamed:", "CS0246")]
    [InlineData("kind: calculation, input: Product, output: bool", "kind: rule, input: Product", "CS0246")]
    public void Yaml_contract_drift_invalidates_existing_implementations(string before, string after, string expectedCode)
    {
        var (baselineDriver, baseline) = GeneratorTest.Run(Model, Implementation);
        GeneratorTest.Success(baselineDriver, baseline);
        var (driver, compilation) = GeneratorTest.Run(Model.Replace(before, after), Implementation);
        Assert.Empty(driver.GetRunResult().Diagnostics);
        Assert.Contains(compilation.GetDiagnostics(), d => d.Id == expectedCode && d.Severity == DiagnosticSeverity.Error);
    }

    [Fact]
    public void Typed_bases_do_not_allow_overriding_the_untyped_adapter()
    {
        var (driver, compilation) = GeneratorTest.Run(Model, """
            using Karu.Generated.Catalogue;
            using Karu.Extensions.Sdk;
            public class Implementation : IsPremiumCalculation
            {
                public override bool? Calculate(Product p) => true;
                public override bool? Calculate(EntityRecord r) => false;
            }
            """);
        Assert.Empty(driver.GetRunResult().Diagnostics);
        Assert.Contains(compilation.GetDiagnostics(), d => d.Id == "CS0239");
    }

    internal const string Model = EntityViewTests.Model + "\ncontracts:\n  IsPremium: { kind: calculation, input: Product, output: bool }\n  CheckProduct: { kind: rule, input: Product }\n";
    internal const string Implementation = """
        using Karu.Generated.Catalogue;
        using Karu.Extensions.Sdk;
        public class Premium : IsPremiumCalculation
        {
            public override bool? Calculate(Product input) => input.Price > 1000m;
        }
        public class CheckImplementation : CheckProductRule
        {
            public override RuleResult Check(Product input) => RuleResult.Ok;
        }
        public static class Probe
        {
            public static object? Calculate(EntityRecord record) => ((ICalculation)new Premium()).Calculate(record);
            public static string Binding() => ((KaruContractAttribute)System.Attribute.GetCustomAttribute(typeof(Premium), typeof(KaruContractAttribute), true)!).QualifiedName;
        }
        """;

    [Fact]
    public void Generated_bases_bind_qualified_contracts_and_preserve_untyped_invocation()
    {
        var (driver, compilation) = GeneratorTest.Run(Model, Implementation);
        GeneratorTest.Success(driver, compilation);
        var record = EntityRecord.Create(new EntitySchema("Catalogue.Product", [new("price", FieldKind.Decimal)]),
            new Dictionary<string, object?> { ["price"] = 1299m });
        Assert.Equal(true, GeneratorTest.Invoke(compilation, "Probe", "Calculate", record));
        Assert.Equal("Catalogue.IsPremium", GeneratorTest.Invoke(compilation, "Probe", "Binding"));
        var wrong = EntityRecord.Create(new EntitySchema("Catalogue.Brand", []), new Dictionary<string, object?>());
        var error = Assert.Throws<ArgumentException>(() => GeneratorTest.Invoke(compilation, "Probe", "Calculate", wrong));
        Assert.Contains("Catalogue.Product", error.Message);
        Assert.Contains("Catalogue.Brand", error.Message);
    }

    [Fact]
    public void Runtime_matcher_skips_generated_abstract_bases_and_accepts_inherited_binding_and_nullable_output()
    {
        var (driver, compilation) = GeneratorTest.Run(Model, Implementation);
        GeneratorTest.Success(driver, compilation);
        var feature = new Karu.Metamodel.FeatureDef("catalogue", "Catalogue", [new("catalogue", "Product", [])], [])
        {
            Contracts = [new("IsPremium", "catalogue", Karu.Metamodel.ContractKind.Calculation, "Catalogue.Product", Karu.Metamodel.FieldType.Bool, []),
                new("CheckProduct", "catalogue", Karu.Metamodel.ContractKind.Rule, "Catalogue.Product", null, [])]
        };
        var model = new Karu.Metamodel.AppModel("m", "M", [feature], new Karu.Metamodel.DataSourceDef("default", "sqlite", "data/app.db", null));
        GeneratorTest.InAssembly(compilation, assembly =>
        {
            var match = ContractMatcher.Match(model, [new ExtensionAssembly(assembly, Path.Combine(AppContext.BaseDirectory, "generated.dll"), null)]);
            Assert.Empty(match.Problems);
            Assert.Equal(2, match.Bound.Count);
            return true;
        });
    }
}
