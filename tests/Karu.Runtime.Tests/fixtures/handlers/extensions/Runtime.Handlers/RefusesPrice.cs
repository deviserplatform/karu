using Karu.Extensions.Sdk;

namespace Runtime.Handlers;

/// <summary>Always refuses (the "Handler refuses" scenario).</summary>
[KaruContract("Catalogue.RefusesPrice")]
public sealed class RefusesPrice : CommandHandler
{
    public override HandlerResult Handle(EntityRecord record, EntityRecord input) =>
        HandlerResult.Fail("price", "Price changes need a reason.");
}
