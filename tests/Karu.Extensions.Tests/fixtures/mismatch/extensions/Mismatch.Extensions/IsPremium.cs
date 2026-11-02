using Karu.Extensions.Sdk;

namespace Mismatch.Extensions;

/// <summary>Wrong output: returns decimal, while the contract declares bool (KARU918).</summary>
[KaruContract("Catalogue.IsPremium")]
public sealed class IsPremium : Calculation<decimal>
{
    public override decimal Calculate(EntityRecord record) => record.Get<decimal>("price");
}
