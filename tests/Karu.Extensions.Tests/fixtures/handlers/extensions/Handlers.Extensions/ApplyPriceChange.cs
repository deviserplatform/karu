using Karu.Extensions.Sdk;

namespace Handlers.Extensions;

/// <summary>Shared by RepriceProduct (price up or down by percent) and DiscountProduct (price down by percent; reads
/// its own input reason, which RepriceProduct does not have).</summary>
[KaruContract("Catalogue.ApplyPriceChange")]
public sealed class ApplyPriceChange : CommandHandler
{
    public override HandlerResult Handle(EntityRecord record, EntityRecord input)
    {
        var percent = input.Get<decimal>("percent");
        if (input.Entity == "Catalogue.DiscountProduct")
        {
            if (input.Get<string?>("reason") is not { Length: > 0 }) return HandlerResult.Fail(null, "A discount needs a reason.");
            percent = -percent;
        }
        var price = record.Get<decimal>("price");
        return HandlerResult.Ok.Set("price", Math.Round(price * (100 + percent) / 100, 2, MidpointRounding.AwayFromZero));
    }
}
