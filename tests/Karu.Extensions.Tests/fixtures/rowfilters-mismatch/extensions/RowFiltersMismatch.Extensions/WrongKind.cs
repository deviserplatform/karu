using Karu.Extensions.Sdk;

namespace RowFiltersMismatch.Extensions;

[KaruContract("Catalogue.WrongKind")]
public sealed class WrongKind : Rule
{
    public override RuleResult Check(EntityRecord record) => RuleResult.Ok;
}
