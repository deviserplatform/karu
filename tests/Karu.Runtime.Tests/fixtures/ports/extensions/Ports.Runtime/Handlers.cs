using Karu.Extensions.Sdk;

namespace Ports.Runtime;

static class Registry
{
    public static HandlerResult Check(EntityRecord record, HandlerContext context)
    {
        var answer = context.Port("TaxRegistry").Call("Verify",
            new Dictionary<string, object?> { ["taxNumber"] = record.Get<string?>("taxNumber"), ["country"] = "DE" });
        return answer.Get<bool>("valid")
            ? HandlerResult.Ok.Set("taxNumber", answer.Get<string?>("taxNumber"))
            : HandlerResult.Fail("taxNumber", "The tax number is not valid.");
    }
}

/// <summary>Calls the port and lets a failure go (502).</summary>
[KaruContract("Customers.CheckTaxNumber")]
public sealed class CheckTaxNumber : CommandHandler
{
    public override HandlerResult Handle(EntityRecord record, EntityRecord input, HandlerContext context) => Registry.Check(record, context);
}

/// <summary>Catches the port failure and refuses.</summary>
[KaruContract("Customers.CheckTaxNumberSafely")]
public sealed class CheckTaxNumberSafely : CommandHandler
{
    public override HandlerResult Handle(EntityRecord record, EntityRecord input, HandlerContext context)
    {
        try { return Registry.Check(record, context); }
        catch (PortException) { return HandlerResult.Fail(null, "The tax registry is not reachable; try again later."); }
    }
}

/// <summary>Asks for a port its contract does not list (500 extensionFailed).</summary>
[KaruContract("Customers.CheckWrongPort")]
public sealed class CheckWrongPort : CommandHandler
{
    public override HandlerResult Handle(EntityRecord record, EntityRecord input, HandlerContext context)
    {
        context.Port("PaymentGateway");
        return HandlerResult.Ok;
    }
}

[KaruContract("Customers.CheckLead")]
public sealed class CheckLead : CommandHandler
{
    public override HandlerResult Handle(EntityRecord record, EntityRecord input, HandlerContext context) => Registry.Check(record, context);
}

/// <summary>The completion command of the approval: calls the port.</summary>
[KaruContract("Customers.ConfirmOnboarding")]
public sealed class ConfirmOnboarding : CommandHandler
{
    public override HandlerResult Handle(EntityRecord record, EntityRecord input, HandlerContext context) => Registry.Check(record, context);
}

/// <summary>Runs a command whose handler calls the port, from an event subscriber (refused, ADR-0028).</summary>
[KaruContract("Customers.RunLeadCheck")]
public sealed class RunLeadCheck : EventSubscriber
{
    public override SubscriberResult Handle(EventRecord e) => SubscriberResult.Ok.Run("VerifyLead", e.SourceId);
}
