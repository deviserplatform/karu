using Karu.Extensions.Sdk;
using Microsoft.CodeAnalysis;

namespace Karu.Extensions.Generator.Tests;

public sealed class ResolverGenerationTests
{
    internal const string Yaml = """
        entities:
          Product:
            fields:
              price: { type: decimal, required: true }
        contracts:
          Pick: { kind: approverResolver, input: Product }
        """;
    const string Implementation = """
        using Karu.Extensions.Sdk;
        using Karu.Generated.Catalogue;
        public sealed class PickImpl : PickApproverResolver
        {
            public override System.Collections.Generic.IReadOnlyList<string> Resolve(Product record) =>
                new[] { record.Price > 1000m ? "dev:manager" : "dev:other" };
        }
        public static class Probe
        {
            public static object Run(EntityRecord record) => ((IApproverResolver)new PickImpl()).Resolve(record);
        }
        """;

    [Theory]
    [InlineData(100, "dev:other")]
    [InlineData(1500, "dev:manager")]
    public void Typed_bridge_preserves_untyped_selection_and_inherited_binding(decimal price, string subject)
    {
        var (driver, compilation) = GeneratorTest.Run(Yaml, Implementation);
        GeneratorTest.Success(driver, compilation);
        var record = EntityRecord.Create(new EntitySchema("Catalogue.Product", [new("price", FieldKind.Decimal)]), new Dictionary<string, object?> { ["price"] = price });
        var selected = Assert.IsAssignableFrom<IReadOnlyList<string>>(GeneratorTest.Invoke(compilation, "Probe", "Run", record));
        Assert.Equal(new[] { subject }, selected);
        var wire = InvocationResult.ForApprovers("Catalogue.Pick", selected).ToJson();
        Assert.Equal(wire, InvocationResult.FromJson(wire).ToJson());
        GeneratorTest.InAssembly(compilation, assembly =>
        {
            var type = assembly.GetType("PickImpl")!;
            Assert.Empty(type.GetCustomAttributes(typeof(KaruContractAttribute), false));
            Assert.Equal("Catalogue.Pick", Assert.IsType<KaruContractAttribute>(Assert.Single(type.GetCustomAttributes(typeof(KaruContractAttribute), true))).QualifiedName);
            var bridge = type.BaseType!.GetMethod("Resolve", [typeof(EntityRecord)])!;
            Assert.True(bridge.IsFinal);
            Assert.Equal("Catalogue.Pick", type.BaseType.GetField("ContractName")!.GetRawConstantValue());
            return true;
        });
    }

    [Fact]
    public void Wrong_record_and_missing_required_value_fail_before_selection()
    {
        var (_, compilation) = GeneratorTest.Run(Yaml, Implementation);
        var wrong = EntityRecord.Create(new EntitySchema("Catalogue.Other", []), new Dictionary<string, object?>());
        Assert.Throws<ArgumentException>(() => GeneratorTest.Invoke(compilation, "Probe", "Run", wrong));
        var absent = EntityRecord.Create(new EntitySchema("Catalogue.Product", [new("price", FieldKind.Decimal)]), new Dictionary<string, object?>());
        Assert.Contains("Catalogue.Product.price", Assert.Throws<InvalidOperationException>(() => GeneratorTest.Invoke(compilation, "Probe", "Run", absent)).Message);
    }

    [Theory]
    [InlineData("Missing")]
    [InlineData("Other.Product")]
    public void Invalid_input_is_positioned_and_emits_no_invalid_feature(string input)
    {
        var (driver, _) = GeneratorTest.Run(Yaml.Replace("input: Product", "input: " + input));
        var diagnostic = Assert.Single(driver.GetRunResult().Diagnostics);
        Assert.Equal("KARUG002", diagnostic.Id);
        Assert.Contains(input, diagnostic.GetMessage());
        Assert.Equal("/models/catalogue.app.yaml", diagnostic.Location.GetLineSpan().Path);
        Assert.True(diagnostic.Location.GetLineSpan().StartLinePosition.Line > 0);
        Assert.Empty(GeneratorTest.Sources(driver));
    }

    [Fact]
    public void Resolver_generated_type_collision_is_positioned()
    {
        var yaml = Yaml.Replace("  Product:", "  PickApproverResolver: {}\n  Product:");
        var (driver, _) = GeneratorTest.Run(yaml);
        Assert.Contains(driver.GetRunResult().Diagnostics, d => d.Id == "KARUG003" && d.GetMessage().Contains("PickApproverResolver", StringComparison.Ordinal));
        Assert.Empty(GeneratorTest.Sources(driver));
    }

    [Fact]
    public void Duplicate_input_feature_is_ambiguous_and_diagnosed()
    {
        var driver = GeneratorTest.Driver(new ModelText("/one/catalogue.app.yaml", Yaml), new ModelText("/two/catalogue.app.yaml", Yaml));
        driver = driver.RunGeneratorsAndUpdateCompilation(GeneratorTest.Compilation(), out _, out _);
        Assert.All(driver.GetRunResult().Diagnostics, d => Assert.Equal("KARUG003", d.Id));
        Assert.Equal(2, driver.GetRunResult().Diagnostics.Length);
        Assert.Empty(GeneratorTest.Sources(driver));
    }

    [Fact]
    public void Incremental_field_rename_breaks_typed_member_and_restoration_removes_renamed_member()
    {
        var original = new ModelText("/models/catalogue.app.yaml", Yaml);
        var renamed = new ModelText(original.Path, Yaml.Replace("price:", "amount:"));
        var driver = GeneratorTest.Driver(original);
        driver = driver.RunGeneratorsAndUpdateCompilation(GeneratorTest.Compilation(Implementation), out var baseline, out _);
        GeneratorTest.Success(driver, baseline);
        driver = driver.ReplaceAdditionalText(original, renamed).RunGeneratorsAndUpdateCompilation(GeneratorTest.Compilation(Implementation), out var broken, out _);
        Assert.Contains(broken.GetDiagnostics(), d => d.Id == "CS1061" && d.GetMessage().Contains("Price", StringComparison.Ordinal));
        driver = driver.ReplaceAdditionalText(renamed, original).RunGeneratorsAndUpdateCompilation(GeneratorTest.Compilation(Implementation), out var restored, out _);
        GeneratorTest.Success(driver, restored);
        var sources = GeneratorTest.Sources(driver).Values;
        Assert.Contains(sources, s => s.Contains(" Price =>", StringComparison.Ordinal));
        Assert.DoesNotContain(sources, s => s.Contains(" Amount =>", StringComparison.Ordinal));
    }
}
