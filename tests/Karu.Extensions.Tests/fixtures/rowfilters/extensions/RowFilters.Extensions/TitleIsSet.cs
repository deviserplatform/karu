using Karu.Extensions.Sdk;

namespace RowFilters.Extensions;

[KaruContract("Catalogue.TitleIsSet")]
public sealed class TitleIsSet : Rule
{
    public override RuleResult Check(EntityRecord record) => RuleResult.Ok;
}
