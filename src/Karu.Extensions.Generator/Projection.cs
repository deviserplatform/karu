using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using Karu.Shared;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;

namespace Karu.Extensions.Generator;

// Immutable input identity makes replacing an AdditionalText with identical contents cache the parse step.
internal sealed class ModelInput : IEquatable<ModelInput>
{
    internal ModelInput(string path, string? text) { Path = path; Text = text; }
    internal string Path { get; }
    internal string? Text { get; }
    public bool Equals(ModelInput? other) => other != null && Path == other.Path && Text == other.Text;
    public override bool Equals(object? other) => Equals(other as ModelInput);
    public override int GetHashCode() => Path.GetHashCode() ^ (Text?.GetHashCode() ?? 0);
}

// Cached projections expose immutable collections; only Parse owns mutable builders.
internal sealed class Feature : IEquatable<Feature>
{
    internal Feature(ModelInput input, string qualifier, IEnumerable<Entity> entities, IEnumerable<Contract> contracts,
        IEnumerable<Command> commands, IEnumerable<Event> events, IEnumerable<Diagnostic> diagnostics, IEnumerable<ValueObject>? valueObjects = null,
        IEnumerable<NamedType>? types = null, bool manifest = false, IEnumerable<Query>? queries = null)
    {
        IsManifest = manifest;
        Queries = (queries ?? Array.Empty<Query>()).ToImmutableArray();
        Input = input; Qualifier = qualifier; Entities = entities.ToImmutableArray(); Contracts = contracts.ToImmutableArray(); Commands = commands.ToImmutableArray(); Events = events.ToImmutableArray();
        Diagnostics = diagnostics.ToImmutableArray();
        ValueObjects = (valueObjects ?? Array.Empty<ValueObject>()).ToImmutableArray();
        Types = (types ?? Array.Empty<NamedType>()).ToImmutableArray();
    }
    internal ModelInput Input { get; }
    internal string Qualifier { get; }
    internal ImmutableArray<Entity> Entities { get; }
    internal ImmutableArray<Contract> Contracts { get; }
    internal ImmutableArray<Command> Commands { get; }
    internal ImmutableArray<Event> Events { get; }
    internal ImmutableArray<Diagnostic> Diagnostics { get; }
    internal ImmutableArray<ValueObject> ValueObjects { get; }
    /// <summary>The feature's <c>types:</c> (add-field-types design D1).</summary>
    internal ImmutableArray<NamedType> Types { get; }
    /// <summary>The feature's YAML <c>queries:</c>, as handler data targets (add-typed-handler-data design D7).</summary>
    internal ImmutableArray<Query> Queries { get; }
    /// <summary>True for the application manifest <c>app.yaml</c>: it holds only the application types
    /// (add-model-format design D5) and generates nothing itself.</summary>
    internal bool IsManifest { get; }
    public bool Equals(Feature? other) => other != null && Input.Equals(other.Input);
    public override bool Equals(object? other) => Equals(other as Feature);
    public override int GetHashCode() => Input.GetHashCode();
}

/// <summary>The type of a record key, as the model's <c>id:</c> declares it (add-record-keys design D7).</summary>
internal enum KeyKind { Int, Uuid, String }

internal sealed class Entity
{
    internal Entity(string name, ModelYamlNode node, IEnumerable<Field> fields, string? ownerField = null, IEnumerable<ChildCollection>? children = null, KeyKind key = KeyKind.Int, bool keyAssigned = false)
    {
        Name = name; Node = node; Fields = fields.ToImmutableArray(); OwnerField = ownerField;
        Children = (children ?? Array.Empty<ChildCollection>()).ToImmutableArray();
        Key = key; KeyAssigned = keyAssigned;
    }
    /// <summary>The key type of <c>id:</c>: int when it is absent, unreadable or <c>int</c> (the same reading as the model builder's <c>KeyDeclaration.Read</c>).</summary>
    internal KeyKind Key { get; }
    /// <summary>True for <c>id: { assigned: true }</c>: the caller supplies the key when it creates the record.</summary>
    internal bool KeyAssigned { get; }
    internal string Name { get; }
    internal ModelYamlNode Node { get; }
    internal ImmutableArray<Field> Fields { get; }
    /// <summary>The field of <c>ownership: { field }</c> (ADR-0031), which trusted code may supply on create; null otherwise.</summary>
    internal string? OwnerField { get; }
    /// <summary>The entity's <c>children:</c> collections, in declaration order.</summary>
    internal ImmutableArray<ChildCollection> Children { get; }
    /// <summary>The same entity with other fields (resolution never changes the rest).</summary>
    internal Entity With(IEnumerable<Field> fields) => new Entity(Name, Node, fields, OwnerField, Children, Key, KeyAssigned);
}

/// <summary>A collection of an aggregate root: its name and the child entity as written (a local name, or qualified with
/// the root's own feature).</summary>
internal sealed class ChildCollection
{
    internal ChildCollection(string name, ModelYamlNode node, string entity) { Name = name; Node = node; Entity = entity; }
    internal string Name { get; }
    internal ModelYamlNode Node { get; }
    internal string Entity { get; }
}

