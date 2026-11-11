using Karu.Model.Diagnostics;

namespace Karu.Model.Tests;

/// <summary>The rowFilter entity keyword and the rowFilter contract kind with its entity key in the application schema
/// (add-conditions-audit-row-filter D2).</summary>
public class RowFilterSchemaTests
{
    const string Valid = """
        entities:
          Product:
            fields:
              name: { type: string }
            rowFilter: ProductsForRole
        contracts:
          ProductsForRole: { kind: rowFilter, entity: Product }
          Other:           { kind: rowFilter, entity: Catalogue.Product, reads: [Product] }
        """;

    static IReadOnlyList<Diagnostic> Check(string yaml) => ValueObjectSchemaTests.Check(yaml);

    [Fact]
    public void A_row_filter_entity_and_contract_load() => Assert.Empty(Check(Valid));

    [Fact]
    public void Row_filter_must_be_an_unqualified_contract_name() =>
        Assert.NotEmpty(Check(Valid.Replace("rowFilter: ProductsForRole", "rowFilter: Catalogue.ProductsForRole")));

    [Fact]
    public void Row_filter_must_be_a_string() =>
        Assert.NotEmpty(Check(Valid.Replace("rowFilter: ProductsForRole", "rowFilter: [ProductsForRole]")));

    [Fact]
    public void The_entity_key_is_checked_like_input() =>
        Assert.NotEmpty(Check(Valid.Replace("entity: Product }", "entity: product }")));

    [Fact]
    public void A_misspelt_entity_key_is_a_positioned_error()
    {
        var d = Assert.Single(Check(Valid.Replace("kind: rowFilter, entity: Product }", "kind: rowFilter, entiy: Product }")), x => x.Code == Codes.UnknownKey);
        Assert.True(d.Line > 0 && d.Col > 0);
        Assert.Contains("Did you mean 'entity'?", d.Message);
    }
}
