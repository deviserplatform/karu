using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;

namespace Karu.Extensions.Generator;

/// <summary>
/// Typed handler data (add-typed-handler-data, ADR-0038): per feature, a static class <c>&lt;Feature&gt;Data</c> with one
/// extension method on <c>IHandlerData</c> per declared target (design D1, D3 to D5), and the write classes
/// <c>&lt;Command&gt;Args</c> and <c>&lt;Entity&gt;Values</c> (design D6). Every method calls the string API with the
/// target's qualified name, so the runtime grant check is unchanged (design D2).
/// </summary>
internal static class DataEmission
{
    const string Sdk = "global::Karu.Extensions.Sdk.";
    const string Values = "global::System.Collections.Generic.Dictionary<global::System.String, global::System.Object?>";
    const string Receiver = "data";
    const string ToValues = "ToValues";

    /// <summary>Adds the sources of <paramref name="feature"/>'s calls to <paramref name="output"/>, and KARUG003 at the
    /// later <c>data:</c> entry of each collision (design D7); a colliding call is left out.</summary>
    internal static void Emit(Feature feature, IReadOnlyList<DataCall> calls, Generation output)
    {
        // The generated types of the feature, so a new class never takes an existing name.
        var types = new Dictionary<string, string>(StringComparer.Ordinal);
        void Existing(string name, string what) { if (!types.ContainsKey(name)) types.Add(name, what); }
        foreach (var entity in feature.Entities)
        {
            Existing(entity.Name, "entity " + entity.Name);
            foreach (var field in entity.Fields.Where(f => f.Type == "enum" && f.EnumType == null)) Existing(entity.Name + Projection.Property(field.Name), "enum of " + entity.Name + "." + field.Name);
        }
        foreach (var valueObject in feature.ValueObjects)
        {
            Existing(valueObject.Name + "Value", "value object " + valueObject.Name);
            foreach (var field in valueObject.Fields.Where(f => f.Type == "enum")) Existing(valueObject.Name + "Value" + Projection.Property(field.Name), "enum of " + valueObject.Name + "." + field.Name);
        }
        foreach (var contract in feature.Contracts)
            Existing(contract.Name + (contract.Kind switch { "calculation" => "Calculation", "rule" => "Rule", "commandHandler" => "CommandHandler", "eventHandler" => "EventSubscriber", "rowFilter" => "RowFilter", _ => "ApproverResolver" }),
                "contract " + contract.Name);
        foreach (var command in feature.Commands)
        {
            Existing(command.Name + "Input", "command " + command.Name);
            foreach (var field in command.Fields.Where(f => f.Type == "enum" && f.EnumType == null)) Existing(command.Name + "Input" + Projection.Property(field.Name), "enum of " + command.Name + "." + field.Name);
        }
        foreach (var declaration in feature.Events) Existing(declaration.Name + "Event", "event " + declaration.Name);

        var className = feature.Qualifier + "Data";
        var first = calls.OrderBy(c => c.Order).ToArray();
        if (types.TryGetValue(className, out var taken))
        {
            output.Diagnostics.Add(Errors.Collision(first[0].Declarer.Input, first[0].Entry.Node, className, taken + ", handler data class " + className));
            return;
        }
        types.Add(className, "handler data class " + className);

        // Children of the feature's roots, by local name: a created root's collections take their Values.
        var entities = feature.Entities.ToDictionary(e => e.Name, StringComparer.Ordinal);
        Entity? Child(ChildCollection collection)
        {
            var name = collection.Entity.StartsWith(feature.Qualifier + ".", StringComparison.Ordinal) ? collection.Entity.Substring(feature.Qualifier.Length + 1) : collection.Entity;
            return name.IndexOf('.') < 0 && entities.TryGetValue(name, out var child) ? child : null;
        }

        var methods = new Dictionary<string, DataCall>(StringComparer.Ordinal);
        var accepted = new List<(DataCall Call, string Method, List<WriteClass> Classes)>();
        foreach (var call in first)
        {
            var method = call.Kind == DataKind.Create ? "Create" + call.Name : call.Name;
            var classes = new List<WriteClass>();
            string? collision = null;
            if (methods.TryGetValue(method, out var other))
                collision = Describe(other) + ", " + Describe(call);
            else if (method is "Parameters" or "Rows")
                collision = "generated helper " + method + ", " + Describe(call);
            else if (call.Kind == DataKind.Query && call.Query!.Params.FirstOrDefault(p => p.Name == Receiver) is { } clash)
                collision = "the receiver '" + Receiver + "', parameter '" + clash.Name + "' of query " + call.Name;
            else if (call.Kind == DataKind.Command && call.Command!.Fields.Length != 0)
                classes.Add(new WriteClass(call.Command.Name + "Args", call.Command.Name + "Input", call.Command.Fields, ImmutableArray<ChildCollection>.Empty, null, "command " + call.Name));
            else if (call.Kind == DataKind.Create)
            {
                classes.Add(new WriteClass(call.Entity!.Name + "Values", call.Entity.Name, call.Entity.Fields, call.Entity.Children, call.Entity.OwnerField, "entity " + call.Name, call.Entity.KeyAssigned ? call.Entity.Key : null));
                foreach (var collection in call.Entity.Children)
                    if (Child(collection) is { } child && classes.All(c => c.Name != child.Name + "Values"))
                        classes.Add(new WriteClass(child.Name + "Values", child.Name, child.Fields, ImmutableArray<ChildCollection>.Empty, null, "child entity " + child.Name));
            }
            foreach (var type in classes)
            {
                if (collision != null) break;
                // A child's Values may already exist for another created root of this feature: a child has one root.
                if (types.TryGetValue(type.Name, out var existing) && existing != "handler data class " + type.Name)
                    collision = existing + ", handler data class " + type.Name;
                else if (type.Writable.Select(f => Projection.Property(f.Name)).FirstOrDefault(p => p == type.Name || p == ToValues || (type.AssignedKey != null && p == "Id")) is { } member)
                    collision = "member " + type.Name + "." + member + ", " + (member == ToValues ? "generated " + ToValues : member == "Id" ? "generated Id" : "enclosing type " + type.Name);
                else if (type.Children.Select(c => Projection.Property(c.Name)).FirstOrDefault(p => p == type.Name || p == ToValues || (type.AssignedKey != null && p == "Id") || type.Writable.Any(f => Projection.Property(f.Name) == p)) is { } collectionMember)
                    collision = "collection " + type.Name + "." + collectionMember + ", a field or generated member of the same name";
            }
            if (collision != null)
            {
                output.Diagnostics.Add(Errors.Collision(call.Declarer.Input, call.Entry.Node, className + "." + method, collision));
                continue;
            }
            methods.Add(method, call);
            foreach (var type in classes) types[type.Name] = "handler data class " + type.Name;
            accepted.Add((call, method, classes));
        }
        if (accepted.Count == 0) return;

        var builder = Emission.Header(feature);
        builder.Append("/// <summary>Typed handler data calls of feature ").Append(feature.Qualifier).AppendLine(" for the targets named in data: lists (ADR-0038).")
            .AppendLine("/// Each call runs the string call with the qualified name, so the running contract must still declare the target.</summary>")
            .Append("public static class ").Append(Projection.Identifier(className)).AppendLine()
            .AppendLine("{");
        var self = "global::Karu.Generated." + Projection.Identifier(feature.Qualifier) + "." + Projection.Identifier(className);
        foreach (var (call, method, _) in accepted.OrderBy(a => a.Call.Kind).ThenBy(a => DeclarationIndex(feature, a.Call)))
        {
            var qualified = Projection.Literal(feature.Qualifier + "." + call.Name);
            var name = Projection.Identifier(method);
            switch (call.Kind)
            {
                case DataKind.Query:
                {
                    var row = HandlerEmission.Type(call.From!);
                    var ordered = call.Query!.Params.Where(p => p.Required).Concat(call.Query.Params.Where(p => !p.Required)).ToArray();
                    builder.Append("    /// <summary>Every row of query ").Append(feature.Qualifier).Append('.').Append(call.Name).AppendLine(", read page by page.</summary>")
                        .Append("    public static global::System.Collections.Generic.IReadOnlyList<").Append(row).Append("> ").Append(name)
                        .Append("(this ").Append(Sdk).Append("IHandlerData ").Append(Receiver);
                    foreach (var parameter in ordered)
                        builder.Append(", ").Append(ParameterType(call, parameter)).Append(parameter.Required ? " " : "? ").Append(Projection.Identifier(parameter.Name)).Append(parameter.Required ? "" : " = null");
                    builder.AppendLine(")")
                        .Append("        => ").Append(self).Append(".Rows(").Append(Sdk).Append("HandlerDataExtensions.QueryAll(").Append(Receiver).Append(", ").Append(qualified).Append(", ")
                        .Append(self).Append(".Parameters(");
                    builder.Append(string.Join(", ", call.Query.Params.Select(p => "(" + Projection.Literal(p.Name) + ", (global::System.Object?)" + Projection.Identifier(p.Name) + ")")));
                    builder.Append(")), ").Append(row).AppendLine(".Wrap);");
                    break;
                }
                case DataKind.Command:
                {
                    var args = call.Command!.Fields.Length == 0 ? null : "global::Karu.Generated." + Projection.Identifier(feature.Qualifier) + "." + Projection.Identifier(call.Name + "Args");
                    var required = call.Command.Fields.Any(Required);
                    builder.Append("    /// <summary>Runs command ").Append(feature.Qualifier).Append('.').Append(call.Name).AppendLine(" on record <paramref name=\"id\"/>.</summary>")
                        .Append("    public static void ").Append(name).Append("(this ").Append(Sdk).Append("IHandlerData ").Append(Receiver).Append(", ").Append(Emission.KeyType(call.KeyOf(call.Command.Entity))).Append(" id");
                    if (args != null) builder.Append(", ").Append(args).Append(required ? " args" : "? args = null");
                    builder.AppendLine(")")
                        .Append("        => ").Append(Receiver).Append(".Run(").Append(qualified).Append(", id")
                        .Append(args == null ? "" : required ? ", (args ?? throw new global::System.ArgumentNullException(nameof(args)))." + ToValues + "()" : ", args?." + ToValues + "()").AppendLine(");");
                    break;
                }
                default:
                {
                    var values = "global::Karu.Generated." + Projection.Identifier(feature.Qualifier) + "." + Projection.Identifier(call.Name + "Values");
                    builder.Append("    /// <summary>Creates a ").Append(feature.Qualifier).Append('.').Append(call.Name).AppendLine(" and returns its id.</summary>")
                        .Append("    public static ").Append(Emission.KeyType(call.Entity!.Key)).Append(' ').Append(name).Append("(this ").Append(Sdk).Append("IHandlerData ").Append(Receiver).Append(", ").Append(values).AppendLine(" values)")
                        .Append("        => ").Append(Receiver).Append(".Create(").Append(qualified).Append(", (values ?? throw new global::System.ArgumentNullException(nameof(values))).")
                        .Append(ToValues).AppendLine("());");
                    break;
                }
            }
        }
        if (accepted.Any(a => a.Call.Kind == DataKind.Query))
            builder.Append("    static ").Append(Values).AppendLine(" Parameters(params (global::System.String Name, global::System.Object? Value)[] parameters)")
                .AppendLine("    {")
                .Append("        var result = new ").Append(Values).AppendLine("();")
                .AppendLine("        foreach (var parameter in parameters) if (parameter.Value != null) result[parameter.Name] = parameter.Value;")
                .AppendLine("        return result;")
                .AppendLine("    }")
                .Append("    static T[] Rows<T>(global::System.Collections.Generic.IReadOnlyList<").Append(Sdk).Append("EntityRecord> rows, global::System.Func<").Append(Sdk).AppendLine("EntityRecord, T> wrap)")
                .AppendLine("    {")
                .AppendLine("        var result = new T[rows.Count];")
                .AppendLine("        for (var i = 0; i < rows.Count; i++) result[i] = wrap(rows[i]);")
                .AppendLine("        return result;")
                .AppendLine("    }");
        builder.AppendLine("}");
        output.Sources.Add(feature.Qualifier + "." + className + ".g.cs", builder.ToString().Replace("\r\n", "\n"));

        foreach (var type in accepted.SelectMany(a => a.Classes).GroupBy(c => c.Name, StringComparer.Ordinal).Select(g => g.First()))
            output.Sources.Add(feature.Qualifier + "." + type.Name + ".g.cs", Class(feature, type, Child));
    }

