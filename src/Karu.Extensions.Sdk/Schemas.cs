namespace Karu.Extensions.Sdk;

/// <summary>The type of a field as an extension sees it. It mirrors the model's field types, but is the SDK's own
/// enum, so extension authors never depend on platform internals (design D1, D5). <see cref="Value"/> is a value
/// field: a nested object of scalar parts (add-children-and-value-objects D9).</summary>
public enum FieldKind { Id, String, Int, Decimal, Bool, Date, DateTime, Enum, Ref, Value }

/// <summary>The kind of a contract: a calculation returns a value, a rule a <see cref="RuleResult"/>, a command handler
/// a <see cref="HandlerResult"/>, an event handler a <see cref="SubscriberResult"/> and an approver resolver a list of
/// stable subjects and a row filter an optional <see cref="Condition"/>. The SDK's own enum, apart from
/// the metamodel's <c>Karu.Metamodel.ContractKind</c>. The JSON names are <c>calculation</c>, <c>rule</c>,
/// <c>commandHandler</c>, <c>eventHandler</c>, <c>approverResolver</c> and <c>rowFilter</c>.</summary>
public enum ContractKind { Calculation, Rule, CommandHandler, EventHandler, ApproverResolver, RowFilter }

/// <summary>One field of an entity as an extension sees it.</summary>
/// <param name="Name">The field name as declared in YAML (e.g. <c>price</c>).</param>
/// <param name="Kind">The field's type.</param>
/// <param name="IsComputed">True for a field computed by a calculation. Calculations cannot read such fields.</param>
/// <param name="ValueObject">A value field only (<see cref="FieldKind.Value"/>, required there): the qualified value
/// object, e.g. <c>Customers.Address</c>.</param>
/// <param name="Parts">A value field only (required there): its parts in declaration order, each a scalar field (not
/// id, ref or value, not computed) named as the value object's field (<c>city</c>, not <c>billing.city</c>).</param>
/// <param name="Key">An id field: the type of the entity's key; a ref field: the type of the target's key. Integer
/// (the default) for every other kind. A non-integer key shows as <c>"key": "uuid"|"string"</c> in <see cref="ToJson"/>
/// and makes the field's values <see cref="RecordKey"/>s.</param>
public sealed record FieldSchema(string Name, FieldKind Kind, bool IsComputed = false, string? ValueObject = null,
    IReadOnlyList<FieldSchema>? Parts = null, RecordKeyPartType Key = RecordKeyPartType.Integer)
{
    public RecordKeyPartType Key { get; } = CheckKey(Name, Kind, Key);

    static RecordKeyPartType CheckKey(string name, FieldKind kind, RecordKeyPartType key)
    {
        if (!Enum.IsDefined(key)) throw new ArgumentOutOfRangeException(nameof(Key), key, null);
        if (key != RecordKeyPartType.Integer && kind is not (FieldKind.Id or FieldKind.Ref))
            throw new ArgumentException($"Field '{name}' is {WireFormat.TypeName(kind)}; only an id or ref field has a key type.", nameof(Key));
        return key;
    }

    /// <summary>The field as JSON: <c>{"name":"id","type":"id","key":"uuid"}</c>. <c>computed</c> is written only when
    /// true and <c>key</c> only for a uuid or string key, so the text of a schema with integer keys has no <c>key</c>.
    /// A value field adds <c>valueObject</c> and <c>parts</c>.</summary>
    public void WriteTo(System.Text.Json.Utf8JsonWriter writer)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WriteStartObject();
        writer.WriteString("name", Name);
        writer.WriteString("type", WireFormat.TypeName(Kind));
        if (IsComputed) writer.WriteBoolean("computed", true);
        if (ValueObject is not null) writer.WriteString("valueObject", ValueObject);
        if (Parts is not null)
        {
            writer.WriteStartArray("parts");
            foreach (var part in Parts) part.WriteTo(writer);
            writer.WriteEndArray();
        }
        if (Key != RecordKeyPartType.Integer) writer.WriteString("key", KeyText.TypeWord(Key));
        writer.WriteEndObject();
    }

    public string Name { get; } = string.IsNullOrEmpty(Name)
        ? throw new ArgumentException("A field schema needs a name.", nameof(Name))
        : Name;

    public IReadOnlyList<FieldSchema>? Parts { get; } = CheckParts(Name, Kind, IsComputed, ValueObject, Parts);

    static IReadOnlyList<FieldSchema>? CheckParts(string name, FieldKind kind, bool computed, string? valueObject, IReadOnlyList<FieldSchema>? parts)
    {
        if (kind != FieldKind.Value)
        {
            if (valueObject is not null || parts is not null)
                throw new ArgumentException($"Field '{name}' is {WireFormat.TypeName(kind)}; only a value field has a value object and parts.", nameof(parts));
            return null;
        }
        if (string.IsNullOrEmpty(valueObject)) throw new ArgumentException($"Value field '{name}' needs its value object.", nameof(valueObject));
        if (computed) throw new ArgumentException($"Value field '{name}' cannot be computed.", nameof(computed));
        if (parts is null || parts.Count == 0) throw new ArgumentException($"Value field '{name}' needs its parts.", nameof(parts));
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var part in parts)
        {
            ArgumentNullException.ThrowIfNull(part, nameof(parts));
            if (part.Kind is FieldKind.Id or FieldKind.Ref or FieldKind.Value || part.IsComputed)
                throw new ArgumentException($"Value field '{name}': part '{part.Name}' must be a scalar field (string, int, decimal, bool, date, datetime or enum).", nameof(parts));
            if (!seen.Add(part.Name))
                throw new ArgumentException($"Value field '{name}' lists part '{part.Name}' twice.", nameof(parts));
        }
        return parts.ToArray();
    }

    /// <summary>The part with that exact (ordinal) name of a value field, or null.</summary>
    public FieldSchema? Part(string name) => Parts?.FirstOrDefault(p => p.Name == name);
}

