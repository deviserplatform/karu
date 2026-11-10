using Karu.Generated.Customers;

namespace Values.Extensions;

/// <summary>Reads the nested billing value through the generated typed record.</summary>
public sealed class BillingLabel : BillingLabelCalculation
{
    public override string? Calculate(Customer input) => input.Billing.City + ", " + input.Billing.Country;
}
