using Karu.Extensions.Sdk;

namespace Runtime.Extensions;

/// <summary>The sku and the name, joined by a space (calculated on read, not stored).</summary>
[KaruContract("Catalogue.ProductLabel")]
public sealed class ProductLabel : Calculation<string>
{
    public override string Calculate(EntityRecord record) => $"{record.Get<string>("sku")} {record.Get<string>("name")}";
}
