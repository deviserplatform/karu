using Karu.Extensions.Sdk;

namespace Catalogue.Extensions;

/// <summary>Moves the price up or down by the input percent, rounded half away from zero to 2 places.</summary>
[KaruContract("Catalogue.ApplyPriceChange")]
public sealed class ApplyPriceChange : CommandHandler
{
    public override HandlerResult Handle(EntityRecord record, EntityRecord input)
    {
        var price = record.Get<decimal>("price");
        var percent = input.Get<decimal>("percent");
        return HandlerResult.Ok.Set("price", Math.Round(price * (100 + percent) / 100, 2, MidpointRounding.AwayFromZero));
    }
}
