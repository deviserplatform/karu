using Karu.Extensions.Sdk;

namespace Catalogue.Extensions;

/// <summary>Records each reprice as a PriceChange of the repriced product, with the new price and the percent.</summary>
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