internal sealed class Field
{
    internal Field(string name, string type, bool required, ModelYamlNode node, IEnumerable<string> values, string? reference, string? valueObject = null, string? named = null,
        string? snapshot = null, string? enumType = null, bool computed = false, bool hasDefault = false, KeyKind refKey = KeyKind.Int)
    {
        RefKey = refKey;
        Name = name; Type = type; Required = required; Node = node; Values = values.ToImmutableArray(); Reference = reference; ValueObject = valueObject; Named = named;
        Snapshot = snapshot; EnumType = enumType; Computed = computed; HasDefault = hasDefault;
    }
    /// <summary>The key type of the entity a reference field points at, known once <see cref="Resolution.Expand"/> has seen every feature; int otherwise.</summary>
    internal KeyKind RefKey { get; }
    /// <summary>The same field pointing at an entity with another key type.</summary>
    internal Field WithRefKey(KeyKind refKey) => new Field(Name, Type, Required, Node, Values, Reference, ValueObject, Named, Snapshot, EnumType, Computed, HasDefault, refKey);
    /// <summary>A computed field (<c>computed:</c>): never written by a caller.</summary>
    internal bool Computed { get; }
    /// <summary>The field, or its named type, has a <c>default</c>: a caller may leave it out.</summary>
    internal bool HasDefault { get; }
    /// <summary>The <see cref="Type"/> of a short or typed field before <see cref="Resolution.Expand"/> resolves it.</summary>
    internal const string Unresolved = "named";
    /// <summary>The <see cref="Type"/> of a snapshot field before <see cref="Resolution.Expand"/> resolves its path
    /// (add-reference-snapshot design D8).</summary>
    internal const string SnapshotType = "snapshot";
    /// <summary>A snapshot field: its path as written (<c>product.category.taxClass</c>), kept once it is resolved; null otherwise.</summary>
    internal string? Snapshot { get; }
    /// <summary>A resolved snapshot of an enum field: the source field's generated enum
    /// (<c>global::Karu.Generated.Catalogue.CategoryTaxClass</c>), which the snapshot shares instead of getting its own.</summary>
    internal string? EnumType { get; }
    internal string Name { get; }
    internal string Type { get; }
    internal bool Required { get; }
    internal ModelYamlNode Node { get; }
    internal ImmutableArray<string> Values { get; }
    internal string? Reference { get; }
    /// <summary>A value field (<c>type</c> "value"): the value object as written, qualified or not.</summary>
    internal string? ValueObject { get; }
    /// <summary>A short or typed field (<c>type</c> <see cref="Unresolved"/>): the type, entity or value object name as
    /// written, qualified or not (add-field-types design D6).</summary>
    internal string? Named { get; }
}

/// <summary>A feature's <c>types:</c> entry: a built-in type (an enum with its values) that fields name.</summary>
internal sealed class NamedType
{
    internal NamedType(string name, ModelYamlNode node, string type, IEnumerable<string> values, bool hasDefault = false)
    { Name = name; Node = node; Type = type; Values = values.ToImmutableArray(); HasDefault = hasDefault; }
    internal bool HasDefault { get; }
    internal string Name { get; }
    internal ModelYamlNode Node { get; }
    internal string Type { get; }
    internal ImmutableArray<string> Values { get; }
}

/// <summary>A feature's <c>valueObjects:</c> entry: its parts are scalar or enum fields.</summary>
internal sealed class ValueObject
{
    internal ValueObject(string name, ModelYamlNode node, IEnumerable<Field> fields) { Name = name; Node = node; Fields = fields.ToImmutableArray(); }
    internal string Name { get; }
    internal ModelYamlNode Node { get; }
    internal ImmutableArray<Field> Fields { get; }
}

internal sealed class Generation
{
    internal SortedDictionary<string, string> Sources { get; } = new SortedDictionary<string, string>(StringComparer.Ordinal);
    internal List<Diagnostic> Diagnostics { get; } = new List<Diagnostic>();
}

internal sealed class Command
{
    internal Command(string name, string entity, string handler, ModelYamlNode node, ModelYamlNode? entityNode, ModelYamlNode? handlerNode, IEnumerable<Field> fields,
        bool custom = true, bool collection = false)
    {
        Name = name; Entity = entity; Handler = handler; Node = node; EntityNode = entityNode; HandlerNode = handlerNode; Fields = fields.ToImmutableArray();
        IsCustom = custom; IsCollection = collection;
    }
    /// <summary>A custom command: no <c>kind</c> (create, update and delete are standard commands).</summary>
    internal bool IsCustom { get; }
    /// <summary>A collection command (<c>collection:</c>, ADR-0033): its input is a collection item, not its <c>input:</c> fields.</summary>
    internal bool IsCollection { get; }
    /// <summary>The same command with other fields (resolution never changes the rest).</summary>
    internal Command With(IEnumerable<Field> fields) => new Command(Name, Entity, Handler, Node, EntityNode, HandlerNode, fields, IsCustom, IsCollection);
    internal string Name { get; }
    internal string Entity { get; }
    internal string Handler { get; }
    internal ModelYamlNode Node { get; }
    internal ModelYamlNode? EntityNode { get; }
    internal ModelYamlNode? HandlerNode { get; }
    internal ImmutableArray<Field> Fields { get; }
}
internal sealed class Event
{
    internal Event(string name, ModelYamlNode node, IEnumerable<Field> fields) { Name = name; Node = node; Fields = fields.ToImmutableArray(); }
    internal string Name { get; }
    internal ModelYamlNode Node { get; }
    internal ImmutableArray<Field> Fields { get; }
}

