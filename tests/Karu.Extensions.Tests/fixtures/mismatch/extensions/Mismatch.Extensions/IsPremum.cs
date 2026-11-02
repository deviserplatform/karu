using Karu.Extensions.Sdk;

namespace Mismatch.Extensions;

/// <summary>Misspelt contract name: the model declares Catalogue.IsPremium (KARU916).</summary>
[KaruContract("Catalogue.IsPremum")]
public sealed class IsPremum : Calculation<bool>
{
    public override bool Calculate(EntityRecord record) => true;
}
