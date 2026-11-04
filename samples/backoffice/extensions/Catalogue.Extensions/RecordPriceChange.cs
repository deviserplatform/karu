using Karu.Extensions.Sdk;
using Karu.Generated.Catalogue;

namespace Catalogue.Extensions;

/// <summary>Records each reprice as a PriceChange of the repriced product, with the new price and the percent.</summary>
public sealed class RecordPriceChange : RecordPriceChangeEventSubscriber
{
    public override SubscriberResult Handle(ProductRepricedEvent e) =>
        SubscriberResult.Ok.Create(PriceChange.EntityName, new Dictionary<string, object?>
        {
            [PriceChange.Fields.Product] = e.SourceId,
            // Partial events must retain the previous non-nullable read failure, not return null writes.
            [PriceChange.Fields.Price] = e.Price ?? e.Record.Get<decimal>(ProductRepricedEvent.Fields.Price),
            [PriceChange.Fields.Percent] = e.Percent ?? e.Record.Get<decimal>(ProductRepricedEvent.Fields.Percent),
        });
}
