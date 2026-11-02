using Karu.Extensions.Sdk;

namespace Mismatch.Extensions;

/// <summary>No [KaruContract] attribute (KARU920).</summary>
public sealed class WarrantyHelper : Rule
{
    public override RuleResult Check(EntityRecord record) => RuleResult.Ok;
}