internal sealed class Contract
{
    internal Contract(string name, string kind, string input, string output, ModelYamlNode node, ModelYamlNode? inputNode, IEnumerable<string>? uses = null,
        bool hasData = false, IEnumerable<DataTarget>? queries = null, IEnumerable<DataTarget>? creates = null, IEnumerable<DataTarget>? commands = null)
    {
        Name = name; Kind = kind; Input = input; Output = output; Node = node; InputNode = inputNode; Uses = (uses ?? Enumerable.Empty<string>()).ToImmutableArray();
        HasData = hasData;
        DataQueries = (queries ?? Array.Empty<DataTarget>()).ToImmutableArray();
        DataCreates = (creates ?? Array.Empty<DataTarget>()).ToImmutableArray();
        DataCommands = (commands ?? Array.Empty<DataTarget>()).ToImmutableArray();
    }
    /// <summary>The contract declares <c>data:</c>, so its typed handler takes a context.</summary>
    internal bool HasData { get; }
    /// <summary>The <c>data: { queries }</c> entries, as written (local or qualified).</summary>
    internal ImmutableArray<DataTarget> DataQueries { get; }
    /// <summary>The <c>data: { creates }</c> entries, as written.</summary>
    internal ImmutableArray<DataTarget> DataCreates { get; }
    /// <summary>The <c>data: { commands }</c> entries, as written.</summary>
    internal ImmutableArray<DataTarget> DataCommands { get; }
    internal ImmutableArray<string> Uses { get; }
    internal string Name { get; }
    internal string Kind { get; }
    internal string Input { get; }
    internal string Output { get; }
    internal ModelYamlNode Node { get; }
    internal ModelYamlNode? InputNode { get; }
}

/// <summary>One entry of a <c>data:</c> list: the target as written and its node.</summary>
internal sealed class DataTarget
{
    internal DataTarget(string name, ModelYamlNode node) { Name = name; Node = node; }
    internal string Name { get; }
    internal ModelYamlNode Node { get; }
}

/// <summary>A feature's <c>queries:</c> entry, as far as typed handler data needs it (add-typed-handler-data design D7).</summary>
internal sealed class Query
{
    internal Query(string name, ModelYamlNode node, string from, IEnumerable<QueryParam> parameters, bool selectsId, bool sql)
    { Name = name; Node = node; From = from; Params = parameters.ToImmutableArray(); SelectsId = selectsId; IsSql = sql; }
    internal string Name { get; }
    internal ModelYamlNode Node { get; }
    /// <summary>The <c>from</c> entity as written; empty when missing.</summary>
    internal string From { get; }
    /// <summary>The <c>params</c> in declaration order; null <see cref="QueryParam.Type"/> for one the generator cannot type.</summary>
    internal ImmutableArray<QueryParam> Params { get; }
    /// <summary><c>select</c> lists <c>id</c>, as a handler data query must.</summary>
    internal bool SelectsId { get; }
    /// <summary>An SQL query (<c>sql:</c>), which handler data cannot run.</summary>
    internal bool IsSql { get; }
}

/// <summary>A query parameter: <c>type</c> a built-in scalar type, or "ref" with the entity of <c>ref:</c>.</summary>
internal sealed class QueryParam
{
    internal QueryParam(string name, ModelYamlNode node, string? type, string? reference, bool required)
    { Name = name; Node = node; Type = type; Reference = reference; Required = required; }
    internal string Name { get; }
    internal ModelYamlNode Node { get; }
    /// <summary>string, int, decimal, bool, date, datetime or ref; null for a declaration the model loader refuses.</summary>
    internal string? Type { get; }
    internal string? Reference { get; }
    internal bool Required { get; }
}

internal static class Projection
{
    sealed class Builder
    {
        internal Builder(ModelInput input, string qualifier, bool manifest = false) { Input = input; Qualifier = qualifier; Manifest = manifest; }
        internal bool Manifest { get; }
        internal ModelInput Input { get; }
        internal string Qualifier { get; }
        internal List<Entity> Entities { get; } = new List<Entity>();
        internal List<Contract> Contracts { get; } = new List<Contract>();
        internal List<Command> Commands { get; } = new List<Command>();
        internal List<Event> Events { get; } = new List<Event>();
        internal List<ValueObject> ValueObjects { get; } = new List<ValueObject>();
        internal List<NamedType> Types { get; } = new List<NamedType>();
        internal List<Query> Queries { get; } = new List<Query>();
        internal List<Diagnostic> Diagnostics { get; } = new List<Diagnostic>();
        internal Feature Build() => new Feature(Input, Qualifier, Entities, Contracts, Commands, Events, Diagnostics, ValueObjects, Types, Manifest, Queries);
    }
    static readonly Regex Words = new Regex("(?<=[a-z0-9])(?=[A-Z])|(?<=[A-Z])(?=[A-Z][a-z])|[-_ ]+");
    internal static string Qualifier(string name) => string.Concat(Words.Split(name).Where(w => w.Length > 0)
        .Select(w => char.ToUpperInvariant(w[0]) + w.Substring(1).ToLowerInvariant()));
    internal static string Property(string name) => name.Length == 0 ? name : char.ToUpperInvariant(name[0]) + name.Substring(1);
    internal static string Identifier(string name) => SyntaxFacts.GetKeywordKind(name) != SyntaxKind.None
        || SyntaxFacts.GetContextualKeywordKind(name) != SyntaxKind.None ? "@" + name : name;
    internal static string Literal(string text) => SymbolDisplay.FormatLiteral(text, true);
    internal static ModelYamlNode? Find(ModelYamlNode node, string key) => node.Entries.FirstOrDefault(e => e.Key.Value == key).Value;

