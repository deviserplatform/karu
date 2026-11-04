using Karu.Extensions.Sdk;
using Karu.Generated.Catalogue;

namespace Catalogue.Extensions;

/// <summary>A product is premium from a price of 1000.</summary>
public sealed class IsPremium : IsPremiumCalculation
{
    public override bool? Calculate(Product input) => input.Price >= 1000m;
}
