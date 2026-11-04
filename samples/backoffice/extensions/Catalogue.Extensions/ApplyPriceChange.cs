using Karu.Extensions.Sdk;
using Karu.Generated.Catalogue;

namespace Catalogue.Extensions;

/// <summary>Moves the price up or down by the input percent, rounded half away from zero to 2 places.</summary>
public sealed class ApplyPriceChange : ApplyPriceChangeCommandHandler
{
    public override HandlerResult Handle(Product record, RepriceProductInput input)
    {
        var price = record.Price;
        var percent = input.Percent;
        return HandlerResult.Ok.Set(Product.Fields.Price, Math.Round(price * (100 + percent) / 100, 2, MidpointRounding.AwayFromZero));
    }
}
