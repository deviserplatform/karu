using Karu.Extensions.Sdk;

namespace Runtime.Aggregates;

/// <summary>A child rule: a contact labelled XX is refused, on the contact itself (no field).</summary>
[KaruContract("Procurement.ContactLabelNotXX")]
public sealed class ContactLabelNotXX : Rule
{
    public override RuleResult Check(EntityRecord record) => record.Get<string?>("label") == "XX"
        ? RuleResult.Fail(null, "Contacts labelled XX are not served.")
        : RuleResult.Ok;
}

/// <summary>Runs once per root write of the explicit update command: logs the supplier's name in a ChangeLog.</summary>
[KaruContract("Procurement.RecordSupplierChange")]
public sealed class RecordSupplierChange : EventSubscriber
{
    public override SubscriberResult Handle(EventRecord e) =>
        SubscriberResult.Ok.Create("ChangeLog", new Dictionary<string, object?> { ["text"] = e.Get<string>("name") });
}

/// <summary>The D12 child rule: an address in country XX is refused, on the address itself (no field). It also refuses
/// a record that carries its owner, since a child's contracts see the child without it (extension-sdk).</summary>
[KaruContract("Customers.AddressCountryNotXX")]
public sealed class AddressCountryNotXX : Rule
{
    public override RuleResult Check(EntityRecord record)
    {
        if (record.ToJson().TryGetProperty("customer", out _)) return RuleResult.Fail(null, "The address record carried its owner.");
        return record.GetValueObject("address")?.Get<string?>("country") == "XX"
            ? RuleResult.Fail(null, "Addresses in XX are not served.")
            : RuleResult.Ok;
    }
}

/// <summary>"Root rule input": a rule on the root sees the customer's fields and no collection key.</summary>
[KaruContract("Customers.CustomerSeesNoCollections")]
public sealed class CustomerSeesNoCollections : Rule
{
    public override RuleResult Check(EntityRecord record)
    {
        var json = record.ToJson();
        if (json.TryGetProperty("addresses", out _)) return RuleResult.Fail(null, "The customer record carried its addresses.");
        return json.TryGetProperty("billing", out var billing) && billing.ValueKind == System.Text.Json.JsonValueKind.Object
            ? RuleResult.Ok
            : RuleResult.Fail(null, "The customer record carried no billing object.");
    }
}
