using Karu.Extensions.Sdk;
using Karu.Extensions.Testing;

namespace Customers.Extensions.Tests;

/// <summary>Unit tests of the customers extensions: the handler with a fake port and the fake adapter, through the Karu
/// test helpers (no database, no runtime, no network).</summary>
public class CustomersExtensionTests
{
    const string Port = "Customers.TaxRegistry";
    static readonly ExtensionTestHost Host = ExtensionTestHost.Load(FindModelFolder(), typeof(CheckTaxNumber).Assembly);

    /// <summary>samples/backoffice, found by walking up from the test output to Karu.slnx.</summary>
    static string FindModelFolder()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "Karu.slnx"))) return Path.Combine(dir.FullName, "samples", "backoffice");
        throw new InvalidOperationException($"No Karu.slnx above {AppContext.BaseDirectory}");
    }

    static EntityRecord Customer(string? taxNumber, string country = "DE") =>
        Host.Record("Customers.Customer", new()
        {
            ["name"] = "Acme",
            ["segment"] = "Business",
            ["taxNumber"] = taxNumber,
            ["billing"] = new Dictionary<string, object?> { ["line1"] = "Main 1", ["city"] = "Berlin", ["postalCode"] = "10115", ["country"] = country },
        });

    static HandlerOutcome Verify(string? taxNumber, IPortClient registry) =>
        Host.Handle("Customers.VerifyTaxNumber", Customer(taxNumber), Host.Input("Customers.VerifyTaxNumber", new()),
            new Dictionary<string, IPortClient> { [Port] = registry });

    [Fact]
    public void Handler_stores_the_registrys_form_of_the_number()
    {
        var registry = Host.Fake(Port).On("Verify", _ => new() { ["valid"] = true, ["taxNumber"] = "DE123456789" });
        var outcome = Verify("de 123 456 789", registry);

        Assert.True(outcome.Valid);
        var change = Assert.Single(outcome.Changes);
        Assert.Equal("taxNumber", change.Key);
        Assert.Equal("DE123456789", change.Value);
        var call = Assert.Single(registry.Calls);
        Assert.Equal("Verify", call.Operation);
        Assert.Equal("de 123 456 789", call.Input.Get<string>("taxNumber"));
        Assert.Equal("DE", call.Input.Get<string>("country"));
    }

    [Fact]
    public void Handler_without_a_tax_number_asks_for_one_and_does_not_call_the_registry()
    {
        var registry = Host.Fake(Port).On("Verify", _ => new() { ["valid"] = true, ["taxNumber"] = "X" });
        foreach (var number in new string?[] { null, "", "   " })
        {
            var outcome = Verify(number, registry);
            Assert.False(outcome.Valid);
            var error = Assert.Single(outcome.Errors);
            Assert.Equal("taxNumber", error.Field);
            Assert.Equal("Enter a tax number first.", error.Message);
        }
        Assert.Empty(registry.Calls);
    }

    [Fact]
    public void Handler_refuses_a_number_the_registry_does_not_know()
    {
        var registry = Host.Fake(Port).On("Verify", _ => new() { ["valid"] = false, ["taxNumber"] = null });
        var outcome = Verify("XX1", registry);

        Assert.False(outcome.Valid);
        Assert.Empty(outcome.Changes);
        var error = Assert.Single(outcome.Errors);
        Assert.Equal("taxNumber", error.Field);
        Assert.Equal("The tax registry does not know this tax number.", error.Message);
    }

    [Theory]
    [InlineData(PortFailureKind.TimedOut)]
    [InlineData(PortFailureKind.AdapterFailed)]
    public void Handler_refuses_when_the_registry_is_not_reachable(PortFailureKind kind)
    {
        var registry = Host.Fake(Port).Fails("Verify", kind);
        var outcome = Verify("DE123456789", registry);

        Assert.False(outcome.Valid);
        var error = Assert.Single(outcome.Errors);
        Assert.Null(error.Field);
        Assert.Equal("The tax registry is not reachable; try again later.", error.Message);
    }

    [Fact]
    public void Handler_runs_with_the_fake_adapter_through_the_gateway()
    {
        using var registry = Host.Adapter(Port, new FakeTaxRegistry());
        var outcome = Verify("de 123 456 789", registry);

        Assert.True(outcome.Valid);
        Assert.Equal("DE123456789", Assert.Single(outcome.Changes).Value);
    }

    [Fact]
    public async Task Fake_adapter_answers_valid_and_the_normalised_number()
    {
        var answer = await new FakeTaxRegistry().Verify(new TaxNumberQuery("de 123 456 789", "DE"), null!);
        Assert.Equal(new TaxNumberCheck(true, "DE123456789"), answer);
    }

    [Theory]
    [InlineData("de.123-456 789", "DE", true, "DE123456789")]
    [InlineData("DE123456789", "de", true, "DE123456789")]
    [InlineData("XX1", "DE", false, null)]
    [InlineData("DE12", "DE", false, null)]
    [InlineData("FR123456789", "DE", false, null)]
    [InlineData("DE1234567890123", "DE", false, null)]
    [InlineData("", "DE", false, null)]
    [InlineData(null, null, false, null)]
    public async Task Fake_adapter_validity_rule(string? number, string? country, bool valid, string? normalised)
    {
        var answer = await new FakeTaxRegistry().Verify(new TaxNumberQuery(number, country), null!);
        Assert.Equal(new TaxNumberCheck(valid, normalised), answer);
    }

    [Fact]
    public void Fake_adapter_matches_the_port_and_needs_no_setting()
    {
        using var registry = Host.Adapter(Port, new FakeTaxRegistry());
        var answer = registry.Call("Verify", new Dictionary<string, object?> { ["taxNumber"] = "XX1", ["country"] = "DE" });
        Assert.False(answer.Get<bool>("valid"));
        Assert.True(answer.IsNull("taxNumber"));
    }
}
