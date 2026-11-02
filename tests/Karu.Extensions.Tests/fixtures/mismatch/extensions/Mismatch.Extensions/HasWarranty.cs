using Karu.Extensions.Sdk;

namespace Mismatch.Extensions;

/// <summary>Wrong kind: a rule for a contract the model declares as a calculation (KARU917).</summary>
[KaruContract("Catalogue.HasWarranty")]
public sealed class HasWarranty : Rule
{
    public override RuleResult Check(EntityRecord record) => RuleResult.Ok;
}
