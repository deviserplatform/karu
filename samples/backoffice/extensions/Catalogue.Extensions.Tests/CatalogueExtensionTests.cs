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

    static Karu.Extensions.Sdk.EntityRecord Product(decimal price, int warrantyMonths) =>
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
}
