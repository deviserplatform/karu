using System;
using System.Collections.Generic;
using System.Linq;

namespace Karu.Extensions.Generator;

internal static class HandlerEmission
{
    internal static string Type(string qualified) => "global::Karu.Generated." + string.Join(".", qualified.Split('.').Select(Projection.Identifier));

    internal static string Input(Feature feature, Command command)
    {
        var name = Projection.Identifier(command.Name + "Input");
        var qualified = feature.Qualifier + "." + command.Name;
        var builder = Emission.Header(feature);
        builder.Append("public readonly partial struct ").Append(name).AppendLine()
            .AppendLine("{")
            .Append("    public const string CommandName = ").Append(Projection.Literal(qualified)).AppendLine(";")
            .AppendLine("    public global::Karu.Extensions.Sdk.EntityRecord Record { get; }")
            .Append("    public ").Append(name).AppendLine("(global::Karu.Extensions.Sdk.EntityRecord record)")
            .AppendLine("    {")
            .AppendLine("        global::System.ArgumentNullException.ThrowIfNull(record);")
            .Append("        if (record.Entity != CommandName) throw new global::System.ArgumentException(")
            .Append(Projection.Literal("Expected command input '" + qualified + "', got '")).AppendLine(" + record.Entity + \"'.\", nameof(record));")
            .AppendLine("        Record = record;")
            .AppendLine("    }")
            .Append("    public static ").Append(name).Append(" Wrap(global::Karu.Extensions.Sdk.EntityRecord record) => new ").Append(name).AppendLine("(record);");
        Emission.FieldMembers(builder, feature, command.Name + "Input", qualified, command.Fields);
        builder.AppendLine("}");
        Emission.Enums(builder, command.Name + "Input", command.Fields);
        return builder.ToString().Replace("\r\n", "\n");
    }

    internal static string Handler(Feature feature, Contract contract, IReadOnlyList<Feature> files)
    {
        var qualified = feature.Qualifier + "." + contract.Name;
        var bound = files.SelectMany(owner => owner.Commands
                .Where(command => command.Handler.Length != 0 && Projection.Qualified(owner, command.Handler) == qualified)
                .Select(command => new { Owner = owner, Command = command }))
            .OrderBy(item => item.Owner.Qualifier + "." + item.Command.Name, StringComparer.Ordinal).ToArray();
        var name = Projection.Identifier(contract.Name + "CommandHandler");
        var recordType = Type(Projection.Qualified(feature, contract.Input));
        var builder = Emission.Header(feature);
        builder.Append("[global::Karu.Extensions.Sdk.KaruContract(").Append(Projection.Literal(qualified)).AppendLine(")]")
            .Append("public abstract class ").Append(name).AppendLine(" : global::Karu.Extensions.Sdk.CommandHandler")
            .AppendLine("{")
            .Append("    public const string ContractName = ").Append(Projection.Literal(qualified)).AppendLine(";");
        var withContext = contract.Uses.Length != 0 || contract.HasData;
        foreach (var item in bound)
            builder.Append("    public abstract global::Karu.Extensions.Sdk.HandlerResult Handle(").Append(recordType)
                .Append(" record, ").Append(Type(item.Owner.Qualifier + "." + item.Command.Name + "Input")).Append(" input")
                .AppendLine(withContext ? ", global::Karu.Extensions.Sdk.HandlerContext context);" : ");");
        if (withContext)
            builder.AppendLine("    public sealed override global::Karu.Extensions.Sdk.HandlerResult Handle(global::Karu.Extensions.Sdk.EntityRecord record, global::Karu.Extensions.Sdk.EntityRecord input)")
                .AppendLine("    {")
                .Append("        throw new global::System.InvalidOperationException(").Append(Projection.Literal(qualified + " uses ports and runs with a context.")).AppendLine(");")
                .AppendLine("    }");
        builder.Append("    public sealed override global::Karu.Extensions.Sdk.HandlerResult Handle(global::Karu.Extensions.Sdk.EntityRecord record, global::Karu.Extensions.Sdk.EntityRecord input")
            .AppendLine(withContext ? ", global::Karu.Extensions.Sdk.HandlerContext context)" : ")")
            .AppendLine("    {")
            .AppendLine("        global::System.ArgumentNullException.ThrowIfNull(input);");
        if (withContext) builder.AppendLine("        global::System.ArgumentNullException.ThrowIfNull(context);");
        builder.AppendLine("        switch (input.Entity)")
            .AppendLine("        {");
        foreach (var item in bound)
            builder.Append("            case ").Append(Projection.Literal(item.Owner.Qualifier + "." + item.Command.Name))
                .Append(": return Handle(").Append(recordType).Append(".Wrap(record), ")
                .Append(Type(item.Owner.Qualifier + "." + item.Command.Name + "Input")).AppendLine(withContext ? ".Wrap(input), context);" : ".Wrap(input));");
        builder.Append("            default: throw new global::System.ArgumentException(")
            .Append(Projection.Literal("No command binding in handler '" + qualified + "' for input '")).AppendLine(" + input.Entity + \"'.\", nameof(input));")
            .AppendLine("        }").AppendLine("    }").AppendLine("}");
        return builder.ToString().Replace("\r\n", "\n");
    }
}