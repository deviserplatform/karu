using Karu.Extensions.Sdk;
using Karu.Extensions.Testing;

namespace Catalogue.Extensions.Tests;

/// <summary>Unit tests of the catalogue extensions, through the Karu test helpers (no database, no runtime).</summary>
public class CatalogueExtensionTests
{
    static readonly ExtensionTestHost Host = ExtensionTestHost.Load(FindModelFolder(), typeof(IsPremium).Assembly);

    /// <summary>samples/backoffice, found by walking up from the test output to Karu.slnx.</summary>
    static string FindModelFolder()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "Karu.slnx"))) return Path.Combine(dir.FullName, "samples", "backoffice");
        throw new InvalidOperationException($"No Karu.slnx above {AppContext.BaseDirectory}");
    }

    static EntityRecord Product(decimal price, int warrantyMonths) =>
        Host.Record("Catalogue.Product", new() { ["price"] = price, ["warrantyMonths"] = warrantyMonths });

    [Fact]
    public void Price_of_1000_is_premium()
    {
        Assert.True(Host.Calculate<bool>("Catalogue.IsPremium", Product(1000.00m, 0)));
    }

    [Fact]
    public void Price_of_999_99_is_not_premium()
    {
        Assert.False(Host.Calculate<bool>("Catalogue.IsPremium", Product(999.99m, 0)));
    }

    [Fact]
    public void Premium_product_with_6_warranty_months_fails_on_warrantyMonths()
    {
        var outcome = Host.Check("Catalogue.PremiumNeedsWarranty", Product(1500.00m, 6));
        Assert.False(outcome.Valid);
        var error = Assert.Single(outcome.Errors);
        Assert.Equal("warrantyMonths", error.Field);
        Assert.Equal("Premium products need at least 12 warranty months.", error.Message);
    }

    [Fact]
    public void Price_of_1000_with_11_warranty_months_fails()
    {
        Assert.False(Host.Check("Catalogue.PremiumNeedsWarranty", Product(1000.00m, 11)).Valid);
    }

    [Fact]
    public void Price_of_1000_with_12_warranty_months_passes()
    {
        var outcome = Host.Check("Catalogue.PremiumNeedsWarranty", Product(1000.00m, 12));
        Assert.True(outcome.Valid);
        Assert.Empty(outcome.Errors);
    }

    [Fact]
    public void Price_of_999_99_needs_no_warranty()
    {
        Assert.True(Host.Check("Catalogue.PremiumNeedsWarranty", Product(999.99m, 0)).Valid);
    }

    [Fact]
    public void Rule_ignores_a_stale_premium_value()
    {
        // A row saved before 0002 has premium NULL (or a stale value): the rule decides from the price.
        var record = Host.Record("Catalogue.Product", new() { ["price"] = 1299.00m, ["warrantyMonths"] = 6, ["premium"] = null });
        Assert.False(Host.Check("Catalogue.PremiumNeedsWarranty", record).Valid);
    }

    static HandlerOutcome Reprice(decimal price, decimal percent) =>
        Host.Handle("Catalogue.RepriceProduct",
            Host.Record("Catalogue.Product", new() { ["price"] = price }),
            Host.Input("Catalogue.RepriceProduct", new() { ["percent"] = percent }));

    // extension-sdk "Unit test of a handler"
    [Fact]
    public void Reprice_of_200_by_minus_12_5_percent_gives_175()
    {
        var outcome = Reprice(200.00m, -12.5m);
        Assert.True(outcome.Valid);
        Assert.Empty(outcome.Errors);
        var change = Assert.Single(outcome.Changes);
        Assert.Equal("price", change.Key);
        Assert.Equal(175.00m, change.Value);
    }

    [Fact]
    public void Reprice_rounds_a_midpoint_away_from_zero()
    {
        // 0.15 * 1.1 = 0.165 and 0.05 * 0.9 = 0.045 are midpoints: away from zero gives 0.17 and 0.05, where banker's
        // rounding (to even) would give 0.16 and 0.04.
        Assert.Equal(0.17m, Assert.Single(Reprice(0.15m, 10m).Changes).Value);
        Assert.Equal(0.05m, Assert.Single(Reprice(0.05m, -10m).Changes).Value);
        Assert.Equal(1137.49m, Assert.Single(Reprice(1299.99m, -12.5m).Changes).Value);
    }

    [Theory]
    [InlineData("price", false)]
    [InlineData("price", true)]
    [InlineData("percent", false)]
    [InlineData("percent", true)]
    public void Repriced_event_with_a_missing_amount_retains_the_existing_failure(string field, bool explicitNull)
    {
        var values = new Dictionary<string, object?> { ["price"] = 110.00m, ["percent"] = 10m };
        if (explicitNull) values[field] = null;
        else values.Remove(field);
        var e = Host.Event("Catalogue.ProductRepriced", sourceId: 7, values);

        var error = Assert.Throws<ExtensionTestException>(() => Host.Dispatch("Catalogue.RecordPriceChange", e));
        Assert.Equal($"Contract 'Catalogue.RecordPriceChange' failed: Catalogue.ProductRepriced.{field} is null; read it as Decimal? instead.", error.Message);
    }

    // approvals "Reject without publication": the onRejected handler accepts the reason and changes nothing.
    [Theory]
    [InlineData("Not ready")]
    [InlineData("")]
    [InlineData(null)]
    public void Rejection_changes_nothing_on_the_draft_product(string? reason)
    {
        var outcome = Host.Handle("Catalogue.RejectPublication",
            Host.Record("Catalogue.Product", new() { ["status"] = "Draft", ["price"] = 10.00m }),
            Host.Input("Catalogue.RejectPublication", new() { ["reason"] = reason }));
        Assert.True(outcome.Valid);
        Assert.Empty(outcome.Errors);
        Assert.Empty(outcome.Changes);
    }

    // extension-sdk "Unit test of a subscriber"
    [Fact]
    public void Repriced_event_creates_one_price_change_for_the_source_product()
    {
        var e = Host.Event("Catalogue.ProductRepriced", sourceId: 7,
            new() { ["sku"] = "TV-55", ["price"] = 110.00m, ["percent"] = 10m });
        var outcome = Host.Dispatch("Catalogue.RecordPriceChange", e);
        Assert.True(outcome.Valid);
        Assert.Null(outcome.Refusal);
        var write = Assert.IsType<CreateWrite>(Assert.Single(outcome.Writes));
        Assert.Equal("Catalogue.PriceChange", write.Entity);
        Assert.Equal(3, write.Values.Count);
        Assert.Equal(7L, write.Values["product"]);
        Assert.Equal(110.00m, write.Values["price"]);
        Assert.Equal(10m, write.Values["percent"]);
    }

    // row-filters "Manager sees everything"
    [Fact]
    public void Manager_sees_everything()
    {
        var outcome = Host.Filter("Catalogue.ProductsForRole", "manager.dev", "Manager");
        Assert.True(outcome.IsUnrestricted);
        Assert.Null(outcome.Condition);
    }

    // row-filters "Sales sees no drafts"
    [Theory]
    [InlineData("sales.dev", "Sales")]
    [InlineData("warehouse.dev", "Warehouse")]
    [InlineData("support.dev", "Support")]
    public void Everyone_else_sees_no_draft_products(string user, string role)
    {
        var outcome = Host.Filter("Catalogue.ProductsForRole", user, role);
        Assert.False(outcome.IsUnrestricted);
        Assert.Equal("""{"field":"status","op":"ne","value":"Draft"}""", outcome.Condition!.ToJsonString());
    }

    [Fact]
    public void A_caller_without_roles_sees_no_draft_products()
    {
        Assert.False(Host.Filter("Catalogue.ProductsForRole", null).IsUnrestricted);
    }
}
