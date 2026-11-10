using System.Text.Json;
using Karu.Data.Records;
using Karu.Extensions.Sdk;
using Karu.Metamodel;
using ValueRecord = Karu.Data.Records.ValueRecord;

namespace Karu.Data.Sqlite.Tests;

/// <summary>What contracts receive for an aggregate (add-children-and-value-objects D1.2, D9), at the
/// <see cref="RecordCalculations"/> / <see cref="RecordRules"/> level on code-built models: a root rule gets the root's
/// fields and no collections, a child rule gets the child without its owner, a value field arrives as a nested object.</summary>
public sealed class AggregateRuleInputTests
{
    private sealed class Capture : IExtensionInvoker
    {
        public List<(string Contract, JsonElement Input)> Calls { get; } = [];

        public Task<InvocationResult> InvokeAsync(string contract, JsonElement input, CancellationToken ct = default)
        {
            Calls.Add((contract, input.Clone()));
            return Task.FromResult(InvocationResult.ForOutcome(contract, [new RuleError("billing.city", "no")]));
        }
    }

    private static readonly EntityDef Customer = CustomerModel.Customer(withChildren: true);
    private static readonly EntityDef CustomerAddress = CustomerModel.CustomerAddress();

    private static ValueRecord Address(string city) =>
        new([new("line1", "Main 1"), new("line2", null), new("city", city)]);

    [Fact]
    public void A_root_rule_gets_the_root_fields_and_no_collections()
    {
        var capture = new Capture();
        var calculations = new RecordCalculations(capture);
        var proposed = new Dictionary<string, object?>
        {
            ["id"] = 7L, ["number"] = "C-1", ["name"] = "Ada", ["billing"] = Address("Berlin"),
            ["addresses"] = new List<Dictionary<string, object?>> { new() { ["label"] = "Home" }, new() { ["label"] = "Work" } },
        };

        var record = calculations.ForRules(Customer, proposed, new Dictionary<string, object?>());
        var errors = new RecordRules(capture).Check(["Customers.NeedsCity"], record);

        var (contract, input) = Assert.Single(capture.Calls);
        Assert.Equal("Customers.NeedsCity", contract);
        Assert.Equal(["id", "number", "name", "billing"], input.EnumerateObject().Select(p => p.Name));
        Assert.False(input.TryGetProperty("addresses", out _));
        Assert.Equal("""{"line1":"Main 1","line2":null,"city":"Berlin"}""", input.GetProperty("billing").GetRawText());
        var error = Assert.Single(errors);
        Assert.Equal(("billing.city", "rule", "no"), (error.Field, error.Code, error.Message));
    }

    [Fact]
    public void A_child_rule_gets_the_child_record_without_its_owner()
    {
        var capture = new Capture();
        var calculations = new RecordCalculations(capture);
        var proposed = new Dictionary<string, object?>
        {
            ["id"] = null, ["customer"] = new RefValue(7, "Ada"), ["label"] = "Home", ["address"] = Address("Kiel"),
        };

        var record = calculations.ForRules(CustomerAddress, proposed, new Dictionary<string, object?>());
        new RecordRules(capture).Check(["Customers.AddressNeedsCity"], record);

        var (_, input) = Assert.Single(capture.Calls);
        Assert.Equal(["id", "label", "address"], input.EnumerateObject().Select(p => p.Name));
        Assert.False(input.TryGetProperty("customer", out _));
        Assert.Equal("Kiel", input.GetProperty("address").GetProperty("city").GetString());
    }

    [Fact]
    public void A_null_value_field_is_JSON_null_and_reads_as_no_value_object()
    {
        var calculations = new RecordCalculations(new Capture());
        var record = calculations.ForRules(CustomerAddress,
            new Dictionary<string, object?> { ["id"] = 1L, ["label"] = "Home", ["address"] = null }, new Dictionary<string, object?>());
        Assert.True(record.IsNull("address"));
        Assert.Null(record.GetValueObject("address"));
        Assert.Equal(JsonValueKind.Null, record.ToJson().GetProperty("address").ValueKind);
    }
}