/// <summary>An entity as an extension sees it: its qualified name and its fields in declaration order.</summary>
public sealed class EntitySchema
{
    readonly Dictionary<string, FieldSchema> _byName;

    static readonly IReadOnlyDictionary<string, EntitySchema> NoCollections =
        new System.Collections.ObjectModel.ReadOnlyDictionary<string, EntitySchema>(new Dictionary<string, EntitySchema>());

    /// <param name="qualifiedName">The entity's qualified name, e.g. <c>Catalogue.Product</c>.</param>
    /// <param name="fields">The fields in declaration order. Names are unique, and at most one field is an id.</param>
    /// <param name="collections">An aggregate root only: its child collections in declaration order, each the collection
    /// name mapped to the child's schema (without the owner field). A name is not also a field name. Null is none.</param>
    public EntitySchema(string qualifiedName, IEnumerable<FieldSchema> fields,
        IEnumerable<KeyValuePair<string, EntitySchema>>? collections = null)
    {
        if (string.IsNullOrEmpty(qualifiedName)) throw new ArgumentException("An entity schema needs a name.", nameof(qualifiedName));
        ArgumentNullException.ThrowIfNull(fields);
        QualifiedName = qualifiedName;
        Fields = fields.ToArray();
        _byName = new Dictionary<string, FieldSchema>(StringComparer.Ordinal);
        foreach (var field in Fields)
        {
            ArgumentNullException.ThrowIfNull(field, nameof(fields));
            if (!_byName.TryAdd(field.Name, field))
                throw new ArgumentException($"Entity '{qualifiedName}' lists field '{field.Name}' twice.", nameof(fields));
        }
        var ids = Fields.Where(f => f.Kind == FieldKind.Id).ToArray();
        if (ids.Length > 1) throw new ArgumentException($"Entity '{qualifiedName}' has more than one id field.", nameof(fields));
        if (ids.Length == 1 && ids[0].IsComputed) throw new ArgumentException($"Entity '{qualifiedName}': the id field cannot be computed.", nameof(fields));
        IdField = ids.FirstOrDefault();
        if (collections is null) { Collections = NoCollections; return; }
        var children = new Dictionary<string, EntitySchema>(StringComparer.Ordinal);
        foreach (var (name, child) in collections)
        {
            if (string.IsNullOrEmpty(name)) throw new ArgumentException($"Entity '{qualifiedName}' lists a collection without a name.", nameof(collections));
            ArgumentNullException.ThrowIfNull(child, nameof(collections));
            if (_byName.ContainsKey(name) || !children.TryAdd(name, child))
                throw new ArgumentException($"Entity '{qualifiedName}' lists the name '{name}' twice.", nameof(collections));
        }
        Collections = new System.Collections.ObjectModel.ReadOnlyDictionary<string, EntitySchema>(children);
    }

