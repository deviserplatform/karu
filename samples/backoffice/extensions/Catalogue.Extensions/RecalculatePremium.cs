using Karu.Extensions.Sdk;
using Karu.Generated.Catalogue;

namespace Catalogue.Extensions;

/// <summary>The handler of RefreshPremium (permission [System], run by the job RefreshPremiumFlags). It changes nothing:
/// saving the product makes the platform recalculate the stored <c>premium</c> flag with the current
/// <see cref="IsPremium"/> code, so the flag follows a changed calculation.</summary>
public sealed class RecalculatePremium : RecalculatePremiumCommandHandler
{
    public override HandlerResult Handle(Product record, RefreshPremiumInput input) => HandlerResult.Ok;
}
