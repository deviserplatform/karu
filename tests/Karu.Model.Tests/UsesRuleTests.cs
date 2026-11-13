using Karu.Model.Diagnostics;

namespace Karu.Model.Tests;

/// <summary>The <c>uses</c> list: KARU930 (add-connector-ports design D4, spec connector-ports).</summary>
public class UsesRuleTests
{
    const string C = PortFixtures.Customers;

    [Fact]
    public void Port_of_another_feature_must_be_qualified() =>
        Assert.Equal("No port 'Orders.TaxRegistry' exists; did you mean 'Customers.TaxRegistry'? A port of another feature is written Feature.Port.",
            PortFixtures.Only("ports-uses-other-feature", Codes.UsesTarget, PortFixtures.Orders, 15, 69));

    [Fact]
    public void Port_listed_twice_is_reported_at_the_second_item() =>
        Assert.Equal("Customers.TaxRegistry is listed twice.", PortFixtures.Only("ports-uses-twice", Codes.UsesTarget, C, 27, 80));

    [Fact]
    public void Misspelt_own_port_suggests_the_unqualified_name() =>
        Assert.Equal("No port 'Customers.TaxRegistri' exists (did you mean 'TaxRegistry'?).",
            PortFixtures.Only("ports-uses-misspelt", Codes.UsesTarget, C, 27, 67));

    [Fact]
    public void Event_handler_with_uses_names_ADR_0028_and_is_reported_at_uses() =>
        Assert.Equal("Event handlers run inside the command's transaction and make no outside calls (ADR-0028); send outside effects through a notification, or a command whose handler uses the port.",
            PortFixtures.Only("ports-uses-event-handler", Codes.UsesTarget, C, 27, 58));

    [Fact]
    public void Calculation_with_uses_says_only_command_handlers_use_ports() =>
        Assert.Equal("Only command handlers use ports; a calculation does not.",
            PortFixtures.Only("ports-uses-calculation", Codes.UsesTarget, C, 28, 64));

    [Fact]
    public void Uses_resolve_across_features_in_the_valid_fixture() =>
        Assert.Empty(ModelLoader.Load(Path.Combine(TestPaths.Fixtures, "ports-valid")).Diagnostics);
}
