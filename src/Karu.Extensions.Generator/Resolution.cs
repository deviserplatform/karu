using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using Karu.Shared;
using Microsoft.CodeAnalysis;

namespace Karu.Extensions.Generator;

internal static class Resolution
{
    /// <summary>Resolves short and typed fields (<see cref="Field.Unresolved"/>) across every supplied feature into
    /// reference, value, scalar or enum fields, as the model loader expands them (add-field-types design D6). Returns
    /// new projections for the features that had such fields; cached projections are never changed. A name that does
    /// not resolve is KARUG002 at the field, which leaves the feature invalid. A bare name that is not a type of the
    /// feature resolves to an application type of <paramref name="appTypes"/>, read from <c>app.yaml</c>
    /// (add-model-format design D5); <paramref name="hasManifest"/> says whether <c>app.yaml</c> was supplied.</summary>
    internal static Feature[] Expand(IReadOnlyList<Feature> files, IReadOnlyList<NamedType> appTypes, bool hasManifest, CancellationToken ct)
    {
        var application = new Dictionary<string, NamedType>(StringComparer.Ordinal);
        foreach (var type in appTypes)
            if (!application.ContainsKey(type.Name)) application.Add(type.Name, type);
        var types = new Dictionary<string, NamedType>(StringComparer.Ordinal);
        foreach (var file in files)
            foreach (var type in file.Types)
                if (!types.ContainsKey(file.Qualifier + "." + type.Name)) types.Add(file.Qualifier + "." + type.Name, type);
        var entities = new HashSet<string>(files.SelectMany(f => f.Entities.Select(e => f.Qualifier + "." + e.Name)), StringComparer.Ordinal);
        var valueObjects = new HashSet<string>(files.SelectMany(f => f.ValueObjects.Select(v => f.Qualifier + "." + v.Name)), StringComparer.Ordinal);
        var result = new Feature[files.Count];
        for (var i = 0; i < files.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var feature = files[i];
            bool Pending(ImmutableArray<Field> fields) => fields.Any(f => f.Type == Field.Unresolved);
            if (!feature.Entities.Any(e => Pending(e.Fields)) && !feature.ValueObjects.Any(v => Pending(v.Fields)) && !feature.Commands.Any(c => Pending(c.Fields)))
            {
                result[i] = feature;
                continue;
            }
            var diagnostics = new List<Diagnostic>(feature.Diagnostics);
            Field Resolve(Field field, string owner, bool part, bool input)
            {
                if (field.Type != Field.Unresolved) return field;
                var qualified = Projection.Qualified(feature, field.Named!);
                var where = feature.Qualifier + "." + owner + "." + field.Name;
                if (types.TryGetValue(qualified, out var type)
                    || (field.Named!.IndexOf('.') < 0 && application.TryGetValue(field.Named, out type)))
                    return new Field(field.Name, type.Type, field.Required, field.Node, type.Values, null);
                if (part && (entities.Contains(qualified) || valueObjects.Contains(qualified)))
                    diagnostics.Add(Errors.Shape(feature.Input, field.Node, where, "value object fields must be scalar or enum"));
                else if (entities.Contains(qualified))
                    return new Field(field.Name, "ref", field.Required, field.Node, Array.Empty<string>(), field.Named);
                else if (input && valueObjects.Contains(qualified))
                    diagnostics.Add(Errors.Shape(feature.Input, field.Node, where, "command input fields cannot be value fields"));
                else if (valueObjects.Contains(qualified))
                    return new Field(field.Name, "value", field.Required, field.Node, Array.Empty<string>(), null, field.Named);
                else if (field.Named!.IndexOf('.') < 0 && !hasManifest)
                    diagnostics.Add(Errors.Shape(feature.Input, field.Node, where, "unresolved type, entity or value object '" + field.Named
                        + "'; if it is an application type, include app.yaml as AdditionalFiles"));
                else
                    diagnostics.Add(Errors.Shape(feature.Input, field.Node, where, "unresolved type, entity or value object '" + field.Named
                        + "'; include the feature's .app.yaml as AdditionalFiles"));
                return field;
            }
            var valueObjectViews = feature.ValueObjects.Select(v => new ValueObject(v.Name, v.Node, v.Fields.Select(f => Resolve(f, v.Name, true, false)))).ToList();
            var entityViews = feature.Entities.Select(e => new Entity(e.Name, e.Node, e.Fields.Select(f => Resolve(f, e.Name, false, false)))).ToList();
            var commandViews = feature.Commands.Select(c => new Command(c.Name, c.Entity, c.Handler, c.Node, c.EntityNode, c.HandlerNode,
                c.Fields.Select(f => Resolve(f, c.Name, false, true)))).ToList();
            result[i] = new Feature(feature.Input, feature.Qualifier, entityViews, feature.Contracts, commandViews, feature.Events, diagnostics, valueObjectViews, feature.Types);
        }
        return result;
    }

