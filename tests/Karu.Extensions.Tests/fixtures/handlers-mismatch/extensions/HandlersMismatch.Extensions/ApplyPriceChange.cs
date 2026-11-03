using Karu.Extensions.Sdk;

namespace HandlersMismatch.Extensions;

/// <summary>A subscriber class for a command handler contract (KARU917).</summary>
[KaruContract("Catalogue.ApplyPriceChange")]
public sealed class ApplyPriceChange : EventSubscriber
{
    public override SubscriberResult Handle(EventRecord e) => SubscriberResult.Ok;
}