    internal static Feature Parse(ModelInput input, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var filename = Path.GetFileName(input.Path);
        var manifest = IsManifestFile(input.Path);
        var feature = manifest ? new Builder(input, "", true) : new Builder(input, Qualifier(filename.Substring(0, filename.Length - ".app.yaml".Length)));
        if (input.Text == null)
        {
            feature.Diagnostics.Add(Errors.Yaml(input, null, "additional file text is unavailable"));
            return feature.Build();
        }
        var parsed = ModelYamlReader.Parse(input.Text, input.Path);
        ct.ThrowIfCancellationRequested();
        foreach (var d in parsed.Diagnostics)
            feature.Diagnostics.Add(Errors.Yaml(input, new ModelYamlNode { Line = d.Line, Column = d.Column }, d.Code + ": " + d.Message));
        if (parsed.Root == null || feature.Diagnostics.Count != 0) return feature.Build();
        if (!Map(feature, parsed.Root, manifest ? "app.yaml" : feature.Qualifier)) return feature.Build();
        if (manifest)
        {
            ReadTypes(feature, parsed.Root, "app.yaml", ct);
            return feature.Build();
        }
        if (!ValidIdentifier(feature.Qualifier))
            feature.Diagnostics.Add(Errors.Shape(input, parsed.Root, feature.Qualifier, "feature name is not a C# identifier"));
        ReadTypes(feature, parsed.Root, feature.Qualifier, ct);
        var valueObjects = Find(parsed.Root, "valueObjects");
        if (valueObjects != null && Map(feature, valueObjects, feature.Qualifier + ".valueObjects")) foreach (var entry in valueObjects.Entries)
        {
            ct.ThrowIfCancellationRequested();
            if (!Name(feature, entry.Key, feature.Qualifier) || !Map(feature, entry.Value, feature.Qualifier + "." + entry.Key.Value)) continue;
            var parts = ReadFields(feature, entry.Key.Value + "Value", feature.Qualifier + "." + entry.Key.Value, Find(entry.Value, "fields"), false, ct, valueObjectPart: true);
            feature.ValueObjects.Add(new ValueObject(entry.Key.Value, entry.Key, parts));
        }
        var entities = Find(parsed.Root, "entities");
        if (entities != null && Map(feature, entities, feature.Qualifier + ".entities")) foreach (var entry in entities.Entries)
        {
            ct.ThrowIfCancellationRequested();
            if (!Name(feature, entry.Key, feature.Qualifier) || !Map(feature, entry.Value, feature.Qualifier + "." + entry.Key.Value)) continue;
            var entityName = entry.Key.Value;
            var entityFields = ReadFields(feature, entityName, feature.Qualifier + "." + entityName, Find(entry.Value, "fields"), false, ct);
            // Ownership and children only shape typed handler data writes; the model loader checks them.
            var ownerField = Find(entry.Value, "ownership") is { Kind: ModelYamlNodeKind.Mapping } ownership
                && Find(ownership, "field") is { Kind: ModelYamlNodeKind.Scalar } owner && owner.Value.Length != 0 ? owner.Value : null;
            var children = new List<ChildCollection>();
            if (Find(entry.Value, "children") is { Kind: ModelYamlNodeKind.Mapping } collections)
                foreach (var collection in collections.Entries)
                {
                    var child = collection.Value.Kind == ModelYamlNodeKind.Mapping ? Find(collection.Value, "entity") : collection.Value;
                    if (collection.Key.Kind == ModelYamlNodeKind.Scalar && child is { Kind: ModelYamlNodeKind.Scalar } && child.Value.Length != 0)
                        children.Add(new ChildCollection(collection.Key.Value, collection.Key, child.Value));
                }
            var (key, keyAssigned) = ReadKey(entry.Value);
            feature.Entities.Add(new Entity(entityName, entry.Key, entityFields, ownerField, children, key, keyAssigned));
        }
        var contracts = Find(parsed.Root, "contracts");
        if (contracts != null && Map(feature, contracts, feature.Qualifier + ".contracts")) foreach (var entry in contracts.Entries)
        {
            ct.ThrowIfCancellationRequested();
            var qualified = feature.Qualifier + "." + entry.Key.Value;
            if (!Name(feature, entry.Key, qualified) || !Map(feature, entry.Value, qualified)) continue;
            var kind = Find(entry.Value, "kind");
            var entityInput = Find(entry.Value, "input");
            var output = Find(entry.Value, "output");
            if (kind == null || kind.Kind != ModelYamlNodeKind.Scalar || (kind.Value != "calculation" && kind.Value != "rule" && kind.Value != "commandHandler" && kind.Value != "eventHandler" && kind.Value != "approverResolver" && kind.Value != "rowFilter"))
            {
                feature.Diagnostics.Add(Errors.Shape(input, kind ?? entry.Key, qualified, "unsupported contract kind"));
                continue;
            }
            if (kind.Value == "eventHandler") entityInput = Find(entry.Value, "event");
            if (kind.Value == "rowFilter") entityInput = Find(entry.Value, "entity");
            if (kind.Value == "eventHandler" && (entityInput == null || entityInput.Kind != ModelYamlNodeKind.Scalar || entityInput.Value.Length == 0))
                feature.Diagnostics.Add(Errors.Shape(input, entityInput ?? entry.Key, qualified, "event must name the declared event; supply its feature's .app.yaml as AdditionalFiles"));
            if (kind.Value != "eventHandler" && (entityInput == null || entityInput.Kind != ModelYamlNodeKind.Scalar || entityInput.Value.Length == 0))
                feature.Diagnostics.Add(Errors.Shape(input, entityInput ?? entry.Key, qualified, kind.Value == "rowFilter" ? "entity must name an entity" : "input must name an entity"));
            if (kind.Value == "calculation" && (output == null || output.Kind != ModelYamlNodeKind.Scalar || Emission.ScalarType(output.Value) == null || output.Value == "ref"))
                feature.Diagnostics.Add(Errors.Shape(input, output ?? entry.Key, qualified, "calculation output must be string, int, decimal, bool, date or datetime"));
            if (kind.Value != "calculation" && output != null)
                feature.Diagnostics.Add(Errors.Shape(input, output, qualified, "only calculations have an output"));
            var uses = kind.Value == "commandHandler" ? Find(entry.Value, "uses") : null;
            var usedPorts = uses != null && uses.Kind == ModelYamlNodeKind.Sequence
                ? uses.Items.Where(item => item.Kind == ModelYamlNodeKind.Scalar && item.Value.Length != 0).Select(item => item.Value).ToArray()
                : new string[0];
            var data = Find(entry.Value, "data");
            DataTarget[] Targets(string key) => kind.Value == "commandHandler" && data != null && data.Kind == ModelYamlNodeKind.Mapping
                && Find(data, key) is { Kind: ModelYamlNodeKind.Sequence } list
                ? list.Items.Where(item => item.Kind == ModelYamlNodeKind.Scalar && item.Value.Length != 0).Select(item => new DataTarget(item.Value, item)).ToArray()
                : new DataTarget[0];
            feature.Contracts.Add(new Contract(entry.Key.Value, kind.Value, entityInput?.Value ?? "", output?.Value ?? "", entry.Key, entityInput, usedPorts,
                data != null, Targets("queries"), Targets("creates"), Targets("commands")));
        }
        var declarations = Find(parsed.Root, "commands");
        if (declarations != null && Map(feature, declarations, feature.Qualifier + ".commands")) foreach (var entry in declarations.Entries)
        {
            ct.ThrowIfCancellationRequested();
            if (!Name(feature, entry.Key, feature.Qualifier) || !Map(feature, entry.Value, feature.Qualifier + "." + entry.Key.Value)) continue;
            var qualified = feature.Qualifier + "." + entry.Key.Value;
            var entity = Find(entry.Value, "on");
            var kind = Find(entry.Value, "kind");
            var handler = Find(entry.Value, "handler");
            if (entity == null || entity.Kind != ModelYamlNodeKind.Scalar || entity.Value.Length == 0)
                feature.Diagnostics.Add(Errors.Shape(input, entity ?? entry.Key, qualified, "on must name an entity"));
            if (kind != null && (kind.Kind != ModelYamlNodeKind.Scalar || (kind.Value != "create" && kind.Value != "update" && kind.Value != "delete")))
                feature.Diagnostics.Add(Errors.Shape(input, kind, qualified, "explicit command kind must be create, update or delete; omit kind for custom commands"));
            if (handler != null && (handler.Kind != ModelYamlNodeKind.Scalar || handler.Value.Length == 0))
                feature.Diagnostics.Add(Errors.Shape(input, handler, qualified, "handler must name a commandHandler contract"));
            var commandInput = Find(entry.Value, "input");
            if (kind != null && commandInput != null)
                feature.Diagnostics.Add(Errors.Shape(input, commandInput, qualified, "an explicit standard command declares no input fields"));
            var fields = ReadFields(feature, entry.Key.Value + "Input", qualified, commandInput, true, ct);
            feature.Commands.Add(new Command(entry.Key.Value, entity?.Value ?? "", handler?.Value ?? "", entry.Key, entity, handler, fields,
                kind == null, Find(entry.Value, "collection") != null));
        }
        declarations = Find(parsed.Root, "events");
        if (declarations != null && Map(feature, declarations, feature.Qualifier + ".events")) foreach (var entry in declarations.Entries)
        {
            ct.ThrowIfCancellationRequested();
            var qualified = feature.Qualifier + "." + entry.Key.Value;
            if (!Name(feature, entry.Key, qualified) || !Map(feature, entry.Value, qualified)) continue;
            var fields = new List<Field>();
            var map = Find(entry.Value, "fields");
            if (map != null && Map(feature, map, qualified + ".fields")) foreach (var pair in map.Entries)
            {
                if (!Name(feature, pair.Key, qualified)) continue;
                var type = pair.Value.Value;
                if (pair.Value.Kind != ModelYamlNodeKind.Scalar || Emission.ScalarType(type) == null || type == "ref")
                { feature.Diagnostics.Add(Errors.Shape(input, pair.Value, qualified + "." + pair.Key.Value, "event fields must name a scalar type")); continue; }
                fields.Add(new Field(pair.Key.Value, type, false, pair.Key, Array.Empty<string>(), null));
            }
            feature.Events.Add(new Event(entry.Key.Value, entry.Key, fields));
        }
        ReadQueries(feature, Find(parsed.Root, "queries"), ct);
        return feature.Build();
    }