    /// <summary>An aggregate root's child collections: the collection name mapped to the child's schema (without its
    /// owner field); empty for every other entity.</summary>
    public IReadOnlyDictionary<string, EntitySchema> Collections { get; }

    /// <summary>The child schema of the collection with that exact (ordinal) name, or null.</summary>
    public EntitySchema? FindCollection(string name) => Collections.GetValueOrDefault(name);

    /// <summary>The qualified name, e.g. <c>Catalogue.Product</c>.</summary>
    public string QualifiedName { get; }

    /// <summary>The fields in declaration order.</summary>
    public IReadOnlyList<FieldSchema> Fields { get; }

    /// <summary>The field of kind <see cref="FieldKind.Id"/>, or null when the schema has none.</summary>
    public FieldSchema? IdField { get; }

    /// <summary>The field with that exact (ordinal) name, or null.</summary>
    public FieldSchema? Find(string name) => _byName.GetValueOrDefault(name);

    /// <summary>The schema as JSON: <c>{"entity":"Catalogue.Product","fields":[…]}</c> (each field as
    /// <see cref="FieldSchema.WriteTo"/>), then <c>collections</c> (each <c>{"name":…,"schema":{…}}</c>) when the
    /// entity has any.</summary>
    public string ToJson()
    {
        using var buffer = new MemoryStream();
        using (var writer = new System.Text.Json.Utf8JsonWriter(buffer, WireFormat.WriterOptions)) WriteTo(writer);
        return System.Text.Encoding.UTF8.GetString(buffer.ToArray());
    }

    void WriteTo(System.Text.Json.Utf8JsonWriter writer)
    {
        writer.WriteStartObject();
        writer.WriteString("entity", QualifiedName);
        writer.WriteStartArray("fields");
        foreach (var field in Fields) field.WriteTo(writer);
        writer.WriteEndArray();
        if (Collections.Count > 0)
        {
            writer.WriteStartArray("collections");
            foreach (var (name, child) in Collections)
            {
                writer.WriteStartObject();
                writer.WriteString("name", name);
                writer.WritePropertyName("schema");
                child.WriteTo(writer);
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
        }
        writer.WriteEndObject();
    }

    public bool HasField(string name) => _byName.ContainsKey(name);

    /// <summary>True for a field name, or for <c>field.part</c> naming a part of a value field (the path of a rule or
    /// handler error, e.g. <c>billing.city</c>).</summary>
    public bool HasFieldPath(string path)
    {
        if (_byName.ContainsKey(path)) return true;
        var dot = path.IndexOf('.');
        return dot > 0 && _byName.GetValueOrDefault(path[..dot])?.Part(path[(dot + 1)..]) is not null;
    }

    public override string ToString() => QualifiedName;
}

/// <summary>A contract as the invoker sees it: name, kind, input entity, a calculation's output type, the commands of a
/// command handler and the write targets of an event handler.</summary>
public sealed record ContractSchema
{
    static readonly IReadOnlyDictionary<string, EntitySchema> NoCommands =
        new System.Collections.ObjectModel.ReadOnlyDictionary<string, EntitySchema>(new Dictionary<string, EntitySchema>());

