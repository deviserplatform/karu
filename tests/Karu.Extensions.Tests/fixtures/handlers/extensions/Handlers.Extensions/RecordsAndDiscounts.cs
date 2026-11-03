using Karu.Extensions.Sdk;

namespace Handlers.Extensions;

/// <summary>Two writes in order, one name qualified and one not, the reference given as a RecordRef.</summary>
[KaruContract("Catalogue.RecordsAndDiscounts")]
public sealed class RecordsAndDiscounts : EventSubscriber
{
    public override SubscriberResult Handle(EventRecord e) =>
        SubscriberResult.Ok
            .Create("Catalogue.PriceChange", new Dictionary<string, object?>
            {
                ["product"] = new RecordRef(e.SourceId, e.Get<string>("sku")),
                ["percent"] = e.Get<decimal>("percent"),
                ["price"] = e.Get<decimal>("price"),
            })
            .Run("DiscountProduct", e.SourceId, new Dictionary<string, object?> { ["percent"] = 5, ["reason"] = "follow-up" });
}