    /// <summary>The key type and assignment of an entity body's <c>id:</c>, read as <c>KeyDeclaration.Read</c> of the model builder
    /// does: a scalar <c>int</c>, <c>uuid</c> or <c>string</c> (not assigned), or a mapping whose <c>type</c> is one of them, with
    /// <c>assigned</c> true when it is a YAML boolean true; anything else is the default, an int the database generates.</summary>
    internal static (KeyKind Type, bool Assigned) ReadKey(ModelYamlNode body)
    {
        var id = Find(body, "id");
        if (id == null) return (KeyKind.Int, false);
        if (id.Kind == ModelYamlNodeKind.Scalar) return (KeyOf(id.Value) ?? KeyKind.Int, false);
        if (id.Kind != ModelYamlNodeKind.Mapping || Find(id, "type") is not { Kind: ModelYamlNodeKind.Scalar } type || KeyOf(type.Value) is not { } kind) return (KeyKind.Int, false);
        var assigned = Find(id, "assigned") is { Kind: ModelYamlNodeKind.Scalar, ScalarKind: ModelYamlScalarKind.Boolean } flag && flag.Value is "true" or "True" or "TRUE";
        return (kind, assigned);
    }

    static KeyKind? KeyOf(string name) => name switch { "int" => KeyKind.Int, "uuid" => KeyKind.Uuid, "string" => KeyKind.String, _ => null };

