using Karu.Extensions.Sdk;
using Karu.Generated.Catalogue;

var record = EntityRecord.Create(new EntitySchema("Catalogue.Product", [new("price", FieldKind.Decimal)]),
    new Dictionary<string, object?> { ["price"] = 1299m });
var input = EntityRecord.Create(new EntitySchema("Catalogue.Reprice", [new("percent", FieldKind.Int)]),
    new Dictionary<string, object?> { ["percent"] = 10 });
var e = EventRecord.Create(new EntitySchema("Catalogue.ProductRepriced", [new("price", FieldKind.Decimal)]),
    "Catalogue.Product", 7, new Dictionary<string, object?> { ["price"] = 110m });
if (((ICalculation)new Calc()).Calculate(record) is not true) return 1;
if (!((IRule)new PriceRule()).Check(record).Valid) return 2;
var handled = ((ICommandHandler)new PriceHandler()).Handle(record, input);
if (handled.Changes.Single().Value is not decimal price || price != 1428.9m) return 3;
var subscribed = ((IEventSubscriber)new PriceSubscriber()).Handle(e);
if (subscribed.Writes.Single() is not CreateWrite write || !Equals(write.Values["price"], 110m)) return 4;
if (!ReferenceEquals(record, Product.Wrap(record).Record)) return 5;
if (((IApproverResolver)new Resolver()).Resolve(record).Single() != "dev:manager") return 6;
Console.WriteLine("All five typed contracts invoked successfully.");
return 0;

public sealed class Calc : IsPremiumCalculation
{
    public override bool? Calculate(Product input) => input.Price > 1000m;
}
public sealed class PriceRule : CheckPriceRule
{
    public override RuleResult Check(Product input) => input.Price > 0 ? RuleResult.Ok : RuleResult.Fail(Product.Fields.Price, "positive price required");
}
public sealed class PriceHandler : ApplyPriceCommandHandler
{
    public override HandlerResult Handle(Product record, RepriceInput input) => HandlerResult.Ok.Set(Product.Fields.Price, record.Price * (1m + input.Percent / 100m));
}
public sealed class Resolver : PickApproverApproverResolver
{
    public override System.Collections.Generic.IReadOnlyList<string> Resolve(Product record) => new[] { record.Price > 1000m ? "dev:manager" : "dev:other" };
}
public sealed class PriceSubscriber : RecordPriceEventSubscriber
{
    public override SubscriberResult Handle(ProductRepricedEvent e) => SubscriberResult.Ok.Create("PriceChange", new Dictionary<string, object?> { ["price"] = e.Price });
}
