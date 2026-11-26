using Microsoft.CodeAnalysis;

namespace Karu.Extensions.Generator.Tests;

/// <summary>add-reference-snapshot group 4 (reference-snapshots "Shared enum type", design D8): a snapshot field's typed
/// accessor takes the C# type of the field at the end of its path, across features, and shares its source's enum; one
/// that does not resolve emits nothing and leaves the error to the model loader.</summary>
public sealed class SnapshotGenerationTests
{
    const string Tax = """
        types:
          TaxClass: { type: enum, values: [Standard, Reduced, Zero] }
        """;

    const string Catalogue = """
        valueObjects:
          Origin:
            fields:
              country: { type: string, required: true }
              zone: { type: enum, values: [Home, Abroad] }
        entities:
          Category:
            fields:
              name: string
              taxClass: Tax.TaxClass
          Product:
            fields:
              sku: { type: string, max: 40, required: true }
              price: { type: decimal, required: true }
              category: Category
              note: string?
              origin: Origin
        """;

    const string Sales = """
        entities:
          Order:
            aggregate: true
            fields:
              number: string
            children:
              lines: { entity: OrderLine, key: product }
          OrderLine:
            fields:
              product: Catalogue.Product
              sku: { snapshot: product.sku }
              unitPrice: { snapshot: product.price }
              taxClass: { snapshot: product.category.taxClass }
              note: { snapshot: product.note }
              zone: { snapshot: product.origin.zone }
          Invoice:
            fields:
              line: OrderLine?
              lineTax: { snapshot: line.taxClass }
        """;

    static GeneratorDriver Run(string sales, out Compilation compilation) =>
        GeneratorTest.Driver(new ModelText("/models/tax.app.yaml", Tax), new ModelText("/models/catalogue.app.yaml", Catalogue),
                new ModelText("/models/sales.app.yaml", sales))
            .RunGeneratorsAndUpdateCompilation(GeneratorTest.Compilation(), out compilation, out _);

    static IPropertySymbol Property(Compilation compilation, string type, string name) =>
        (IPropertySymbol)compilation.GetTypeByMetadataName(type)!.GetMembers(name).Single();

    [Fact]
    public void Shared_enum_type()
    {
        var driver = Run(Sales, out var compilation);
        GeneratorTest.Success(driver, compilation);
        var taxClass = Property(compilation, "Karu.Generated.Sales.OrderLine", "TaxClass");
        Assert.Equal("Karu.Generated.Catalogue.CategoryTaxClass", taxClass.Type.ToDisplayString());
        Assert.Null(compilation.GetTypeByMetadataName("Karu.Generated.Sales.OrderLineTaxClass"));
        // A snapshot of a snapshot shares it too.
        var lineTax = Property(compilation, "Karu.Generated.Sales.Invoice", "LineTax");
        Assert.Equal(taxClass.Type.OriginalDefinition, ((INamedTypeSymbol)lineTax.Type).TypeArguments.Single().OriginalDefinition);
        Assert.Null(compilation.GetTypeByMetadataName("Karu.Generated.Sales.InvoiceLineTax"));
    }

    [Fact]
    public void A_snapshot_takes_the_source_type_and_the_path_requiredness()
    {
        var driver = Run(Sales, out var compilation);
        GeneratorTest.Success(driver, compilation);
        var sku = Property(compilation, "Karu.Generated.Sales.OrderLine", "Sku");
        Assert.Equal((SpecialType.System_String, NullableAnnotation.NotAnnotated), (sku.Type.SpecialType, sku.Type.NullableAnnotation));
        var price = Property(compilation, "Karu.Generated.Sales.OrderLine", "UnitPrice");
        Assert.Equal(SpecialType.System_Decimal, price.Type.SpecialType);
        var note = Property(compilation, "Karu.Generated.Sales.OrderLine", "Note");
        Assert.Equal(NullableAnnotation.Annotated, note.Type.NullableAnnotation);
        var zone = Property(compilation, "Karu.Generated.Sales.OrderLine", "Zone");
        Assert.Equal("Karu.Generated.Catalogue.OriginValueZone", ((INamedTypeSymbol)zone.Type).TypeArguments.Single().ToDisplayString());
        // Invoice's line is optional, so its snapshot is nullable.
        Assert.Equal(NullableAnnotation.Annotated, Property(compilation, "Karu.Generated.Sales.Invoice", "LineTax").Type.NullableAnnotation);
    }

    [Theory]
    [InlineData("sku: { snapshot: product.sku }", "sku: { snapshot: product.skew }")]
    [InlineData("sku: { snapshot: product.sku }", "sku: { snapshot: product.category }")]
    [InlineData("sku: { snapshot: product.sku }", "sku: { snapshot: product.sku.name }")]
    public void An_unresolvable_snapshot_emits_nothing(string from, string to)
    {
        var driver = Run(Sales.Replace(from, to), out var compilation);
        GeneratorTest.Success(driver, compilation);
        Assert.Empty(compilation.GetTypeByMetadataName("Karu.Generated.Sales.OrderLine")!.GetMembers("Sku"));
    }
}