    /// <summary>The <c>types:</c> of a feature file, or of <c>app.yaml</c> (<paramref name="owner"/> is then "app.yaml").</summary>
    static void ReadTypes(Builder feature, ModelYamlNode root, string owner, CancellationToken ct)
    {
        var input = feature.Input;
        var types = Find(root, "types");
        if (types == null || !Map(feature, types, owner + ".types")) return;
        foreach (var entry in types.Entries)
        {
            ct.ThrowIfCancellationRequested();
            var qualified = (feature.Manifest ? "" : feature.Qualifier + ".") + entry.Key.Value;
            if (!Name(feature, entry.Key, owner) || !Map(feature, entry.Value, qualified)) continue;
            var typeNode = Find(entry.Value, "type");
            if (typeNode == null || typeNode.Kind != ModelYamlNodeKind.Scalar || (Emission.ScalarType(typeNode.Value) == null && typeNode.Value != "enum") || typeNode.Value == "ref")
            {
                feature.Diagnostics.Add(Errors.Shape(input, typeNode ?? entry.Key, qualified, "a type must name a built-in type"));
                continue;
            }
            var values = new List<string>();
            if (typeNode.Value == "enum")
            {
                var list = Find(entry.Value, "values");
                if (list == null || list.Kind != ModelYamlNodeKind.Sequence || list.Items.Count == 0)
                {
                    feature.Diagnostics.Add(Errors.Shape(input, list ?? entry.Key, qualified, "enum values must be a nonempty sequence"));
                    continue;
                }
                foreach (var value in list.Items) if (Name(feature, value, qualified)) values.Add(value.Value);
            }
            feature.Types.Add(new NamedType(entry.Key.Value, entry.Key, typeNode.Value, values, Find(entry.Value, "default") != null));
        }
    }

    /// <summary>The <c>queries:</c> of a feature (add-typed-handler-data design D7). Nothing here is an error: a query
    /// the generator cannot use gets no typed call, and the model loader reports what is wrong with it.</summary>
    static void ReadQueries(Builder feature, ModelYamlNode? queries, CancellationToken ct)
    {
        if (queries == null || queries.Kind != ModelYamlNodeKind.Mapping) return;
        foreach (var entry in queries.Entries)
        {
            ct.ThrowIfCancellationRequested();
            if (entry.Key.Kind != ModelYamlNodeKind.Scalar || !ValidIdentifier(entry.Key.Value) || entry.Value.Kind != ModelYamlNodeKind.Mapping) continue;
            var from = Find(entry.Value, "from") is { Kind: ModelYamlNodeKind.Scalar } f ? f.Value : "";
            var select = Find(entry.Value, "select");
            var selectsId = select != null && select.Kind == ModelYamlNodeKind.Sequence && select.Items.Any(i => i.Kind == ModelYamlNodeKind.Scalar && i.Value == "id");
            var parameters = new List<QueryParam>();
            if (Find(entry.Value, "params") is { Kind: ModelYamlNodeKind.Mapping } map)
                foreach (var pair in map.Entries)
                {
                    if (pair.Key.Kind != ModelYamlNodeKind.Scalar) continue;
                    var body = pair.Value.Kind == ModelYamlNodeKind.Mapping ? pair.Value : null;
                    var type = body != null ? Find(body, "type") : null;
                    var reference = body != null ? Find(body, "ref") : null;
                    var required = body != null && Find(body, "required") is { } flag && bool.TryParse(flag.Value, out var on) && on;
                    string? typed = null;
                    if (type != null && reference == null && type.Kind == ModelYamlNodeKind.Scalar && Emission.ScalarType(type.Value) != null && type.Value != "ref") typed = type.Value;
                    else if (reference != null && type == null && reference.Kind == ModelYamlNodeKind.Scalar && reference.Value.Length != 0) typed = "ref";
                    parameters.Add(new QueryParam(pair.Key.Value, pair.Key, typed, typed == "ref" ? reference!.Value : null, required));
                }
            feature.Queries.Add(new Query(entry.Key.Value, entry.Key, from, parameters, selectsId, Find(entry.Value, "sql") != null));
        }
    }

