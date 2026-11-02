using Karu.Extensions.Sdk;

namespace Twin.Extensions;

/// <summary>A second implementation of Catalogue.IsPremium, beside Good.Extensions in a temp model (KARU919).</summary>
[KaruContract("Catalogue.IsPremium")]
public sealed class IsPremiumTwin : Calculation<bool>
{
    public override bool Calculate(EntityRecord record) => false;
}
