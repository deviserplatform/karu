using Karu.Extensions.Sdk;

namespace Karu.Extensions.Testing.Tests;

/// <summary><see cref="ExtensionTestHost.Filter"/> over the rowfilters fixture of Karu.Extensions.Tests and its extension
/// assembly (add-conditions-audit-row-filter design D7).</summary>
public sealed class RowFilterHelperTests
{
    static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "Karu.slnx"))) return dir.FullName;
        throw new InvalidOperationException($"No Karu.slnx above {AppContext.BaseDirectory}");
    }

    static ExtensionTestHost Host() => ExtensionTestHost.Load(
        Path.Combine(FindRepoRoot(), "tests", "Karu.Extensions.Tests", "fixtures", "rowfilters"),
        typeof(RowFilters.Extensions.ProductsForRole).Assembly);

    [Fact]
    public void Manager_is_unrestricted()
    {
        var outcome = Host().Filter("Catalogue.ProductsForRole", "manager.dev", "Manager", "Sales");
        Assert.True(outcome.IsUnrestricted);
        Assert.Null(outcome.Condition);
    }

    [Fact]
    public void Sales_gets_the_condition_in_the_explicit_form()
    {
        var outcome = Host().Filter("Catalogue.ProductsForRole", "sales.dev", "Sales");
        Assert.False(outcome.IsUnrestricted);
        Assert.Equal("""{"field":"status","op":"ne","value":"Draft"}""", outcome.Condition!.ToJsonString());
        Assert.Equal("ne", (string)outcome.Condition["op"]!);
    }

    [Fact]
    public void No_user_and_no_roles_are_filtered_too()
    {
        Assert.False(Host().Filter("Catalogue.ProductsForRole", null).IsUnrestricted);
    }

    [Fact]
    public void A_throwing_filter_names_its_contract()
    {
        var e = Assert.Throws<ExtensionTestException>(() => Host().Filter("Catalogue.BrokenFilter", "sales.dev", "Sales"));
        Assert.Equal("Contract 'Catalogue.BrokenFilter' failed: filter boom", e.Message);
    }

    [Fact]
    public void Wrong_kind_and_unknown_contracts_are_refused_with_a_hint()
    {
        var host = Host();
        Assert.Equal("Contract 'Catalogue.TitleIsSet' is a rule; use Check, not Filter.",
            Assert.Throws<ExtensionTestException>(() => host.Filter("Catalogue.TitleIsSet", null)).Message);
        Assert.Contains("The model declares no contract 'Catalogue.ProductsForRol'. Did you mean 'Catalogue.ProductsForRole'?",
            Assert.Throws<ExtensionTestException>(() => host.Filter("Catalogue.ProductsForRol", null)).Message);
        Assert.Throws<ArgumentNullException>(() => host.Filter("Catalogue.ProductsForRole", null, null!));
    }

    [Fact]
    public void The_other_helpers_refuse_a_row_filter()
    {
        var host = Host();
        var product = host.Record("Catalogue.Product", new() { ["title"] = "x" });
        var e = Assert.Throws<ExtensionTestException>(() => host.Check("Catalogue.ProductsForRole", product));
        Assert.Equal("Contract 'Catalogue.ProductsForRole' is a row filter; use Filter, not Check.", e.Message);
    }
}
