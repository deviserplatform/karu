using Karu.Extensions.Sdk;

namespace Ports.Extensions;

/// <summary>Normalizes the customer's tax number ("de 123 456 789" is DE123456789, country DE), asks the registry and
/// stores the registry's spelling; an unknown number is an error on the field.</summary>
[KaruContract("Customers.CheckTaxNumber")]
public sealed class CheckTaxNumber : CommandHandler
{
    public override HandlerResult Handle(EntityRecord record, EntityRecord input, HandlerContext context)
    {
        var number = new string((record.Get<string?>("taxNumber") ?? "").Where(c => !char.IsWhiteSpace(c)).ToArray()).ToUpperInvariant();
        if (number.Length < 2) return HandlerResult.Fail("taxNumber", "A tax number is required.");
        var answer = context.Port("TaxRegistry").Call("Verify", new Dictionary<string, object?> { ["taxNumber"] = number, ["country"] = number[..2] });
        if (!answer.Get<bool>("valid")) return HandlerResult.Fail("taxNumber", "The registry does not know this tax number.");
        return HandlerResult.Ok.Set("taxNumber", answer.Get<string>("taxNumber"));
    }
}

/// <summary>Like <see cref="CheckTaxNumber"/>, but a failing registry is a field error instead of a failed request.</summary>
[KaruContract("Customers.TryCheckTaxNumber")]
public sealed class TryCheckTaxNumber : CommandHandler
{
    public override HandlerResult Handle(EntityRecord record, EntityRecord input, HandlerContext context)
    {
        try
        {
            var answer = context.Port("Customers.TaxRegistry").Call("Verify",
                new Dictionary<string, object?> { ["taxNumber"] = record.Get<string?>("taxNumber"), ["country"] = "DE" });
            return HandlerResult.Ok.Set("taxVerified", answer.Get<bool>("valid"));
        }
        catch (PortException e)
        {
            return HandlerResult.Fail("taxNumber", e.Kind == PortFailureKind.TimedOut ? "The registry is slow; try again later." : "The registry is unavailable.");
        }
    }
}

/// <summary>A handler without ports, the two-argument form.</summary>
[KaruContract("Customers.NoPorts")]
public sealed class NoPorts : CommandHandler
{
    public override HandlerResult Handle(EntityRecord record, EntityRecord input) => HandlerResult.Ok.Set("taxVerified", false);
}
