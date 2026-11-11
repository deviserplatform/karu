using Karu.Extensions.Sdk;

namespace RowFiltersMismatch.Extensions;

[KaruContract("Catalogue.RuleInstead")]
public sealed class RuleInstead : RowFilter
{
    public string Helper() => "not the contract method";

    public override Condition? Filter(RowFilterContext context) => null;
}
