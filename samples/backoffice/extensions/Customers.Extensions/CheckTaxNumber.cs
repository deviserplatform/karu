using Karu.Extensions.Sdk;
using Karu.Generated.Customers;

namespace Customers.Extensions;

/// <summary>VerifyTaxNumber: asks the tax registry port whether the customer's tax number exists and stores the registry's
/// form of it.</summary>
public sealed class CheckTaxNumber : CheckTaxNumberCommandHandler
{
    public override HandlerResult Handle(Customer record, VerifyTaxNumberInput input, HandlerContext context)
    {
        if (string.IsNullOrWhiteSpace(record.TaxNumber)) return HandlerResult.Fail("taxNumber", "Enter a tax number first.");
        TaxNumberCheck? answer;
        try
        {
            var values = context.Port("TaxRegistry").Call("Verify", new Dictionary<string, object?>
            {
                ["taxNumber"] = record.TaxNumber,
                ["country"] = record.Billing.Country,
            });
            answer = new(values.Get<bool>("valid"), values.Get<string?>("taxNumber"));
        }
        catch (PortException)
        {
            return HandlerResult.Fail(null, "The tax registry is not reachable; try again later.");
        }
        return answer.Valid == true
            ? HandlerResult.Ok.Set("taxNumber", answer.TaxNumber)
            : HandlerResult.Fail("taxNumber", "The tax registry does not know this tax number.");
    }
}
