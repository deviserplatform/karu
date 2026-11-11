namespace Karu.Extensions.Generator;

/// <summary>The abstract base of a row filter contract: <c>&lt;Name&gt;RowFilter</c> binds the implementation to the contract
/// (inherited <c>[KaruContract]</c>) and derives from the SDK's <c>RowFilter</c>. Field names for conditions come from
/// the entity views (<c>Product.Fields.Status</c>).</summary>
internal static class RowFilterEmission
{
    internal static string Filter(Feature feature, Contract contract)
    {
        var qualified = feature.Qualifier + "." + contract.Name;
        var name = Projection.Identifier(contract.Name + "RowFilter");
        return Emission.Header(feature)
            .Append("[global::Karu.Extensions.Sdk.KaruContract(").Append(Projection.Literal(qualified)).AppendLine(")]")
            .Append("public abstract class ").Append(name).AppendLine(" : global::Karu.Extensions.Sdk.RowFilter")
            .AppendLine("{")
            .Append("    public const string ContractName = ").Append(Projection.Literal(qualified)).AppendLine(";")
            .AppendLine("}").ToString().Replace("\r\n", "\n");
    }
}
