using System.Linq;
using System.Text;

namespace Karu.Extensions.Generator;

internal static class EventEmission
{
    internal static string View(Feature feature, Event declaration)
    {
        var name = Projection.Identifier(declaration.Name + "Event");
        var eventName = feature.Qualifier + "." + declaration.Name;
        var builder = Emission.Header(feature);
        builder.Append("public readonly partial struct ").Append(name).AppendLine(" {")
            .Append("    public const string EventName = ").Append(Projection.Literal(eventName)).AppendLine(";")
            .AppendLine("    public global::Karu.Extensions.Sdk.EventRecord Record { get; }")
            .AppendLine("    public global::System.String Event => Record.Event;")
            .AppendLine("    public global::System.String SourceEntity => Record.SourceEntity;")
            .AppendLine("    public global::System.Int64 SourceId => Record.SourceId;")
            .Append(declaration.Fields.Any(f => Projection.Property(f.Name) == "SourceKey") ? "" : "    public global::Karu.Extensions.Sdk.RecordKey SourceKey => Record.SourceKey;\n")
            .Append("    public ").Append(name).AppendLine("(global::Karu.Extensions.Sdk.EventRecord record) {")
            .AppendLine("        global::System.ArgumentNullException.ThrowIfNull(record);")
            .Append("        if (record.Event != EventName) throw new global::System.ArgumentException(")
            .Append(Projection.Literal("Expected event '" + eventName + "', got '")).AppendLine(" + record.Event + \"'.\", nameof(record));")
            .AppendLine("        Record = record;")
            .AppendLine("    }")
            .Append("    public static ").Append(name).Append(" Wrap(global::Karu.Extensions.Sdk.EventRecord record) => new ").Append(name).AppendLine("(record);");
        Emission.FieldMembers(builder, feature, declaration.Name + "Event", eventName, declaration.Fields);
        builder.AppendLine("}");
        return builder.ToString().Replace("\r\n", "\n");
    }

    internal static string Subscriber(Feature feature, Contract contract, string eventQualifier, string eventName)
    {
        var name = Projection.Identifier(contract.Name + "EventSubscriber");
        var view = "global::Karu.Generated." + string.Join(".", (eventQualifier + "." + eventName + "Event").Split('.').Select(Projection.Identifier));
        var builder = Emission.Header(feature);
        return builder.Append("[global::Karu.Extensions.Sdk.KaruContract(")
            .Append(Projection.Literal(feature.Qualifier + "." + contract.Name)).AppendLine(")]")
            .Append("public abstract class ").Append(name).AppendLine(" : global::Karu.Extensions.Sdk.EventSubscriber {")
            .Append("    public const string ContractName = ").Append(Projection.Literal(feature.Qualifier + "." + contract.Name)).AppendLine(";")
            .Append("    public abstract global::Karu.Extensions.Sdk.SubscriberResult Handle(").Append(view).AppendLine(" e);")
            .Append("    public sealed override global::Karu.Extensions.Sdk.SubscriberResult Handle(global::Karu.Extensions.Sdk.EventRecord e) => Handle(").Append(view).AppendLine(".Wrap(e));")
            .AppendLine("}").ToString().Replace("\r\n", "\n");
    }
}
