using Karu.Extensions.Sdk;
using Karu.Generated.Catalogue;

namespace Catalogue.Extensions;

/// <summary>
/// A premium product needs at least 12 warranty months. Computed from the price, not from the stored
/// <c>premium</c> value, so it also holds for rows whose <c>premium</c> is still NULL.
/// </summary>
public sealed class PremiumNeedsWarranty : PremiumNeedsWarrantyRule
{
    public override RuleResult Check(Product input) =>
        input.Price >= 1000m && input.WarrantyMonths < 12
            ? RuleResult.Fail(Product.Fields.WarrantyMonths, "Premium products need at least 12 warranty months.")
            : RuleResult.Ok;
}
