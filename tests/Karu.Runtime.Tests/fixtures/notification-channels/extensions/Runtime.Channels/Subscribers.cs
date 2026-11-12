using Karu.Extensions.Sdk;

namespace Runtime.Channels;

/// <summary>Always refuses, so RefuseProduct answers 422 subscriber and rolls back.</summary>
[KaruContract("Catalogue.RefuseNow")]
public sealed class RefuseNow : EventSubscriber
{
    public override SubscriberResult Handle(EventRecord e) => SubscriberResult.Fail("Refused on purpose.");
}
