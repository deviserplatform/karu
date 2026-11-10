using Karu.Extensions.Sdk;
using Karu.Generated.Customers;

namespace Runtime.ValueExtensions;

/// <summary>Refuses a billing country XX, at the part (billing.country).</summary>
public sealed class NoShippingToXx : NoShippingToXxRule
{
    public override RuleResult Check(Customer input) =>
        input.Billing.Country == "XX"
            ? RuleResult.Fail(Customer.Fields.Billing + "." + AddressValue.Fields.Country, "We do not ship to XX.")
            : RuleResult.Ok;
}
