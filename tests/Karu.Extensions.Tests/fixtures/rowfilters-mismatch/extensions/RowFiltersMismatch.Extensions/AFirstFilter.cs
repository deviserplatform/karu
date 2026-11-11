using Karu.Extensions.Sdk;

namespace RowFiltersMismatch.Extensions;

[KaruContract("Catalogue.ProductsForRole")]
public sealed class AFirstFilter : RowFilter
{
    public override Condition? Filter(RowFilterContext context) => null;
}
