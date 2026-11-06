using Karu.Metamodel;
using Karu.Model.Diagnostics;

namespace Karu.Model.Tests;

/// <summary>KARU314 is registry-only renamedFrom semantics. KARU313 remains field/input hints;
/// malformed registry names are schema KARU205. Entity and approval registries have separate claim namespaces.</summary>
public class RegistryHintTests
{
    static string Declaration(string name, string old) => $"\n  {name}:\n    renamedFrom: {old}\n"
        + ApprovalFixture.Valid[ApprovalFixture.Valid.IndexOf("    on: Product\n", StringComparison.Ordinal)..];

    [Theory]
    [InlineData("Item", "Catalogue.Item")]
    [InlineData("Catalogue.Item", "Catalogue.Item")]
    [InlineData("Legacy.Item", "Legacy.Item")]
    public void Registry_hints_qualify_local_names_and_preserve_explicit_old_features(string hint, string qualified)
    {
        using var m = new ApprovalFixture().Edit("Product:\n", $"Product:\n    renamedFrom: {hint}\n")
            .Edit("ProductApproval:\n", $"ProductApproval:\n    renamedFrom: {hint}\n");
        var result = m.Build();
        Assert.Empty(result.Diagnostics);
        var entity = result.Model!.FindEntity("Catalogue.Product")!;
        Assert.Equal(qualified, entity.RenamedFrom);
        Assert.Equal(qualified, Assert.Single(result.Model.Approvals).RenamedFrom);
        Assert.Equal(Naming.Table("catalogue", "Product"), entity.Table);
    }