    static readonly IReadOnlyList<string> NoUses = Array.AsReadOnly(Array.Empty<string>());

    /// <param name="qualifiedName">The contract's qualified name, e.g. <c>Catalogue.IsPremium</c>.</param>
    /// <param name="kind">The contract's kind.</param>
    /// <param name="input">The input entity; for an event handler, the event's schema (named like the event, its fields,
    /// no id); for a row filter, the filtered entity (the filter receives no record).</param>
    /// <param name="output">A calculation's output: String, Int, Decimal, Bool, Date or DateTime. Null for every other
    /// kind.</param>
    /// <param name="commands">A command handler only: each command that names it as its handler, keyed by the command's
    /// qualified name, mapped to its input schema (named by the command's qualified name, no id). Null is empty.</param>
    /// <param name="targets">An event handler only (required there): what its writes may name.</param>
    /// <param name="uses">A command handler only: the qualified ports it calls. Null is empty.</param>
    public ContractSchema(string qualifiedName, ContractKind kind, EntitySchema input, FieldKind? output,
        IReadOnlyDictionary<string, EntitySchema>? commands = null, SubscriberTargets? targets = null,
        IReadOnlyList<string>? uses = null)
    {
        if (uses is { Count: > 0 } && kind != ContractKind.CommandHandler)
            throw new ArgumentException($"Contract '{qualifiedName}' is not a command handler and uses no ports.", nameof(uses));
        if (uses is not null && uses.Any(string.IsNullOrEmpty))
            throw new ArgumentException($"Contract '{qualifiedName}' lists an empty port name.", nameof(uses));
        if (string.IsNullOrEmpty(qualifiedName)) throw new ArgumentException("A contract schema needs a name.", nameof(qualifiedName));
        ArgumentNullException.ThrowIfNull(input);
        switch (kind)
        {
            case ContractKind.Calculation:
                if (output is null) throw new ArgumentException($"Calculation '{qualifiedName}' needs an output type.", nameof(output));
                if (output is FieldKind.Id or FieldKind.Enum or FieldKind.Ref or FieldKind.Value)
                    throw new ArgumentException($"Calculation '{qualifiedName}' cannot return {output}.", nameof(output));
                NoHandlerParts(qualifiedName, "Calculation", commands, targets);
                break;
            case ContractKind.Rule:
                if (output is not null) throw new ArgumentException($"Rule '{qualifiedName}' has no output type.", nameof(output));
                NoHandlerParts(qualifiedName, "Rule", commands, targets);
                break;
            case ContractKind.CommandHandler:
                if (output is not null) throw new ArgumentException($"Command handler '{qualifiedName}' has no output type.", nameof(output));
                if (targets is not null) throw new ArgumentException($"Command handler '{qualifiedName}' has no subscriber targets.", nameof(targets));
                if (commands is not null)
                    foreach (var (name, schema) in commands)
                    {
                        ArgumentNullException.ThrowIfNull(schema, nameof(commands));
                        if (schema.QualifiedName != name)
                            throw new ArgumentException($"Command handler '{qualifiedName}': the input schema of '{name}' is named '{schema.QualifiedName}'.", nameof(commands));
                        if (schema.IdField is not null)
                            throw new ArgumentException($"Command handler '{qualifiedName}': the input of '{name}' has no id field.", nameof(commands));
                    }
                break;
            case ContractKind.ApproverResolver:
                if (output is not null) throw new ArgumentException($"Approver resolver '{qualifiedName}' has no output type.", nameof(output));
                NoHandlerParts(qualifiedName, "Approver resolver", commands, targets);
                break;
            case ContractKind.RowFilter:
                if (output is not null) throw new ArgumentException($"Row filter '{qualifiedName}' has no output type.", nameof(output));
                NoHandlerParts(qualifiedName, "Row filter", commands, targets);
                break;
            case ContractKind.EventHandler:
                if (output is not null) throw new ArgumentException($"Event handler '{qualifiedName}' has no output type.", nameof(output));
                if (commands is not null) throw new ArgumentException($"Event handler '{qualifiedName}' has no commands.", nameof(commands));
                if (targets is null) throw new ArgumentException($"Event handler '{qualifiedName}' needs its subscriber targets.", nameof(targets));
                EventSchemas.Check(input, nameof(input));
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(kind), kind, null);
        }
        QualifiedName = qualifiedName;
        Kind = kind;
        Input = input;
        Output = output;
        Commands = commands is null
            ? NoCommands
            : new System.Collections.ObjectModel.ReadOnlyDictionary<string, EntitySchema>(new Dictionary<string, EntitySchema>(commands, StringComparer.Ordinal));
        Targets = targets;
        Uses = uses is null || uses.Count == 0 ? NoUses : Array.AsReadOnly(uses.ToArray());
    }

