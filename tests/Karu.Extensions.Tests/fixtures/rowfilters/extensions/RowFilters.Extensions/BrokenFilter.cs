using Karu.Extensions.Sdk;

namespace RowFilters.Extensions;

[KaruContract("Catalogue.BrokenFilter")]
public sealed class BrokenFilter : RowFilter
{
    public override Condition? Filter(RowFilterContext context) => throw new InvalidOperationException("filter boom");
}