    // Resolution never mutates cached Feature projections.
    internal static HashSet<Feature> Validate(IReadOnlyList<Feature> files, List<Diagnostic> diagnostics, CancellationToken ct)
    {
        var invalid = new HashSet<Feature>();
        foreach (var group in files.GroupBy(f => f.Qualifier, StringComparer.Ordinal).Where(g => g.Count() > 1))
            foreach (var feature in group)
            {
                diagnostics.Add(Errors.Collision(feature.Input, null, feature.Qualifier, "duplicate feature identity: " + feature.Qualifier));
                invalid.Add(feature);
            }
        var entities = new HashSet<string>(files.SelectMany(f => f.Entities.Select(e => f.Qualifier + "." + e.Name)), StringComparer.Ordinal);
        var valueObjects = new HashSet<string>(files.SelectMany(f => f.ValueObjects.Select(v => f.Qualifier + "." + v.Name)), StringComparer.Ordinal);
        var events = new HashSet<string>(files.SelectMany(f => f.Events.Select(e => f.Qualifier + "." + e.Name)), StringComparer.Ordinal);
        foreach (var feature in files)
        {
            ct.ThrowIfCancellationRequested();
            var start = diagnostics.Count;
            diagnostics.AddRange(feature.Diagnostics);
            var types = new Dictionary<string, string>(StringComparer.Ordinal);
            void Type(string name, ModelYamlNode node, string original)
            {
                if (types.TryGetValue(name, out var first))
                    diagnostics.Add(Errors.Collision(feature.Input, node, feature.Qualifier + "." + name, first + ", " + original));
                else types.Add(name, original);
            }
            void Fields(string owner, ModelYamlNode node, ImmutableArray<Field> fields, params string[] infrastructure)
            {
                var members = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var name in infrastructure.Concat(new[] { "Record", "Wrap", "Fields", "ToString", "GetHashCode", "Equals", "GetType", "MemberwiseClone", "Finalize" }))
                    members[name] = "generated/inherited " + name;
                if (members.TryGetValue(owner, out var member))
                    diagnostics.Add(Errors.Collision(feature.Input, node, owner, member + ", enclosing type " + owner));
                else members.Add(owner, "enclosing type " + owner);
                foreach (var field in fields)
                {
                    ct.ThrowIfCancellationRequested();
                    var property = Projection.Property(field.Name);
                    if (members.TryGetValue(property, out var first))
                        diagnostics.Add(Errors.Collision(feature.Input, field.Node, owner + "." + property, first + ", " + field.Name));
                    else members.Add(property, field.Name);
                    if (field.Type == "enum") Type(owner + property, field.Node, owner + "." + field.Name);
                    if (field.Reference != null && !entities.Contains(Projection.Qualified(feature, field.Reference)))
                        diagnostics.Add(Errors.Shape(feature.Input, field.Node, feature.Qualifier + "." + owner + "." + field.Name, "unresolved entity reference '" + field.Reference + "'"));
                    if (field.ValueObject != null && !valueObjects.Contains(Projection.Qualified(feature, field.ValueObject)))
                        diagnostics.Add(Errors.Shape(feature.Input, field.Node, feature.Qualifier + "." + owner + "." + field.Name, "unresolved value object '" + field.ValueObject + "'"));
                }
            }
            foreach (var valueObject in feature.ValueObjects)
            {
                Type(valueObject.Name + "Value", valueObject.Node, valueObject.Name);
                Fields(valueObject.Name + "Value", valueObject.Node, valueObject.Fields, "ValueObjectName", "From", "ToParts", "EqualityContract", "Deconstruct", "Clone", "PrintMembers");
            }
            foreach (var entity in feature.Entities)
            {
                Type(entity.Name, entity.Node, entity.Name);
                Fields(entity.Name, entity.Node, entity.Fields, "EntityName", "Id");
            }
            foreach (var contract in feature.Contracts)
            {
                var suffix = contract.Kind switch { "calculation" => "Calculation", "rule" => "Rule", "commandHandler" => "CommandHandler", "eventHandler" => "EventSubscriber", "rowFilter" => "RowFilter", _ => "ApproverResolver" };
                Type(contract.Name + suffix, contract.Node, contract.Name);
                var input = Projection.Qualified(feature, contract.Input);
                if (contract.Kind == "eventHandler")
                {
                    if (!events.Contains(input))
                        diagnostics.Add(Errors.Shape(feature.Input, contract.InputNode ?? contract.Node, feature.Qualifier + "." + contract.Name,
                            "unresolved event '" + input + "'; include the referenced feature's .app.yaml as AdditionalFiles"));
                }
                else if (contract.Input.Length != 0 && !entities.Contains(input))
                    diagnostics.Add(Errors.Shape(feature.Input, contract.InputNode ?? contract.Node, feature.Qualifier + "." + contract.Name, "unresolved " + (contract.Kind == "rowFilter" ? "entity" : "input entity") + " '" + contract.Input + "'"));
            }
            foreach (var command in feature.Commands)
            {
                Type(command.Name + "Input", command.Node, command.Name);
                Fields(command.Name + "Input", command.Node, command.Fields, "CommandName");
                var entity = Projection.Qualified(feature, command.Entity);
                if (command.Entity.Length != 0 && !entities.Contains(entity))
                    diagnostics.Add(Errors.Shape(feature.Input, command.EntityNode ?? command.Node, feature.Qualifier + "." + command.Name, "unresolved command entity '" + entity + "'"));
                if (command.Handler.Length == 0) continue;
                var handler = Projection.Qualified(feature, command.Handler);
                var target = files.SelectMany(owner => owner.Contracts.Select(c => new { Owner = owner, Contract = c }))
                    .FirstOrDefault(item => item.Owner.Qualifier + "." + item.Contract.Name == handler);
                if (target == null || target.Contract.Kind != "commandHandler")
                    diagnostics.Add(Errors.Shape(feature.Input, command.HandlerNode ?? command.Node, feature.Qualifier + "." + command.Name, "unresolved commandHandler '" + handler + "'"));
                else if (Projection.Qualified(target.Owner, target.Contract.Input) != entity)
                    diagnostics.Add(Errors.Shape(feature.Input, command.HandlerNode ?? command.Node, feature.Qualifier + "." + command.Name,
                        "handler '" + handler + "' input does not match command entity '" + entity + "'"));
            }
            foreach (var declaration in feature.Events)
            {
                Type(declaration.Name + "Event", declaration.Node, declaration.Name);
                Fields(declaration.Name + "Event", declaration.Node, declaration.Fields, "EventName", "Event", "SourceEntity", "SourceId");
            }
            if (diagnostics.Count != start) invalid.Add(feature);
        }
        return invalid;
    }
}