using System.Text;
namespace Karu.Extensions.Generator;
internal static class ResolverEmission
{
    internal static string Resolver(Feature feature, Contract contract)
    {
        var qualified = feature.Qualifier + "." + contract.Name;
        var entityName = Projection.Qualified(feature, contract.Input);
        var entity = HandlerEmission.Type(entityName);
        var name = Projection.Identifier(contract.Name + "ApproverResolver");
        var b = Emission.Header(feature);
        b.Append("[global::Karu.Extensions.Sdk.KaruContract(").Append(Projection.Literal(qualified)).AppendLine(")]" );
        b.Append("public abstract class ").Append(name).AppendLine(" : global::Karu.Extensions.Sdk.ApproverResolver").AppendLine("{");
        b.Append("    public const string ContractName = ").Append(Projection.Literal(qualified)).AppendLine(";");
        b.Append("    public abstract global::System.Collections.Generic.IReadOnlyList<string> Resolve(").Append(entity).AppendLine(" record);");
        b.AppendLine("    public sealed override global::System.Collections.Generic.IReadOnlyList<string> Resolve(global::Karu.Extensions.Sdk.EntityRecord record)");
        b.AppendLine("    {");
        b.AppendLine("        global::System.ArgumentNullException.ThrowIfNull(record);");
        b.Append("        if (record.Entity != ").Append(Projection.Literal(entityName)).AppendLine(") throw new global::System.ArgumentException(\"Expected resolver entity\", nameof(record));");
        b.Append("        return Resolve(").Append(entity).AppendLine(".Wrap(record));");
        b.AppendLine("    }").AppendLine("}");
        return b.ToString().Replace("\r\n", "\n");
    }
}
