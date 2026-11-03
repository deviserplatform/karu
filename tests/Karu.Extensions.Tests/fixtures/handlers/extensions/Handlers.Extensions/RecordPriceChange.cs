using Karu.Extensions.Sdk;

namespace Handlers.Extensions;

/// <summary>Records a price change for the repriced product.</summary>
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
