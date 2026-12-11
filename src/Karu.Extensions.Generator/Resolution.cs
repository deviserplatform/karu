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
    /// <summary>Resolves short and typed fields (<see cref="Field.Unresolved"/>), then snapshot fields (<see cref="Snapshots"/>), across every supplied feature into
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
                    return new Field(field.Name, type.Type, field.Required, field.Node, type.Values, null, computed: field.Computed, hasDefault: field.HasDefault || type.HasDefault);
                if (part && (entities.Contains(qualified) || valueObjects.Contains(qualified)))
                    diagnostics.Add(Errors.Shape(feature.Input, field.Node, where, "value object fields must be scalar or enum"));
                else if (entities.Contains(qualified))
                    return new Field(field.Name, "ref", field.Required, field.Node, Array.Empty<string>(), field.Named, computed: field.Computed, hasDefault: field.HasDefault);
                else if (input && valueObjects.Contains(qualified))
                    diagnostics.Add(Errors.Shape(feature.Input, field.Node, where, "command input fields cannot be value fields"));
                else if (valueObjects.Contains(qualified))
                    return new Field(field.Name, "value", field.Required, field.Node, Array.Empty<string>(), null, field.Named, computed: field.Computed, hasDefault: field.HasDefault);
                else if (field.Named!.IndexOf('.') < 0 && !hasManifest)
                    diagnostics.Add(Errors.Shape(feature.Input, field.Node, where, "unresolved type, entity or value object '" + field.Named
                        + "'; if it is an application type, include app.yaml as AdditionalFiles"));
                else
                    diagnostics.Add(Errors.Shape(feature.Input, field.Node, where, "unresolved type, entity or value object '" + field.Named
                        + "'; include the feature's .app.yaml as AdditionalFiles"));
                return field;
            }
            var valueObjectViews = feature.ValueObjects.Select(v => new ValueObject(v.Name, v.Node, v.Fields.Select(f => Resolve(f, v.Name, true, false)))).ToList();
            var entityViews = feature.Entities.Select(e => e.With(e.Fields.Select(f => Resolve(f, e.Name, false, false)))).ToList();
            var commandViews = feature.Commands.Select(c => c.With(c.Fields.Select(f => Resolve(f, c.Name, false, true)))).ToList();
            result[i] = new Feature(feature.Input, feature.Qualifier, entityViews, feature.Contracts, commandViews, feature.Events, diagnostics, valueObjectViews, feature.Types,
                queries: feature.Queries);
        }
        return RefKeys(Snapshots(result, ct), ct);
    }

    /// <summary>Gives every reference field the key type of its target entity (add-record-keys design D13); features whose
    /// references all point at int-keyed entities are returned as they are.</summary>
    static Feature[] RefKeys(Feature[] files, CancellationToken ct)
    {
        var keys = new Dictionary<string, KeyKind>(StringComparer.Ordinal);
        foreach (var file in files)
            foreach (var entity in file.Entities)
                if (entity.Key != KeyKind.Int && !keys.ContainsKey(file.Qualifier + "." + entity.Name)) keys.Add(file.Qualifier + "." + entity.Name, entity.Key);
        if (keys.Count == 0) return files;
        var result = new Feature[files.Length];
        for (var i = 0; i < files.Length; i++)
        {
            ct.ThrowIfCancellationRequested();
            var feature = files[i];
            Field Keyed(Field field) => field.Type == "ref" && field.Reference != null && keys.TryGetValue(Projection.Qualified(feature, field.Reference), out var kind)
                ? field.WithRefKey(kind) : field;
            bool Points(ImmutableArray<Field> fields) => fields.Any(f => !ReferenceEquals(Keyed(f), f));
            if (!feature.Entities.Any(e => Points(e.Fields)) && !feature.Commands.Any(c => Points(c.Fields)))
            {
                result[i] = feature;
                continue;
            }
            result[i] = new Feature(feature.Input, feature.Qualifier, feature.Entities.Select(e => e.With(e.Fields.Select(Keyed))).ToList(), feature.Contracts,
                feature.Commands.Select(c => c.With(c.Fields.Select(Keyed))).ToList(), feature.Events, feature.Diagnostics, feature.ValueObjects, feature.Types,
                queries: feature.Queries);
        }
        return result;
    }

    /// <summary>
    /// Resolves snapshot fields (add-reference-snapshot design D8) across the features: each takes the C# type of the field
    /// at the end of its path (followed through references of any feature, and through snapshots of snapshots), required
    /// when every step is, and the source's enum when the source is an enum, so both share one enum type. A snapshot that
    /// does not resolve is left out and emits nothing; the model loader reports it (KARU339).
    /// </summary>
    static Feature[] Snapshots(Feature[] files, CancellationToken ct)
    {
        if (!files.Any(f => f.Entities.Any(e => e.Fields.Any(x => x.Type == Field.SnapshotType)))) return files;
        var features = files.GroupBy(f => f.Qualifier, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        var done = new Dictionary<string, Field?>(StringComparer.Ordinal);
        var visiting = new HashSet<string>(StringComparer.Ordinal);

        (Feature, Entity)? EntityOf(Feature from, string name)
        {
            var qualified = Projection.Qualified(from, name).Split('.');
            return qualified.Length == 2 && features.TryGetValue(qualified[0], out var f) && f.Entities.FirstOrDefault(e => e.Name == qualified[1]) is { } e
                ? (f, e) : null;
        }

        Field Copy(Field field, Field source, Feature sourceFeature, string sourceOwner, bool required) =>
            new Field(field.Name, source.Type, required, field.Node, source.Values, null, snapshot: field.Snapshot,
                enumType: source.Type != "enum" ? null : source.EnumType ?? "global::Karu.Generated." + Projection.Identifier(sourceFeature.Qualifier)
                    + "." + Projection.Identifier(sourceOwner + Projection.Property(source.Name)));

        Field? Resolve(Feature feature, Entity entity, Field field)
        {
            ct.ThrowIfCancellationRequested();
            var key = feature.Qualifier + "." + entity.Name + "." + field.Name;
            if (done.TryGetValue(key, out var ready)) return ready;
            if (!visiting.Add(key)) return null;   // a cycle: KARU339
            var resolved = Walk(feature, entity, field);
            visiting.Remove(key);
            done[key] = resolved;
            return resolved;
        }

        Field? Walk(Feature feature, Entity entity, Field field)
        {
            var segments = field.Snapshot!.Split('.');
            if (segments.Length < 2) return null;
            var (f, e) = (feature, entity);
            var required = true;
            for (var i = 0; i < segments.Length; i++)
            {
                var last = i == segments.Length - 1;
                var step = e.Fields.FirstOrDefault(x => x.Name == segments[i]);
                if (step == null) return null;
                switch (step.Type)
                {
                    case Field.SnapshotType:
                        if (!last || Resolve(f, e, step) is not { } inner) return null;
                        return new Field(field.Name, inner.Type, required && inner.Required, field.Node, inner.Values, null, snapshot: field.Snapshot, enumType: inner.EnumType);
                    case "ref":
                        if (last || step.Reference == null || EntityOf(f, step.Reference) is not { } target) return null;
                        required &= step.Required;
                        (f, e) = target;
                        continue;
                    case "value":
                        if (i != segments.Length - 2 || step.ValueObject == null) return null;
                        var qualified = Projection.Qualified(f, step.ValueObject).Split('.');
                        if (qualified.Length != 2 || !features.TryGetValue(qualified[0], out var owner)
                            || owner.ValueObjects.FirstOrDefault(v => v.Name == qualified[1]) is not { } valueObject
                            || valueObject.Fields.FirstOrDefault(p => p.Name == segments[i + 1]) is not { } part
                            || part.Type is "ref" or "value" or Field.Unresolved or Field.SnapshotType)
                            return null;
                        return Copy(field, part, owner, valueObject.Name + "Value", required && step.Required && part.Required);
                    case Field.Unresolved:
                        return null;
                    default:
                        return last ? Copy(field, step, f, e.Name, required && step.Required) : null;
                }
            }
            return null;
        }

        var result = new Feature[files.Length];
        for (var i = 0; i < files.Length; i++)
        {
            var feature = files[i];
            if (!feature.Entities.Any(e => e.Fields.Any(x => x.Type == Field.SnapshotType)))
            {
                result[i] = feature;
                continue;
            }
            var entities = feature.Entities.Select(e => e.With(
                e.Fields.Select(x => x.Type == Field.SnapshotType ? Resolve(feature, e, x) : x).OfType<Field>())).ToList();
            result[i] = new Feature(feature.Input, feature.Qualifier, entities, feature.Contracts, feature.Commands, feature.Events, feature.Diagnostics,
                feature.ValueObjects, feature.Types, queries: feature.Queries);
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
        var qualifiers = new HashSet<string>(files.Select(f => f.Qualifier), StringComparer.Ordinal);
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
                    // A snapshot of an enum shares its source's enum (add-reference-snapshot D8).
                    if (field.Type == "enum" && field.EnumType == null) Type(owner + property, field.Node, owner + "." + field.Name);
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
                // A data target in a feature that is not supplied has no typed call (add-typed-handler-data design D7).
                foreach (var target in contract.DataQueries.Concat(contract.DataCreates).Concat(contract.DataCommands))
                {
                    var parts = target.Name.Split('.');
                    if (parts.Length == 2 && !qualifiers.Contains(parts[0]))
                        diagnostics.Add(Errors.Shape(feature.Input, target.Node, feature.Qualifier + "." + contract.Name, "data target '" + target.Name
                            + "' is in feature '" + parts[0] + "', which is not supplied; include that feature's .app.yaml as AdditionalFiles"));
                }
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

    /// <summary>
    /// The typed handler data calls of every valid feature (add-typed-handler-data design D1 and D7): each query, root
    /// entity and custom command named in a <c>data:</c> list of a valid feature's command handler, once, under the
    /// feature that declares it, in that feature's declaration order (queries, then creates, then commands). A target that
    /// does not resolve, or that handler data cannot use (a query with <c>sql:</c> or without <c>id</c>, or whose
    /// <c>from</c> or parameters do not resolve; a child entity; a standard or collection command), gets no call: the
    /// model loader reports those (<c>HandlerDataRules</c>). Each call keeps the first <c>data:</c> entry naming it.
    /// </summary>
    internal static Dictionary<Feature, List<DataCall>> DataCalls(IReadOnlyList<Feature> files, HashSet<Feature> invalid, CancellationToken ct)
    {
        var valid = files.Where(f => !invalid.Contains(f)).ToArray();
        var features = valid.GroupBy(f => f.Qualifier, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        var entries = new Dictionary<string, (Feature Declarer, DataTarget Entry, int Order)>(StringComparer.Ordinal);
        foreach (var feature in valid)
            foreach (var contract in feature.Contracts.Where(c => c.Kind == "commandHandler"))
                foreach (var (kind, list) in new[] { (DataKind.Query, contract.DataQueries), (DataKind.Create, contract.DataCreates), (DataKind.Command, contract.DataCommands) })
                    foreach (var target in list)
                    {
                        ct.ThrowIfCancellationRequested();
                        var key = kind + ":" + Projection.Qualified(feature, target.Name);
                        if (!entries.ContainsKey(key)) entries.Add(key, (feature, target, entries.Count));
                    }
        var keys = new Dictionary<string, KeyKind>(StringComparer.Ordinal);
        foreach (var file in files)
            foreach (var entity in file.Entities)
                if (!keys.ContainsKey(file.Qualifier + "." + entity.Name)) keys.Add(file.Qualifier + "." + entity.Name, entity.Key);
        var result = new Dictionary<Feature, List<DataCall>>();
        foreach (var feature in valid)
        {
            var calls = new List<DataCall>();
            bool Declared(DataKind kind, string name, out (Feature Declarer, DataTarget Entry, int Order) entry) =>
                entries.TryGetValue(kind + ":" + feature.Qualifier + "." + name, out entry);
            foreach (var query in feature.Queries)
            {
                if (!Declared(DataKind.Query, query.Name, out var entry) || query.IsSql || !query.SelectsId || query.Params.Any(p => p.Type == null)) continue;
                var from = Projection.Qualified(feature, query.From).Split('.');
                if (from.Length != 2 || !features.TryGetValue(from[0], out var owner) || owner.Entities.All(e => e.Name != from[1])) continue;
                calls.Add(new DataCall(DataKind.Query, feature, query.Name, entry.Declarer, entry.Entry, entry.Order) { Query = query, From = owner.Qualifier + "." + from[1], Keys = keys });
            }
            var children = new HashSet<string>(feature.Entities.SelectMany(e => e.Children)
                .Select(c => c.Entity.IndexOf('.') < 0 ? c.Entity : c.Entity.StartsWith(feature.Qualifier + ".", StringComparison.Ordinal) ? c.Entity.Substring(feature.Qualifier.Length + 1) : ""),
                StringComparer.Ordinal);
            foreach (var entity in feature.Entities)
                if (Declared(DataKind.Create, entity.Name, out var entry) && !children.Contains(entity.Name))
                    calls.Add(new DataCall(DataKind.Create, feature, entity.Name, entry.Declarer, entry.Entry, entry.Order) { Entity = entity, Keys = keys });
            foreach (var command in feature.Commands)
                if (Declared(DataKind.Command, command.Name, out var entry) && command.IsCustom && !command.IsCollection)
                    calls.Add(new DataCall(DataKind.Command, feature, command.Name, entry.Declarer, entry.Entry, entry.Order) { Command = command, Keys = keys });
            if (calls.Count != 0) result.Add(feature, calls);
        }
        return result;
    }
}

internal enum DataKind { Query, Create, Command }

/// <summary>One typed handler data call: a target of <see cref="Feature"/> and the first <c>data:</c> entry naming it.</summary>
internal sealed class DataCall
{
    internal DataCall(DataKind kind, Feature feature, string name, Feature declarer, DataTarget entry, int order)
    { Kind = kind; Feature = feature; Name = name; Declarer = declarer; Entry = entry; Order = order; }
    /// <summary>The position of <see cref="Entry"/> among all <c>data:</c> entries: a later one is "the second" of a collision.</summary>
    internal int Order { get; }
    internal DataKind Kind { get; }
    internal Feature Feature { get; }
    internal string Name { get; }
    internal Feature Declarer { get; }
    internal DataTarget Entry { get; }
    internal Query? Query { get; set; }
    /// <summary>A query's <c>from</c> entity, qualified.</summary>
    internal string? From { get; set; }
    internal Entity? Entity { get; set; }
    internal Command? Command { get; set; }
    /// <summary>The key type of every entity of the supplied features, by qualified name.</summary>
    internal IReadOnlyDictionary<string, KeyKind> Keys { get; set; } = new Dictionary<string, KeyKind>();
    /// <summary>The key type of the entity <paramref name="name"/> (as written in this call's feature); int when it is unknown.</summary>
    internal KeyKind KeyOf(string name) => Keys.TryGetValue(Projection.Qualified(Feature, name), out var kind) ? kind : KeyKind.Int;
}