    static void NoHandlerParts(string name, string what, IReadOnlyDictionary<string, EntitySchema>? commands, SubscriberTargets? targets)
    {
        if (commands is not null) throw new ArgumentException($"{what} '{name}' has no commands.", nameof(commands));
        if (targets is not null) throw new ArgumentException($"{what} '{name}' has no subscriber targets.", nameof(targets));
    }

    public string QualifiedName { get; }
    public ContractKind Kind { get; }
    /// <summary>The input entity; for an event handler, the event's schema.</summary>
    public EntitySchema Input { get; }
    public FieldKind? Output { get; }
    /// <summary>A command handler's commands (qualified name to input schema); empty for every other kind.</summary>
    public IReadOnlyDictionary<string, EntitySchema> Commands { get; }
    /// <summary>An event handler's write targets; null for every other kind.</summary>
    public SubscriberTargets? Targets { get; }
    /// <summary>A command handler's ports (qualified names); empty for every other kind and when it uses none.</summary>
    public IReadOnlyList<string> Uses { get; }
}

/// <summary>A custom command an event subscriber may run: the command's entity and its input schema (named by the
/// command's qualified name, no id).</summary>
public sealed record CommandTarget
{
    /// <param name="Entity">The qualified name of the command's entity, e.g. <c>Catalogue.Product</c>.</param>
    /// <param name="Input">The command's input schema, named by the command's qualified name.</param>
    public CommandTarget(string Entity, EntitySchema Input)
    {
        if (string.IsNullOrEmpty(Entity)) throw new ArgumentException("A command target needs its entity.", nameof(Entity));
        ArgumentNullException.ThrowIfNull(Input);
        if (Input.IdField is not null)
            throw new ArgumentException($"The input of command '{Input.QualifiedName}' has no id field.", nameof(Input));
        this.Entity = Entity;
        this.Input = Input;
    }

    public string Entity { get; }
    public EntitySchema Input { get; }
    /// <summary>The command's qualified name, e.g. <c>Catalogue.RepriceProduct</c>.</summary>
    public string Command => Input.QualifiedName;
}

/// <summary>What an event subscriber may write: the entities and custom commands of its own feature.</summary>
public sealed class SubscriberTargets
{
    readonly Dictionary<string, EntitySchema> _entities;
    readonly Dictionary<string, CommandTarget> _commands;

