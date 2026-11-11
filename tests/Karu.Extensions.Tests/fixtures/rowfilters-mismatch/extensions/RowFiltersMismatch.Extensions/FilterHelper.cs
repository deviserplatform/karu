using Karu.Extensions.Sdk;

namespace RowFiltersMismatch.Extensions;

public sealed class FilterHelper : RowFilter
{
    public override Condition? Filter(RowFilterContext context) => null;
}
