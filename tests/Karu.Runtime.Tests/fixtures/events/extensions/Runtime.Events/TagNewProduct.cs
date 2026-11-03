using Karu.Extensions.Sdk;

namespace Runtime.Events;

/// <summary>A Tag with the new product's sku as its code (its CreateTag emits TagCreated in turn).</summary>
[KaruContract("Catalogue.TagNewProduct")]
public sealed class TagNewProduct : EventSubscriber
{
    public override SubscriberResult Handle(EventRecord e) =>
        SubscriberResult.Ok.Create("Tag", new Dictionary<string, object?> { ["code"] = e.Get<string>("sku") });
}
