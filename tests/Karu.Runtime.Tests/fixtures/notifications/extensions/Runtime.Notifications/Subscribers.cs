using Karu.Extensions.Sdk;

namespace Runtime.Notifications;

/// <summary>Accepts every repricing; it only makes ProductRepriced an event with a subscriber.</summary>
[KaruContract("Catalogue.NoteRepricing")]
public sealed class NoteRepricing : EventSubscriber
{
    public override SubscriberResult Handle(EventRecord e) => SubscriberResult.Ok;
}

/// <summary>Always refuses, so RefuseProduct and RepriceThenRefuse answer 422 subscriber and roll back.</summary>
[KaruContract("Catalogue.RefuseNow")]
public sealed class RefuseNow : EventSubscriber
{
    public override SubscriberResult Handle(EventRecord e) => SubscriberResult.Fail("Refused on purpose.");
}
