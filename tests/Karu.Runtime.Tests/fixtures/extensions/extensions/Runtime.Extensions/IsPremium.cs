using Karu.Extensions.Sdk;

namespace Runtime.Extensions;

/// <summary>A product is premium from a price of 1000. Throws for sku BOOM (the "Calculation throws" scenario).</summary>
[KaruContract("Catalogue.IsPremium")]
public sealed class IsPremium : Calculation<bool>
{
    public override bool Calculate(EntityRecord record)
    {
        if (record.Get<string>("sku") == "BOOM") throw new InvalidOperationException("boom");
        return record.Get<decimal>("price") >= 1000m;
    }
}