    [Theory]
    [InlineData(false, "Product")]
    [InlineData(false, "Catalogue.Product")]
    [InlineData(true, "ProductApproval")]
    [InlineData(true, "Catalogue.ProductApproval")]
    public void Registry_hint_cannot_name_itself(bool approval, string old)
    {
        var key = approval ? "ProductApproval" : "Product";
        using var m = new ApprovalFixture().Edit(key + ":\n", key + $":\n    renamedFrom: {old}\n");
        Assert.Contains("itself", m.Error("KARU314", old + "\n").Message);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Two_declarations_cannot_claim_the_same_qualified_old_name(bool approval)
    {
        using var m = new ApprovalFixture();
        if (approval)
            m.Edit("ProductApproval:\n", "ProductApproval:\n    renamedFrom: Old\n")
                .Write(ApprovalFixture.App, m.Text() + Declaration("SecondApproval", "Catalogue.Old"));
        else
            m.Edit("Product:\n", "Product:\n    renamedFrom: Old\n")
                .Edit("entities:\n", "entities:\n  Other:\n    renamedFrom: Catalogue.Old\n    fields: { title: { type: string } }\n");
        // Declaration order puts Other first in the entity case; the conflicting *second* hint is reported.
        var token = approval ? "Catalogue.Old" : "Old\n";
        var d = m.Error("KARU314", token, occurrence: approval ? 1 : 2);
        Assert.Contains("already claimed", d.Message);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Registry_hint_cannot_claim_another_current_declaration(bool approval)
    {
        using var m = new ApprovalFixture();
        if (approval)
            m.Edit("ProductApproval:\n", "ProductApproval:\n    renamedFrom: SecondApproval\n")
                .Write(ApprovalFixture.App, m.Text() + Declaration("SecondApproval", "Old"));
        else
            m.Edit("Product:\n", "Product:\n    renamedFrom: Other\n")
                .Edit("entities:\n", "entities:\n  Other: { fields: { title: { type: string } } }\n");
        Assert.Contains("still declared", m.Error("KARU314", approval ? "SecondApproval\n" : "Other\n").Message);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Rename_cycles_are_positioned_errors_in_each_registry(bool approval)
    {
        using var m = new ApprovalFixture();
        if (approval)
            m.Edit("ProductApproval:\n", "ProductApproval:\n    renamedFrom: SecondApproval\n")
                .Write(ApprovalFixture.App, m.Text() + Declaration("SecondApproval", "ProductApproval"));
        else
            m.Edit("Product:\n", "Product:\n    renamedFrom: Other\n")
                .Edit("entities:\n", "entities:\n  Other: { renamedFrom: Product, fields: { title: { type: string } } }\n");
        var loaded = m.Load();
        var cycles = loaded.Diagnostics.Where(d => d.Code == "KARU314" && d.Message.Contains("cycle", StringComparison.Ordinal)).ToArray();
        Assert.Equal(2, cycles.Length);
        Assert.All(cycles, d => { Assert.Equal(ApprovalFixture.App, d.File); Assert.True(d.Line > 0 && d.Col > 0); });
        Assert.Null(MetamodelBuilder.Build(loaded).Model);
    }

    [Fact]
    public void Qualified_old_claims_are_unique_across_current_features()
    {
        using var m = new ApprovalFixture().Edit("Product:\n", "Product:\n    renamedFrom: Legacy.Item\n");
        m.Write("app.yaml", m.Text("app.yaml").Replace("[catalogue]", "[catalogue, orders]"));
        m.Write("features/orders/orders.app.yaml", "entities:\n  Order: { renamedFrom: Legacy.Item, fields: { title: { type: string } } }\n");
        Assert.Contains("already claimed", m.Error("KARU314", "Legacy.Item", file: "features/orders/orders.app.yaml").Message);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Cross_feature_current_claims_and_cycles_are_rejected_per_registry_kind(bool approval)
    {
        using var m = new ApprovalFixture();
        m.Write("app.yaml", m.Text("app.yaml").Replace("[catalogue]", "[catalogue, orders]"));
        if (approval)
        {
            m.Edit("ProductApproval:\n", "ProductApproval:\n    renamedFrom: Orders.OrderApproval\n");
            var orders = ApprovalFixture.Valid.Replace("Product", "Order")
                .Replace("OrderApproval:\n", "OrderApproval:\n    renamedFrom: Catalogue.ProductApproval\n");
            m.Write("features/orders/orders.app.yaml", orders);
        }
        else
        {
            m.Edit("Product:\n", "Product:\n    renamedFrom: Orders.Order\n");
            m.Write("features/orders/orders.app.yaml", "entities:\n  Order: { renamedFrom: Catalogue.Product, fields: { title: { type: string } } }\n");
        }
        var errors = m.Load().Diagnostics.Where(d => d.Code == "KARU314").ToArray();
        Assert.Equal(2, errors.Length);
        Assert.All(errors, d => Assert.Contains("cycle", d.Message));
        Assert.Contains(errors, d => d.File == ApprovalFixture.App);
        Assert.Contains(errors, d => d.File == "features/orders/orders.app.yaml");
        Assert.Null(m.Build().Model);
    }

    [Fact]
    public void Same_local_old_name_is_distinct_in_different_features()
    {
        using var m = new ApprovalFixture().Edit("Product:\n", "Product:\n    renamedFrom: Item\n");
        m.Write("app.yaml", m.Text("app.yaml").Replace("[catalogue]", "[catalogue, orders]"));
        m.Write("features/orders/orders.app.yaml", "entities:\n  Order: { renamedFrom: Item, fields: { title: { type: string } } }\n");
        var built = m.Build();
        Assert.Empty(built.Diagnostics);
        Assert.Equal(new[] { "Catalogue.Item", "Orders.Item" }, built.Model!.Entities.Select(e => e.RenamedFrom));
    }

    [Theory]
    [InlineData("item")]
    [InlineData("Legacy_Item")]
    [InlineData("Legacy.Item.More")]
    [InlineData("legacy.Item")]
    public void Malformed_registry_hints_remain_schema_errors(string hint)
    {
        using var m = new ApprovalFixture().Edit("Product:\n", $"Product:\n    renamedFrom: {hint}\n");
        m.Error(Codes.BadPattern, hint);
    }
}
