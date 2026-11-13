using Karu.Model.Diagnostics;

namespace Karu.Model.Tests;

/// <summary>Bindings: KARU708 and the setting-key casing KARU305 (add-connector-ports design D4, specs connector-ports
/// and connector-settings).</summary>
public class ConnectorBindingRuleTests
{
    const string B = PortFixtures.Binding;

    [Fact]
    public void Binding_of_an_unknown_port_is_reported_at_the_key() =>
        Assert.Equal("No port 'Customers.TaxRegistri' is declared (did you mean 'Customers.TaxRegistry'?).",
            PortFixtures.Only("ports-binding-unknown-port", Codes.ConnectorBinding, B, 8, 3));

    [Fact]
    public void Unqualified_binding_key_suggests_the_qualified_port() =>
        Assert.Equal("Binding keys are qualified port names, written Feature.Port (did you mean 'Customers.TaxRegistry'?).",
            PortFixtures.Only("ports-binding-unqualified", Codes.ConnectorBinding, B, 8, 3));

    [Fact]
    public void Unknown_port_without_a_close_name_lists_the_declared_ports()
    {
        var all = PortFixtures.Errors("ports-combined-invalid");
        Assert.Equal("No port 'Foo.Bar' is declared; declared ports: Customers.Customer, Customers.TaxRegistry, Orders.Shipping.",
            PortFixtures.Single(all, Codes.ConnectorBinding, B, 8, 3));
    }

    [Fact]
    public void Used_port_without_a_file_is_reported_at_the_uses_item() =>
        Assert.Equal("Customers.TaxRegistry is used by Customers.CheckTaxNumber but not bound in infra/connectors.yaml; add bindings: { Customers.TaxRegistry: { adapter: <class> } }.",
            PortFixtures.Only("ports-nobinding", Codes.ConnectorBinding, PortFixtures.Customers, 27, 67));

    [Fact]
    public void Used_port_without_that_key_is_reported_at_every_uses_item()
    {
        var all = PortFixtures.Errors("ports-binding-missing-key");
        Assert.Equal("Customers.TaxRegistry is used by Customers.CheckTaxNumber but not bound in infra/connectors.yaml; add bindings: { Customers.TaxRegistry: { adapter: <class> } }.",
            PortFixtures.Single(all, Codes.ConnectorBinding, PortFixtures.Customers, 27, 67));
        Assert.Equal("Customers.TaxRegistry is used by Orders.ShipOrder but not bound in infra/connectors.yaml; add bindings: { Customers.TaxRegistry: { adapter: <class> } }.",
            PortFixtures.Single(all, Codes.ConnectorBinding, PortFixtures.Orders, 15, 69));
        Assert.Equal(2, all.Count);
    }

    [Fact]
    public void Unused_port_without_a_binding_is_fine() =>
        Assert.Empty(ModelLoader.Load(Path.Combine(TestPaths.Fixtures, "ports-unused-unbound")).Diagnostics);

    [Fact]
    public void Timeouts_outside_one_to_thirty_seconds_or_not_durations_are_reported_at_the_value()
    {
        var all = PortFixtures.Errors("ports-timeout-invalid");
        const string tail = " is not a port timeout: write an ISO 8601 duration from PT1S to PT30S; a port call holds the command's transaction.";
        Assert.Equal("'PT2M'" + tail, PortFixtures.Single(all, Codes.ConnectorBinding, B, 4, 14));
        Assert.Equal("'PT0.5S'" + tail, PortFixtures.Single(all, Codes.ConnectorBinding, B, 10, 14));
        Assert.Equal("'soon'" + tail, PortFixtures.Single(all, Codes.ConnectorBinding, B, 13, 14));
        Assert.Equal(3, all.Count);   // PT1S and PT30S (and PT2.5S in ports-valid) are inside the range
    }

    [Fact]
    public void PascalCase_setting_key_is_KARU305() =>
        Assert.Equal("setting keys are camelCase, e.g. baseUrl; 'BaseUrl' is not",
            PortFixtures.Only("ports-setting-key", Codes.NameCasing, B, 6, 7));

    [Fact]
    public void Binding_file_with_schema_errors_adds_no_binding_diagnostics()
    {
        var dir = Path.Combine(Path.GetTempPath(), "karu-g3-" + Guid.NewGuid().ToString("N"));
        try
        {
            var from = Path.Combine(TestPaths.Fixtures, "ports-valid");
            foreach (var file in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
            {
                var to = Path.Combine(dir, Path.GetRelativePath(from, file));
                Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                File.Copy(file, to);
            }
            File.WriteAllText(Path.Combine(dir, B), "bindings:\n  Customers.TaxRegistry: { timeout: PT2M }\n");
            var errors = ModelLoader.Load(dir).Diagnostics.Where(d => d.Severity == Severity.Error).ToList();
            Assert.NotEmpty(errors);
            Assert.DoesNotContain(errors, d => d.Code == Codes.ConnectorBinding);
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }
}
