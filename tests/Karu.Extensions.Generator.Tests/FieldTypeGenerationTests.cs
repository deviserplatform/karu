using Microsoft.CodeAnalysis;

namespace Karu.Extensions.Generator.Tests;

/// <summary>add-field-types group 2: the generator reads named types and short fields as the model loader does, so a
/// short-form model generates exactly the sources of its long-form twin (design D6).</summary>
public sealed class FieldTypeGenerationTests
{
    const string Tax = """
        types:
          TaxClass: { type: enum, values: [Standard, Reduced, Special], default: Standard }
        entities:
          Country:
            fields:
              code: { type: string, max: 2, required: true }
        """;

    const string ShortSales = """
        types:
          Money: { type: decimal, precision: 12, scale: 2, min: 0 }
        valueObjects:
          Address:
            fields:
              city: string
              zip: string?
              taxClass: Tax.TaxClass?
        entities:
          Order:
            fields:
              country: Tax.Country
              shipping: Address
              total: Money
              price: { type: Money, required: true }
              taxClass: { type: Tax.TaxClass }
              replaces: Order?
              placedAt: datetime
        commands:
          Ship:
            on: Order
            input:
              carrier: string
              quantity: int?
        """;

    const string LongSales = """
        valueObjects:
          Address:
            fields:
              city: { type: string, required: true }
              zip: { type: string }
              taxClass: { type: enum, values: [Standard, Reduced, Special] }
        entities:
          Order:
            fields:
              country: { ref: Tax.Country, required: true }
              shipping: { value: Address, required: true }
              total: { type: decimal, required: true }
              price: { type: decimal, required: true }
              taxClass: { type: enum, values: [Standard, Reduced, Special] }
              replaces: { ref: Order }
              placedAt: { type: datetime, required: true }
        commands:
          Ship:
            on: Order
            input:
              carrier: { type: string, required: true }
              quantity: { type: int }
        """;

    static GeneratorDriver Run(string sales, string tax = Tax) =>
        GeneratorTest.Driver(new ModelText("/models/tax.app.yaml", tax), new ModelText("/models/sales.app.yaml", sales))
            .RunGeneratorsAndUpdateCompilation(GeneratorTest.Compilation(), out _, out _);

    [Fact]
    public void Short_and_typed_fields_generate_the_long_form_sources()
    {
        var shortForm = Run(ShortSales);
        var longForm = Run(LongSales);
        Assert.Empty(shortForm.GetRunResult().Diagnostics);
        Assert.Empty(longForm.GetRunResult().Diagnostics);
        var expected = GeneratorTest.Sources(longForm);
        var actual = GeneratorTest.Sources(shortForm);
        Assert.Equal(expected.Keys, actual.Keys);
        foreach (var (name, text) in expected) Assert.Equal(text, actual[name]);
    }

    [Fact]
    public void An_optional_short_reference_is_nullable_and_an_enum_type_gives_the_per_field_enum()
    {
        var driver = GeneratorTest.Driver(new ModelText("/models/tax.app.yaml", Tax), new ModelText("/models/sales.app.yaml", ShortSales));
        driver = driver.RunGeneratorsAndUpdateCompilation(GeneratorTest.Compilation(), out var compilation, out _);
        GeneratorTest.Success(driver, compilation);
        var order = compilation.GetTypeByMetadataName("Karu.Generated.Sales.Order")!;
        var replaces = (IPropertySymbol)order.GetMembers("Replaces").Single();
        Assert.Equal(NullableAnnotation.Annotated, replaces.Type.NullableAnnotation);
        var country = (IPropertySymbol)order.GetMembers("Country").Single();
        Assert.Equal(NullableAnnotation.NotAnnotated, country.Type.NullableAnnotation);
        Assert.NotNull(compilation.GetTypeByMetadataName("Karu.Generated.Sales.OrderTaxClass"));
    }

    [Theory]
    [InlineData("total: Money", "total: Mony")]
    [InlineData("price: { type: Money, required: true }", "price: { type: Monie, required: true }")]
    [InlineData("city: string", "city: Order")]
    public void An_unresolved_or_misplaced_name_is_a_positioned_error(string from, string to)
    {
        var diagnostics = Run(ShortSales.Replace(from, to)).GetRunResult().Diagnostics;
        var d = Assert.Single(diagnostics);
        Assert.Equal("KARUG002", d.Id);
        Assert.Equal("/models/sales.app.yaml", d.Location.GetLineSpan().Path);
        var line = ShortSales.Replace(from, to).Split('\n').ToList().FindIndex(l => l.Contains(to));
        Assert.Equal(line, d.Location.GetLineSpan().StartLinePosition.Line);
    }
}
