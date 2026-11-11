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