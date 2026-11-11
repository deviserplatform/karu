using Karu.Extensions.Sdk;

namespace RowFilters.Extensions;

[KaruContract("Catalogue.ProductsForRole")]
public abstract class ProductsForRoleBase : RowFilter;

/// <summary>Managers see everything; everyone else sees no Draft products.</summary>
public sealed class ProductsForRole : ProductsForRoleBase
{
    public override Condition? Filter(RowFilterContext context) =>
        context.HasRole("Manager") ? null : Condition.Ne("status", "Draft");
}
