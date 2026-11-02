using Karu.Extensions.Sdk;

namespace Catalogue.Extensions;

/// <summary>A product is premium from a price of 1000.</summary>
[KaruContract("Catalogue.IsPremium")]
public sealed class IsPremium : Calculation<bool>
{
    public override bool Calculate(EntityRecord record) => record.Get<decimal>("price") >= 1000m;
}
