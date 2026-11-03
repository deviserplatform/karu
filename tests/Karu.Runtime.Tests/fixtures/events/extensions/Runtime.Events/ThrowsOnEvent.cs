using Karu.Extensions.Sdk;

namespace Runtime.Events;

/// <summary>Always throws, so CrashPrice answers 500 extensionFailed.</summary>
[KaruContract("Catalogue.ThrowsOnEvent")]
public sealed class ThrowsOnEvent : EventSubscriber
{
    public override SubscriberResult Handle(EventRecord e) => throw new InvalidOperationException("boom");
}
