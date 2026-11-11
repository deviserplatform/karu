using Karu.Extensions.Sdk;

namespace Runtime.RowFilters;

/// <summary>Managers see everything; everyone else sees no Draft product and no product whose sku starts with HID.</summary>
[KaruContract("Catalogue.ProductsForRole")]
public sealed class ProductsForRole : RowFilter
{
    public override Condition? Filter(RowFilterContext context) =>
        context.HasRole("Manager")
            ? null
            : Condition.All(Condition.Ne("status", "Draft"), Condition.Not(Condition.StartsWith("sku", "HID")));
}

/// <summary>Throws for every caller.</summary>
[KaruContract("Catalogue.ThrowingFilter")]
public sealed class ThrowingFilter : RowFilter
{
    public override Condition? Filter(RowFilterContext context) => throw new InvalidOperationException("filter boom");
}

/// <summary>Names a field Ticket does not have.</summary>
[KaruContract("Catalogue.UnknownFieldFilter")]
public sealed class UnknownFieldFilter : RowFilter
{
    public override Condition? Filter(RowFilterContext context) => Condition.Eq("tenant", "A");
}
