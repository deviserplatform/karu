using Karu.Extensions.Sdk;

namespace Mismatch.Extensions;

/// <summary>No public parameterless constructor (KARU920).</summary>
[KaruContract("Catalogue.SkuIsUpper")]
public sealed class SkuIsUpper(int minLength) : Rule
{
    public override RuleResult Check(EntityRecord record) => record.Get<string>("sku").Length >= minLength ? RuleResult.Ok : RuleResult.Fail("sku", "Too short.");
}
