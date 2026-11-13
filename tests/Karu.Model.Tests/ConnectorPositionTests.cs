using Karu.Model.Diagnostics;

namespace Karu.Model.Tests;

/// <summary>KARU709 positions in infra/connectors.yaml (add-connector-ports group 4), on the fixture ports-valid.</summary>
public class ConnectorPositionTests
{
    static string Fixture(string name) => Path.Combine(TestPaths.Fixtures, name);

    [Fact]
    public void A_secret_is_found_at_its_value()
    {
        var d = ConnectorPositions.SettingAt(ModelLoader.Load(Fixture("ports-valid")), "Customers.TaxRegistry", "apiKey", Codes.SettingMissing, "m");
        Assert.Equal(new Diagnostic("infra/connectors.yaml", 7, 25, Severity.Error, "KARU709", "m"), d);
    }

    [Fact]
    public void A_setting_is_found_at_its_value()
    {
        var d = ConnectorPositions.SettingAt(ModelLoader.Load(Fixture("ports-valid")), "Customers.TaxRegistry", "baseUrl", Codes.SettingMissing, "m");
        Assert.Equal(new Diagnostic("infra/connectors.yaml", 6, 27, Severity.Error, "KARU709", "m"), d);
    }

    [Theory]
    [InlineData("Customers.TaxRegistry", "nope")]
    [InlineData("Orders.Shipping", "apiKey")]     // bound, no settings
    [InlineData("Customers.Missing", "apiKey")]
    public void A_node_that_is_not_found_gives_the_file_at_1_1(string port, string key)
    {
        var d = ConnectorPositions.SettingAt(ModelLoader.Load(Fixture("ports-valid")), port, key, Codes.SettingMissing, "m");
        Assert.Equal(new Diagnostic("infra/connectors.yaml", 1, 1, Severity.Error, "KARU709", "m"), d);
    }

    [Fact]
    public void Without_the_file_the_position_is_the_file_at_1_1()
    {
        var d = ConnectorPositions.SettingAt(ModelLoader.Load(Fixture("ports-nobinding")), "Customers.TaxRegistry", "apiKey", Codes.SettingMissing, "m");
        Assert.Equal(new Diagnostic("infra/connectors.yaml", 1, 1, Severity.Error, "KARU709", "m"), d);
    }
}
