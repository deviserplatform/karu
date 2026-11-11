using Karu.Extensions.Sdk;

namespace Runtime.FieldConditions;

/// <summary>The rule that makes a missing requiredWhen error and a rule error appear together: a vatId starting with
/// XX is refused.</summary>
[KaruContract("Shop.VatIdFormat")]
public sealed class VatIdFormat : Rule
{
    public override RuleResult Check(EntityRecord record) =>
        record.Get<string?>("vatId")?.StartsWith("XX", StringComparison.Ordinal) == true
            ? RuleResult.Fail("vatId", "VAT ids starting with XX are not served.")
            : RuleResult.Ok;
}

/// <summary>Price up or down by the input percent, rounded half away from zero to 2 places.</summary>
[KaruContract("Shop.ApplyPriceChange")]
public sealed class ApplyPriceChange : CommandHandler
{
    public override HandlerResult Handle(EntityRecord record, EntityRecord input)
    {
        var price = record.Get<decimal>("price");
        var percent = input.Get<decimal>("percent");
        return HandlerResult.Ok.Set("price", Math.Round(price * (100 + percent) / 100, 2, MidpointRounding.AwayFromZero));
    }
}

/// <summary>Empties shipTo (DropShipTo).</summary>
[KaruContract("Shop.ClearsShipTo")]
public sealed class ClearsShipTo : CommandHandler
{
    public override HandlerResult Handle(EntityRecord record, EntityRecord input) =>
        HandlerResult.Ok.Set("shipTo", null);
}

/// <summary>The explicit update handler: a note of "wipe" empties shipTo, any other save is left alone.</summary>
[KaruContract("Shop.WipesShipTo")]
public sealed class WipesShipTo : CommandHandler
{
    public override HandlerResult Handle(EntityRecord record, EntityRecord input) =>
        record.Get<string?>("note") == "wipe" ? HandlerResult.Ok.Set("shipTo", null) : HandlerResult.Ok;
}
