using Karu.Extensions.Sdk;
using Karu.Generated.Catalogue;

namespace Catalogue.Extensions;

/// <summary>Managers see every product; everyone else sees no Draft products.</summary>
public sealed class ProductsForRole : ProductsForRoleRowFilter
{
    public override Condition? Filter(RowFilterContext context) =>
        context.HasRole("Manager") ? null : Condition.Ne(Product.Fields.Status, "Draft");
}
