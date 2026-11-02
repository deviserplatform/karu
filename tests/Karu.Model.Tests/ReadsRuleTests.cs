using Karu.Model.Diagnostics;

namespace Karu.Model.Tests;

/// <summary>Task 3.1: contract <c>reads</c> targets (KARU905) and feature cycles (KARU906), design D12.</summary>
public class ReadsRuleTests
{
    const string Orders = "features/orders/orders.app.yaml";

    [Fact]
    public void Reads_another_features_entity()
    {
        Assert.Empty(ExtFixture.Load("ext-reads-other-feature"));
        var contract = ExtFixture.Build("ext-reads-other-feature").FindContract("Orders.StockIsAvailable")!;
        Assert.Equal(["Inventory.StockItem"], contract.Reads);
        Assert.Equal("Orders.Order", contract.Input);
    }

    [Fact]
    public void Reads_a_query() =>
        ExtFixture.Single("ext-reads-query", ExtFixture.App, 28, 63, Codes.ReadsTarget,
            "reads names entities only; 'AllProducts' is a query");

    [Fact]
    public void Misspelt_entity_has_a_did_you_mean() =>
        ExtFixture.Single("ext-reads-misspelt", Orders, 8, 57, Codes.ReadsTarget,
            "'StokItem' is not an entity of feature 'inventory'; did you mean 'StockItem'?");

    [Fact]
    public void Unknown_feature() =>
        ExtFixture.Single("ext-reads-unknown-feature", Orders, 8, 57, Codes.ReadsTarget,
            "feature 'Inventry' is not listed in app.yaml");

    [Fact]
    public void Two_features_read_each_other_is_one_cycle_error() =>
        ExtFixture.Single("ext-reads-cycle", "features/inventory/inventory.app.yaml", 9, 60, Codes.ReadsCycle,
            "reads makes features depend on each other in a cycle: orders → inventory → orders");

    [Fact]
    public void Read_of_the_own_feature_is_no_cycle()
    {
        Assert.Empty(ExtFixture.Load("ext-reads-own-feature"));
        Assert.Equal(["Catalogue.Brand"], ExtFixture.Build("ext-reads-own-feature").FindContract("Catalogue.ProductIsComplete")!.Reads);
    }
}
