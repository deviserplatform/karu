using Karu.Extensions.Sdk;

namespace Runtime.Events;

/// <summary>A Note "tagged &lt;code&gt;" for each new Tag.</summary>
[KaruContract("Catalogue.NoteNewTag")]
public sealed class NoteNewTag : EventSubscriber
{
    public override SubscriberResult Handle(EventRecord e) =>
        SubscriberResult.Ok.Create("Note", new Dictionary<string, object?> { ["text"] = "tagged " + e.Get<string>("code") });
}