    static string Describe(DataCall call) => (call.Kind == DataKind.Query ? "query " : call.Kind == DataKind.Command ? "command " : "created entity ") + call.Name;

    static int DeclarationIndex(Feature feature, DataCall call) => call.Kind switch
    {
        DataKind.Query => feature.Queries.IndexOf(call.Query!),
        DataKind.Command => feature.Commands.IndexOf(call.Command!),
        _ => feature.Entities.IndexOf(call.Entity!)
    };

    static string ParameterType(DataCall call, QueryParam parameter) => parameter.Type == "ref" ? Emission.KeyType(call.KeyOf(parameter.Reference!)) : Emission.ScalarType(parameter.Type!)!;

    /// <summary>A field the caller must supply (design D6): required in the model, without a default, and neither the
    /// ownership field nor a snapshot.</summary>
    static bool Required(Field field) => field.Required && !field.HasDefault && field.Snapshot == null;

    sealed class WriteClass
    {
        internal WriteClass(string name, string owner, ImmutableArray<Field> fields, ImmutableArray<ChildCollection> children, string? ownerField, string what, KeyKind? assignedKey = null)
        {
            AssignedKey = assignedKey; Name = name; Owner = owner; Children = children; OwnerField = ownerField; What = what;
            // Computed fields are never written (design D6); id and deletedAt are not projected.
            Writable = fields.Where(f => !f.Computed).ToImmutableArray();
        }
        internal string Name { get; }
        /// <summary>The key type of an entity whose caller assigns the key (<c>id: { assigned: true }</c>): the write takes it as a required <c>Id</c>; null otherwise.</summary>
        internal KeyKind? AssignedKey { get; }
        /// <summary>The generated type that owns the fields' enums: the entity or <c>&lt;Command&gt;Input</c>.</summary>
        internal string Owner { get; }
        internal ImmutableArray<Field> Writable { get; }
        internal ImmutableArray<ChildCollection> Children { get; }
        internal string? OwnerField { get; }
        internal string What { get; }
        internal bool IsRequired(Field field) => Required(field) && field.Name != OwnerField;
    }

