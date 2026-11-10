using Karu.Extensions.Sdk;

namespace Karu.Extensions.Testing.Tests;

/// <summary>Value fields through the test helpers over the <c>values</c> fixture (add-children-and-value-objects
/// group 8): nested dictionaries in, the typed rule, calculation, handler and subscriber, and nested values out.</summary>
public class ValueObjectHelperTests
{
    static readonly string Model = Path.Combine(FindRepoRoot(), "tests", "Karu.Extensions.Tests", "fixtures", "values");

    static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "Karu.slnx"))) return dir.FullName;
        throw new InvalidOperationException($"No Karu.slnx above {AppContext.BaseDirectory}");
    }

    static ExtensionTestHost Host() => ExtensionTestHost.Load(Model, typeof(Values.Extensions.NoShippingToXx).Assembly);

    static Dictionary<string, object?> Address(string country = "DE", string city = "Berlin") =>
        new() { ["line1"] = "Main 1", ["city"] = city, ["country"] = country };

    [Fact]
    public void Rule_reads_the_billing_country_through_the_helper()
    {
        var host = Host();
        var refused = host.Check("Customers.NoShippingToXx", host.Record("Customers.Customer", new() { ["billing"] = Address("XX") }));
        Assert.False(refused.Valid);
        var error = Assert.Single(refused.Errors);
        Assert.Equal(("billing.country", "We do not ship to XX."), (error.Field, error.Message));
        Assert.True(host.Check("Customers.NoShippingToXx", host.Record("Customers.Customer", new() { ["billing"] = Address() })).Valid);
    }

    [Fact]
    public void Record_holds_the_value_as_a_nested_object_and_null_when_absent()
    {
        var host = Host();
        var customer = host.Record("Customers.Customer", new() { ["number"] = "C-1", ["billing"] = Address() });
        var billing = customer.GetValueObject("billing")!;
        Assert.Equal("Berlin", billing.Get<string>("city"));
        Assert.Equal("""{"id":null,"number":"C-1","name":null,"billing":{"line1":"Main 1","city":"Berlin","country":"DE"},"label":null}""", customer.ToJson().GetRawText());
        Assert.Null(host.Record("Customers.MoveLog", new()).GetValueObject("place"));
    }

    [Fact]
    public void Record_with_a_misspelt_part_gets_the_did_you_mean_message_naming_the_value_object()
    {
        var host = Host();
        var e = Assert.Throws<UnknownFieldException>(() => host.Record("Customers.Customer", new() { ["billing"] = new Dictionary<string, object?> { ["cty"] = "Berlin" } }));
        Assert.Equal("Value object 'Customers.Address' has no field 'cty'. Did you mean 'city'? Known fields: line1, city, country.", e.Message);
        var town = Assert.Throws<UnknownFieldException>(() => host.Record("Customers.Customer", new() { ["billing"] = new Dictionary<string, object?> { ["town"] = "Berlin" } }));
        Assert.DoesNotContain("Did you mean", town.Message);
        Assert.Throws<FieldTypeException>(() => host.Record("Customers.Customer", new() { ["billing"] = "Berlin" }));
    }

    [Fact]
    public void Calculation_reads_the_nested_value()
    {
        var host = Host();
        Assert.Equal("Berlin, DE", host.Calculate<string>("Customers.BillingLabel", host.Record("Customers.Customer", new() { ["billing"] = Address() })));
    }

    [Fact]
    public void Handler_change_to_the_value_field_is_the_whole_nested_object()
    {
        var host = Host();
        var customer = host.Record("Customers.Customer", new() { ["billing"] = Address() });
        var input = host.Input("Customers.MoveCustomer", new() { ["city"] = "Kiel" });
        var outcome = host.Handle("Customers.MoveCustomer", customer, input);
        Assert.True(outcome.Valid);
        var change = Assert.Single(outcome.Changes);
        Assert.Equal("billing", change.Key);
        var billing = Assert.IsType<ValueRecord>(change.Value);
        Assert.Equal(("Main 1", "Kiel", "DE"), (billing.Get<string>("line1"), billing.Get<string>("city"), billing.Get<string>("country")));
    }

    [Fact]
    public void Handler_without_a_city_changes_billing_with_a_null_city_part()
    {
        var host = Host();
        var customer = host.Record("Customers.Customer", new() { ["billing"] = Address() });
        var outcome = host.Handle("Customers.MoveCustomer", customer, host.Input("Customers.MoveCustomer", new()));
        Assert.True(Assert.IsType<ValueRecord>(Assert.Single(outcome.Changes).Value).IsNull("city"));
    }

    [Fact]
    public void Subscriber_create_carries_a_nested_value()
    {
        var host = Host();
        var e = host.Event("Customers.CustomerMoved", sourceId: 7, new() { ["number"] = "C-1", ["city"] = "Kiel" }, sourceEntity: "Customers.Customer");
        var outcome = host.Dispatch("Customers.LogMove", e);
        var create = Assert.IsType<CreateWrite>(Assert.Single(outcome.Writes));
        Assert.Equal("Customers.MoveLog", create.Entity);
        Assert.Equal(7L, create.Values["customer"]);
        var place = Assert.IsType<ValueRecord>(create.Values["place"]);
        Assert.Equal("Kiel", place.Get<string>("city"));
        Assert.True(place.IsNull("line1"));
    }

    [Fact]
    public void A_model_with_value_fields_loads_with_its_value_objects()
    {
        var host = Host();
        Assert.Equal(["Customers.Customer", "Customers.MoveLog"], host.Model.Entities.Select(x => x.QualifiedName));
        Assert.NotNull(host.Model.FindValueObject("Customers.Address"));
    }
}