    /// <summary>True for the application manifest, <c>app.yaml</c> (not a feature file <c>&lt;name&gt;.app.yaml</c>).</summary>
    internal static bool IsManifestFile(string path) => string.Equals(Path.GetFileName(path), "app.yaml", StringComparison.OrdinalIgnoreCase);

    static List<Field> ReadFields(Builder feature, string owner, string qualified, ModelYamlNode? fields, bool commandInput, CancellationToken ct, bool valueObjectPart = false)
    {
        var result = new List<Field>();
        if (fields == null || !Map(feature, fields, qualified + ".fields")) return result;
        foreach (var pair in fields.Entries)
        {
            ct.ThrowIfCancellationRequested();
            var name = qualified + "." + pair.Key.Value;
            if (!Name(feature, pair.Key, name)) continue;
            if (pair.Value.Kind == ModelYamlNodeKind.Scalar && FieldShorthand.TryParse(pair.Value.Value, out var shortName, out var optional))
            {
                // A short field (add-field-types design D3): a built-in type here, anything else once every feature is known.
                result.Add(FieldShorthand.IsBuiltIn(shortName)
                    ? new Field(pair.Key.Value, shortName, !optional, pair.Key, Array.Empty<string>(), null)
                    : new Field(pair.Key.Value, Field.Unresolved, !optional, pair.Key, Array.Empty<string>(), null, named: shortName));
                continue;
            }
            if (!Map(feature, pair.Value, name)) continue;
            if (Find(pair.Value, "snapshot") is { } snapshot)
            {
                // A snapshot takes its type from its source once every feature is known; one that is invalid, or a
                // command input, emits nothing and is left to the model loader (KARU339).
                if (!commandInput && !valueObjectPart && snapshot.Kind == ModelYamlNodeKind.Scalar)
                    result.Add(new Field(pair.Key.Value, Field.SnapshotType, false, pair.Key, Array.Empty<string>(), null, snapshot: snapshot.Value));
                continue;
            }
            var reference = Find(pair.Value, "ref");
            var typeNode = Find(pair.Value, "type");
            var valueNode = Find(pair.Value, "value");
            if (valueNode != null && reference == null && typeNode == null)
            {
                // A value field: the value object it holds, nested in the record (add-children-and-value-objects D9).
                var valueRequired = Find(pair.Value, "required");
                if (commandInput || valueObjectPart || valueNode.Kind != ModelYamlNodeKind.Scalar || valueNode.Value.Length == 0)
                {
                    feature.Diagnostics.Add(Errors.Shape(feature.Input, valueNode, name, valueObjectPart ? "value object fields must be scalar or enum"
                        : commandInput ? "command input fields cannot be value fields" : "value must name a value object"));
                    continue;
                }
                if (valueRequired != null && valueRequired.ScalarKind != ModelYamlScalarKind.Boolean)
                    feature.Diagnostics.Add(Errors.Shape(feature.Input, valueRequired, name, "required must be a boolean"));
                result.Add(new Field(pair.Key.Value, "value", valueRequired != null && bool.TryParse(valueRequired.Value, out var valueFlag) && valueFlag, pair.Key,
                    Array.Empty<string>(), null, valueNode.Value));
                continue;
            }
            if (valueObjectPart && reference != null)
            {
                feature.Diagnostics.Add(Errors.Shape(feature.Input, reference, name, "value object fields must be scalar or enum"));
                continue;
            }
            var type = reference != null ? "ref" : typeNode?.Value ?? "";
            if (reference == null && valueNode == null && typeNode != null && typeNode.Kind == ModelYamlNodeKind.Scalar && FieldShorthand.IsTypeName(type))
            {
                // type: <Name> (design D2): the type's built-in type is known once every feature is known.
                var typedRequired = Find(pair.Value, "required");
                if (typedRequired != null && typedRequired.ScalarKind != ModelYamlScalarKind.Boolean)
                    feature.Diagnostics.Add(Errors.Shape(feature.Input, typedRequired, name, "required must be a boolean"));
                result.Add(new Field(pair.Key.Value, Field.Unresolved, typedRequired != null && bool.TryParse(typedRequired.Value, out var typedFlag) && typedFlag,
                    pair.Key, Array.Empty<string>(), null, named: type, computed: Find(pair.Value, "computed") != null, hasDefault: Find(pair.Value, "default") != null));
                continue;
            }
            if ((reference != null && (typeNode != null || reference.Kind != ModelYamlNodeKind.Scalar || reference.Value.Length == 0))
                || (reference == null && (typeNode == null || typeNode.Kind != ModelYamlNodeKind.Scalar || (Emission.ScalarType(type) == null && type != "enum") || type == "ref")))
            {
                feature.Diagnostics.Add(Errors.Shape(feature.Input, typeNode ?? reference ?? pair.Key, name, "unsupported field type or reference"));
                continue;
            }
            if (commandInput && (Find(pair.Value, "computed") != null || Find(pair.Value, "stored") != null))
                feature.Diagnostics.Add(Errors.Shape(feature.Input, pair.Key, name, "command input fields cannot be computed or stored"));
            var required = Find(pair.Value, "required");
            if (required != null && required.ScalarKind != ModelYamlScalarKind.Boolean)
                feature.Diagnostics.Add(Errors.Shape(feature.Input, required, name, "required must be a boolean"));
            var enumValues = new List<string>();
            var values = Find(pair.Value, "values");
            if (type == "enum")
            {
                if (values == null || values.Kind != ModelYamlNodeKind.Sequence || values.Items.Count == 0)
                    feature.Diagnostics.Add(Errors.Shape(feature.Input, values ?? pair.Key, name, "enum values must be a nonempty sequence"));
                else foreach (var value in values.Items)
                {
                    if (Name(feature, value, name)) enumValues.Add(value.Value);
                    if (value.Value == "value__" || enumValues.Count(v => v == value.Value) > 1 || value.Value == owner + Property(pair.Key.Value))
                        feature.Diagnostics.Add(Errors.Collision(feature.Input, value, owner + Property(pair.Key.Value) + "." + value.Value, "enum infrastructure, " + value.Value));
                }
            }
            result.Add(new Field(pair.Key.Value, type, required != null && bool.TryParse(required.Value, out var flag) && flag, pair.Key, enumValues, reference?.Value,
                computed: Find(pair.Value, "computed") != null, hasDefault: Find(pair.Value, "default") != null));
        }
        return result;
    }

