using Karu.Extensions.Sdk;
using Karu.Generated.Customers;

namespace Runtime.ValueExtensions;

/// <summary>Sets the whole billing value from the command input; a move without a city leaves the city part null.</summary>
public sealed class MoveBilling : MoveBillingCommandHandler
{
    public override HandlerResult Handle(Customer record, MoveCustomerInput input) => Move(record, input.Line1, input.City, input.Country);

    public override HandlerResult Handle(Customer record, MoveCustomerBadlyInput input) => Move(record, input.Line1, input.City, input.Country);

    static HandlerResult Move(Customer record, string? line1, string? city, string? country) =>
        HandlerResult.Ok.Set(Customer.Fields.Billing,
            new AddressValue(line1 ?? record.Billing.Line1, city, country ?? record.Billing.Country).ToParts());
}
