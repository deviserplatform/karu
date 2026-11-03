using Karu.Extensions.Sdk;

namespace Handlers.Extensions;

// Deliberate failures and refusals of subscribers (design D6).

/// <summary>Creates a record of another feature.</summary>
[KaruContract("Catalogue.CreatesOrder")]
public sealed class CreatesOrder : EventSubscriber
{
    public override SubscriberResult Handle(EventRecord e) =>
        SubscriberResult.Ok.Create("Orders.Order", new Dictionary<string, object?> { ["product"] = e.SourceId });
}

/// <summary>Creates a PriceChange with a field it does not have.</summary>
[KaruContract("Catalogue.CreatesWithPrise")]
public sealed class CreatesWithPrise : EventSubscriber
{
    public override SubscriberResult Handle(EventRecord e) =>
        SubscriberResult.Ok.Create("PriceChange", new Dictionary<string, object?> { ["product"] = e.SourceId, ["prise"] = 1m });
}

/// <summary>Runs an explicit standard command, which is not a custom command.</summary>
[KaruContract("Catalogue.RunsUpdateBrand")]
public sealed class RunsUpdateBrand : EventSubscriber
{
    public override SubscriberResult Handle(EventRecord e) => SubscriberResult.Ok.Run("UpdateBrand", 1);
}

/// <summary>Refuses.</summary>
[KaruContract("Catalogue.RefusesPriceChange")]
public sealed class RefusesPriceChange : EventSubscriber
{
    public override SubscriberResult Handle(EventRecord e) => SubscriberResult.Fail("Prices are frozen.");
}
