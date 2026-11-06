using Karu.Extensions.Sdk;

namespace ResolversMismatch.Extensions;

[KaruContract("Catalogue.RuleInstead")]
public sealed class RuleInstead : ApproverResolver
{
    public string Helper() => "not the contract method";

    public override IReadOnlyList<string> Resolve(EntityRecord record) => [];
}
