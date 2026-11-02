using Karu.Extensions.Sdk;

namespace Catalogue.Extensions;

/// <summary>
/// A premium product needs at least 12 warranty months. Computed from the price, not from the stored
/// <c>premium</c> value, so it also holds for rows whose <c>premium</c> is still NULL.
/// </summary>
[KaruContract("Catalogue.PremiumNeedsWarranty")]
public sealed class PremiumNeedsWarranty : Rule
{
    public override RuleResult Check(EntityRecord record) =>
        record.Get<decimal>("price") >= 1000m && record.Get<int>("warrantyMonths") < 12
            ? RuleResult.Fail("warrantyMonths", "Premium products need at least 12 warranty months.")
            : RuleResult.Ok;
}
