using Karu.Extensions.Sdk;

namespace Runtime.Events;

/// <summary>Always refuses, so FreezePrice answers 422 subscriber and its price change is rolled back.</summary>
[KaruContract("Catalogue.FreezePrices")]
public sealed class FreezePrices : EventSubscriber
{
    public override SubscriberResult Handle(EventRecord e) => SubscriberResult.Fail("Prices are frozen.");
}
