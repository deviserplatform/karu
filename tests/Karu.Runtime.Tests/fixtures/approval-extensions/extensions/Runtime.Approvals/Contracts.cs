using Karu.Extensions.Sdk;

namespace Runtime.Approvals;

[KaruContract("Catalogue.BrandRule")]
public sealed class BrandRule : Rule
{
    public override RuleResult Check(EntityRecord record) => record.Get<string?>("note") == "rule"
        ? RuleResult.Fail("note", "rule refused") : RuleResult.Ok;
}

[KaruContract("Catalogue.BrandHandler")]
public sealed class BrandHandler : CommandHandler
{
    public override HandlerResult Handle(EntityRecord record, EntityRecord input)
    {
        var reason = input.Get<string?>("reason");
        if (reason == "handlerException") throw new InvalidOperationException("private handler SQL connection detail");
        return reason == "handler" ? HandlerResult.Fail("note", "handler refused") : HandlerResult.Ok;
    }
}

[KaruContract("Catalogue.BrandEffects")]
public sealed class BrandEffects : EventSubscriber
{
    public override SubscriberResult Handle(EventRecord e) => SubscriberResult.Ok
        .Create("Category", new Dictionary<string, object?> { ["name"] = "effect-" + e.SourceId })
        .Run("StampBrand", e.SourceId);
}

[KaruContract("Catalogue.BrandAfter")]
public sealed class BrandAfter : EventSubscriber
{
    public override SubscriberResult Handle(EventRecord e)
    {
        var note = e.Get<string?>("note");
        if (note == "subscriberException") throw new InvalidOperationException("private subscriber SQL connection detail");
        return note == "subscriber" ? SubscriberResult.Fail("subscriber refused") : SubscriberResult.Ok;
    }
}
