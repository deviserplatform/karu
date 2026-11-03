using Karu.Extensions.Sdk;

namespace Runtime.Events;

/// <summary>The sample's subscriber: a PriceChange for the repriced product with the event's price and percent.</summary>
[KaruContract("Catalogue.RecordPriceChange")]
public sealed class RecordPriceChange : EventSubscriber
{
    public override SubscriberResult Handle(EventRecord e) =>
        SubscriberResult.Ok.Create("PriceChange", new Dictionary<string, object?>
        {
            ["product"] = e.SourceId,
            ["price"] = e.Get<decimal>("price"),
            ["percent"] = e.Get<decimal>("percent"),
        });
}
