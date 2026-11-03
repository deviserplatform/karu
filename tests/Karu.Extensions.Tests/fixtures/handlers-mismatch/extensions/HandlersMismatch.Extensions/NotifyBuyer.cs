using Karu.Extensions.Sdk;

namespace HandlersMismatch.Extensions;

/// <summary>No public parameterless constructor (KARU920).</summary>
[KaruContract("Catalogue.NotifyBuyer")]
public sealed class NotifyBuyer(string channel) : EventSubscriber
{
    public override SubscriberResult Handle(EventRecord e) => channel.Length > 0 ? SubscriberResult.Ok : SubscriberResult.Fail("No channel.");
}