    internal static string Qualified(Feature feature, string name) => name.IndexOf('.') >= 0 ? name : feature.Qualifier + "." + name;
    static bool ValidIdentifier(string name) => !name.StartsWith("@", StringComparison.Ordinal)
        && (SyntaxFacts.IsValidIdentifier(name) || SyntaxFacts.GetKeywordKind(name) != SyntaxKind.None || SyntaxFacts.GetContextualKeywordKind(name) != SyntaxKind.None);
    static bool Name(Builder feature, ModelYamlNode node, string qualified)
    {
        if (node.Kind == ModelYamlNodeKind.Scalar && ValidIdentifier(node.Value)) return true;
        feature.Diagnostics.Add(Errors.Shape(feature.Input, node, qualified, "name must be a C# identifier"));
        return false;
    }
    static bool Map(Builder feature, ModelYamlNode node, string qualified)
    {
        if (node.Kind == ModelYamlNodeKind.Mapping) return true;
        feature.Diagnostics.Add(Errors.Shape(feature.Input, node, qualified, "expected a mapping"));
        return false;
    }
}

internal static class Errors
{
    // The public KARUG message templates deliberately retain the design's terminal periods.
#pragma warning disable RS1032
    static readonly DiagnosticDescriptor YamlError = new DiagnosticDescriptor("KARUG001", "Invalid application YAML", "Cannot generate typed API: {0}.", "Karu", DiagnosticSeverity.Error, true);
    static readonly DiagnosticDescriptor ShapeError = new DiagnosticDescriptor("KARUG002", "Unsupported model projection", "Cannot generate typed API for '{0}': {1}.", "Karu", DiagnosticSeverity.Error, true);
    static readonly DiagnosticDescriptor CollisionError = new DiagnosticDescriptor("KARUG003", "Generated name collision", "Cannot generate '{0}': names collide after C# conversion ({1}).", "Karu", DiagnosticSeverity.Error, true);
#pragma warning restore RS1032
    internal static Diagnostic Yaml(ModelInput input, ModelYamlNode? node, string reason) => Diagnostic.Create(YamlError, Location(input, node), reason);
    internal static Diagnostic Shape(ModelInput input, ModelYamlNode? node, string qualified, string reason) => Diagnostic.Create(ShapeError, Location(input, node), qualified, reason);
    internal static Diagnostic Collision(ModelInput input, ModelYamlNode? node, string symbol, string names) => Diagnostic.Create(CollisionError, Location(input, node), symbol, names);
    internal static Location Location(ModelInput input, ModelYamlNode? node)
    {
        var text = SourceText.From(input.Text ?? "");
        var line = text.Lines[Math.Min(Math.Max((node?.Line ?? 1) - 1, 0), text.Lines.Count - 1)];
        var start = Math.Min(line.Start + Math.Max((node?.Column ?? 1) - 1, 0), line.End);
        var length = Math.Min(node?.Value.Length ?? 1, line.End - start);
        var span = new TextSpan(start, length);
        return Microsoft.CodeAnalysis.Location.Create(input.Path, span, text.Lines.GetLinePositionSpan(span));
    }
}