    /// <param name="feature">The feature folder name, e.g. <c>catalogue</c>.</param>
    /// <param name="qualifier">The feature's PascalCase qualifier, e.g. <c>Catalogue</c>.</param>
    /// <param name="entities">The feature's entities in declaration order, each qualified with <paramref name="qualifier"/>.</param>
    /// <param name="commands">The feature's custom commands in declaration order, each qualified with
    /// <paramref name="qualifier"/> and on one of <paramref name="entities"/>.</param>
    public SubscriberTargets(string feature, string qualifier, IEnumerable<EntitySchema> entities, IEnumerable<CommandTarget> commands)
    {
        if (string.IsNullOrEmpty(feature)) throw new ArgumentException("Subscriber targets need a feature.", nameof(feature));
        if (string.IsNullOrEmpty(qualifier) || qualifier.Contains('.'))
            throw new ArgumentException("Subscriber targets need a qualifier without a dot.", nameof(qualifier));
        ArgumentNullException.ThrowIfNull(entities);
        ArgumentNullException.ThrowIfNull(commands);
        Feature = feature;
        Qualifier = qualifier;
        Entities = entities.ToArray();
        Commands = commands.ToArray();
        _entities = new Dictionary<string, EntitySchema>(StringComparer.Ordinal);
        foreach (var e in Entities)
        {
            ArgumentNullException.ThrowIfNull(e, nameof(entities));
            if (!IsOwn(e.QualifiedName))
                throw new ArgumentException($"Entity '{e.QualifiedName}' is not of feature '{feature}' ({qualifier}).", nameof(entities));
            if (!_entities.TryAdd(e.QualifiedName, e))
                throw new ArgumentException($"Entity '{e.QualifiedName}' is listed twice.", nameof(entities));
        }
        _commands = new Dictionary<string, CommandTarget>(StringComparer.Ordinal);
        foreach (var c in Commands)
        {
            ArgumentNullException.ThrowIfNull(c, nameof(commands));
            if (!IsOwn(c.Command))
                throw new ArgumentException($"Command '{c.Command}' is not of feature '{feature}' ({qualifier}).", nameof(commands));
            if (!_entities.ContainsKey(c.Entity))
                throw new ArgumentException($"Command '{c.Command}' is on '{c.Entity}', which is not an entity of feature '{feature}'.", nameof(commands));
            if (_entities.ContainsKey(c.Command) || !_commands.TryAdd(c.Command, c))
                throw new ArgumentException($"Name '{c.Command}' is listed twice.", nameof(commands));
        }
    }

    /// <summary>The feature folder name, e.g. <c>catalogue</c>.</summary>
    public string Feature { get; }
    /// <summary>The PascalCase qualifier, e.g. <c>Catalogue</c>.</summary>
    public string Qualifier { get; }
    public IReadOnlyList<EntitySchema> Entities { get; }
    public IReadOnlyList<CommandTarget> Commands { get; }

    /// <summary>The name qualified with this feature when it has no dot (<c>PriceChange</c> → <c>Catalogue.PriceChange</c>);
    /// a qualified name unchanged.</summary>
    public string Qualify(string name)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        return name.Contains('.') ? name : $"{Qualifier}.{name}";
    }

    /// <summary>True when the qualified name is of this feature (<c>Catalogue.X</c>).</summary>
    public bool IsOwn(string qualifiedName) =>
        qualifiedName.Length > Qualifier.Length + 1 && qualifiedName.StartsWith(Qualifier + ".", StringComparison.Ordinal);

    /// <summary>The entity with that qualified name, or null.</summary>
    public EntitySchema? FindEntity(string qualifiedName) => _entities.GetValueOrDefault(qualifiedName);

    /// <summary>The custom command with that qualified name, or null.</summary>
    public CommandTarget? FindCommand(string qualifiedName) => _commands.GetValueOrDefault(qualifiedName);
}

/// <summary>Checks of an event schema: no id field, no computed field, fields of kind string, int, decimal, bool, date or
/// datetime.</summary>
static class EventSchemas
{
    public static void Check(EntitySchema schema, string paramName)
    {
        foreach (var f in schema.Fields)
        {
            if (f.IsComputed)
                throw new ArgumentException($"Event '{schema.QualifiedName}': field '{f.Name}' cannot be computed.", paramName);
            if (f.Kind is FieldKind.Id or FieldKind.Enum or FieldKind.Ref or FieldKind.Value)
                throw new ArgumentException(
                    $"Event '{schema.QualifiedName}': field '{f.Name}' is {WireFormat.TypeName(f.Kind)}; event fields are string, int, decimal, bool, date or datetime.",
                    paramName);
        }
    }
}