    static string Class(Feature feature, WriteClass type, Func<ChildCollection, Entity?> child)
    {
        var name = Projection.Identifier(type.Name);
        var builder = Emission.Header(feature);
        builder.Append("/// <summary>The values of a typed handler data write to ").Append(type.What).AppendLine(" (ADR-0038). A null property is left out, so the")
            .AppendLine("/// platform's default, owner or snapshot applies.</summary>")
            .Append("public sealed class ").Append(name).AppendLine()
            .AppendLine("{");
        if (type.AssignedKey is { } assigned)
            builder.Append("    public required ").Append(Emission.KeyType(assigned)).AppendLine(" Id { get; init; }");
        foreach (var field in type.Writable)
        {
            var required = type.IsRequired(field);
            builder.Append("    public ").Append(required ? "required " : "").Append(Emission.WriteType(feature, type.Owner, field)).Append(required ? " " : "? ")
                .Append(Projection.Identifier(Projection.Property(field.Name))).AppendLine(" { get; init; }");
        }
        foreach (var collection in type.Children)
            if (child(collection) is { } entity)
                builder.Append("    public global::System.Collections.Generic.IReadOnlyList<global::Karu.Generated.").Append(Projection.Identifier(feature.Qualifier)).Append('.')
                    .Append(Projection.Identifier(entity.Name + "Values")).Append(">? ").Append(Projection.Identifier(Projection.Property(collection.Name))).AppendLine(" { get; init; }");
        builder.Append("    internal ").Append(Values).Append(' ').Append(ToValues).AppendLine("()")
            .AppendLine("    {")
            .Append("        var values = new ").Append(Values).AppendLine("();");
        if (type.AssignedKey != null) builder.AppendLine("        values[\"id\"] = this.Id;");
        foreach (var field in type.Writable)
        {
            var property = "this." + Projection.Identifier(Projection.Property(field.Name));
            var required = type.IsRequired(field);
            // Values of reference types (value objects, strings, record keys) are read as they are; the others are nullable structs.
            var read = required || field.Type is "value" or "string" || (field.Type == "ref" && field.RefKey != KeyKind.Int) ? property : property + ".Value";
            var value = field.Type switch { "enum" => read + ".ToString()", "value" => read + ".ToParts()", _ => read };
            builder.Append("        ").Append(required ? "" : "if (" + property + " != null) ").Append("values[").Append(Projection.Literal(field.Name)).Append("] = ").Append(value).AppendLine(";");
        }
        foreach (var collection in type.Children)
            if (child(collection) is { } entity)
            {
                var property = "this." + Projection.Identifier(Projection.Property(collection.Name));
                var item = "global::Karu.Generated." + Projection.Identifier(feature.Qualifier) + "." + Projection.Identifier(entity.Name + "Values");
                builder.Append("        if (").Append(property).Append(" != null) values[").Append(Projection.Literal(collection.Name)).Append("] = global::System.Linq.Enumerable.ToList(global::System.Linq.Enumerable.Select<")
                    .Append(item).Append(", global::System.Collections.Generic.IReadOnlyDictionary<global::System.String, global::System.Object?>>(")
                    .Append(property).Append(", item => (item ?? throw new global::System.ArgumentException(")
                    .Append(Projection.Literal("A " + collection.Name + " item is null.")).Append("))." ).Append(ToValues).AppendLine("()));");
            }
        builder.AppendLine("        return values;")
            .AppendLine("    }")
            .AppendLine("}");
        return builder.ToString().Replace("\r\n", "\n");
    }
}
