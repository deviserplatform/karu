using Karu.Extensions.Sdk;
using Karu.Metamodel;
using SdkKind = Karu.Extensions.Sdk.ContractKind;

namespace Karu.Extensions;

/// <summary>Maps the metamodel to the descriptors extensions see (add-extension-sdk design D7,
/// add-handlers-and-events design D6).</summary>
public static class SchemaMap
{
    /// <summary>The SDK kind of a model field type (one to one: id, string, int, decimal, bool, date, datetime, enum,
    /// ref, value: a value field, a nested object of its parts).</summary>
    public static FieldKind Kind(FieldType type) => type switch
    {
        FieldType.Id => FieldKind.Id,
        FieldType.String => FieldKind.String,
        FieldType.Int => FieldKind.Int,
        FieldType.Decimal => FieldKind.Decimal,
        FieldType.Bool => FieldKind.Bool,
        FieldType.Date => FieldKind.Date,
        FieldType.DateTime => FieldKind.DateTime,
        FieldType.Enum => FieldKind.Enum,
        FieldType.Ref => FieldKind.Ref,
        FieldType.Value => FieldKind.Value,
        _ => throw new ArgumentOutOfRangeException(nameof(type), type, null),
    };

    /// <summary>The SDK's key part type for the model's key type (an id field's own, a reference's target's).</summary>
    public static RecordKeyPartType KeyPart(KeyType type) => type switch
    {
        KeyType.Int => RecordKeyPartType.Integer,
        KeyType.Uuid => RecordKeyPartType.Uuid,
        KeyType.String => RecordKeyPartType.String,
        _ => throw new ArgumentOutOfRangeException(nameof(type), type, null),
    };

    /// <summary>One field as an extension sees it; a value field carries its value object and its parts (named as the value
    /// object's fields); an id field carries its key type and a reference its target's.</summary>
    public static FieldSchema Field(FieldDef f) => f.Type switch
    {
        FieldType.Value => new FieldSchema(f.Name, FieldKind.Value, f.IsComputed, f.ValueObject, f.Parts.Select(p => new FieldSchema(p.Name, Kind(p.Type))).ToArray()),
        FieldType.Id => new FieldSchema(f.Name, FieldKind.Id, f.IsComputed, Key: KeyPart(f.KeyType)),
        FieldType.Ref => new FieldSchema(f.Name, FieldKind.Ref, f.IsComputed, Key: f.Target is { } target ? KeyPart(target.KeyType) : RecordKeyPartType.Integer),
        _ => new FieldSchema(f.Name, Kind(f.Type), f.IsComputed),
    };

    /// <summary>Every field of the entity in <see cref="EntityDef.Fields"/> order (the platform id first, computed
    /// fields flagged, a value field with its parts), without the platform <c>deletedAt</c> and, for a child entity,
    /// without its owner field: a child's contracts see the child, not its root.</summary>
    public static EntitySchema Entity(EntityDef entity)
    {
        ArgumentNullException.ThrowIfNull(entity);
        return new EntitySchema(entity.QualifiedName, Fields(entity));
    }

    /// <summary>As <see cref="Entity(EntityDef)"/>, plus an aggregate root's child collections (add-handler-child-collections):
    /// each collection name mapped to its child's schema, in declaration order, looked up in <paramref name="model"/>.</summary>
    public static EntitySchema Entity(EntityDef entity, AppModel model)
    {
        ArgumentNullException.ThrowIfNull(entity);
        ArgumentNullException.ThrowIfNull(model);
        if (entity.Children.Count == 0) return Entity(entity);
        return new EntitySchema(entity.QualifiedName, Fields(entity), entity.Children.Select(c => new KeyValuePair<string, EntitySchema>(c.Name,
            Entity(model.FindEntity(c.Entity) ?? throw new ArgumentException($"Collection '{c.Name}' of '{entity.QualifiedName}' holds '{c.Entity}', which the model does not declare.", nameof(entity))))));
    }

    static IEnumerable<FieldSchema> Fields(EntityDef entity) => entity.Fields
        .Where(f => !ReferenceEquals(f, entity.DeletedAt) && !ReferenceEquals(f, entity.OwnerField))
        .Select(Field);

    /// <summary>
    /// The contract as the invoker sees it (add-handlers-and-events design D6):
    /// <list type="bullet">
    /// <item>a calculation, rule or approver resolver: its input entity (looked up in <paramref name="model"/>) and a calculation's output
    /// kind; a row filter: the filtered entity as input, no output;</item>
    /// <item>a command handler: its input entity with its child collections and <c>commands</c>, every command of the model whose handler it is (in
    /// model order), mapped to <see cref="CommandInput"/>;</item>
    /// <item>an event handler: the event's schema (<see cref="Event"/>) as input, and as <c>targets</c> its own
    /// feature's entities and custom commands.</item>
    /// </list>
    /// </summary>
    public static ContractSchema Contract(ContractDef contract, AppModel model)
    {
        ArgumentNullException.ThrowIfNull(contract);
        ArgumentNullException.ThrowIfNull(model);
        var kind = Kind(contract.Kind);
        switch (contract.Kind)
        {
            case Karu.Metamodel.ContractKind.Calculation:
            case Karu.Metamodel.ContractKind.Rule:
            case Karu.Metamodel.ContractKind.ApproverResolver:
            case Karu.Metamodel.ContractKind.RowFilter: // input = the filtered entity, no output
                return new ContractSchema(contract.QualifiedName, kind, Entity(InputOf(contract, model)),
                    contract.Output is { } output ? Kind(output) : null);
            case Karu.Metamodel.ContractKind.CommandHandler:
                var commands = model.Commands
                    .Where(c => c.Handler == contract.QualifiedName)
                    .ToDictionary(c => c.QualifiedName, CommandInput, StringComparer.Ordinal);
                return new ContractSchema(contract.QualifiedName, kind, Entity(InputOf(contract, model), model), null, commands: commands,
                    uses: contract.Uses.Count == 0 ? null : contract.Uses);
            case Karu.Metamodel.ContractKind.EventHandler:
                var @event = model.FindEvent(contract.Event!)
                    ?? throw new ArgumentException($"Contract '{contract.QualifiedName}' handles '{contract.Event}', which the model does not declare.", nameof(contract));
                var feature = model.Features.FirstOrDefault(f => f.Name == contract.Feature)
                    ?? throw new ArgumentException($"Contract '{contract.QualifiedName}' is of feature '{contract.Feature}', which the model does not declare.", nameof(contract));
                return new ContractSchema(contract.QualifiedName, kind, Event(@event), null, targets: Targets(feature));
            default:
                throw new ArgumentOutOfRangeException(nameof(contract), contract.Kind, null);
        }
    }

    static EntityDef InputOf(ContractDef contract, AppModel model) =>
        model.FindEntity(contract.Input)
            ?? throw new ArgumentException($"Contract '{contract.QualifiedName}' has input '{contract.Input}', which the model does not declare.", nameof(contract));

    /// <summary>A port's schema: qualified name and its operations in declaration order, each with id-less input and output
    /// schemas named <c>Customers.TaxRegistry.Verify.input</c> and <c>.output</c> (add-connector-ports design D8).</summary>
    public static PortSchema Port(PortDef port)
    {
        ArgumentNullException.ThrowIfNull(port);
        return new PortSchema(port.QualifiedName, port.Operations.Select(o => new OperationSchema(o.Name,
            new EntitySchema($"{port.QualifiedName}.{o.Name}.input", o.Input.Select(PortField)),
            new EntitySchema($"{port.QualifiedName}.{o.Name}.output", o.Output.Select(PortField)))).ToArray());
    }

    static FieldSchema PortField(PortFieldDef f) => f.Type == FieldType.Value
        ? new FieldSchema(f.Name, FieldKind.Value, false, f.ValueObject, f.Parts.Select(p => new FieldSchema(p.Name, Kind(p.Type))).ToArray())
        : new FieldSchema(f.Name, Kind(f.Type));

    /// <summary>An event's schema: named like the event (qualified), its fields in declaration order, no id.</summary>
    public static EntitySchema Event(EventDef @event)
    {
        ArgumentNullException.ThrowIfNull(@event);
        return new EntitySchema(@event.QualifiedName, @event.Fields.Select(f => new FieldSchema(f.Name, Kind(f.Type))));
    }

    /// <summary>A command's input schema: named by the command's qualified name, its input fields in declaration order,
    /// no id (no fields for an explicit standard command).</summary>
    public static EntitySchema CommandInput(CommandDef command)
    {
        ArgumentNullException.ThrowIfNull(command);
        return new EntitySchema(command.QualifiedName, command.Input.Select(f => new FieldSchema(f.Name, Kind(f.Type))));
    }

    /// <summary>What a subscriber of <paramref name="feature"/> may write: the feature's entities (<see cref="Entity"/>)
    /// and its custom commands (with their input schemas), in declaration order. Explicit standard commands are left
    /// out.</summary>
    public static SubscriberTargets Targets(FeatureDef feature)
    {
        ArgumentNullException.ThrowIfNull(feature);
        var commands = feature.Commands
            .Where(c => c.Kind switch
            {
                CommandKind.Custom => true,
                CommandKind.Create or CommandKind.Update or CommandKind.Delete => false,
                _ => throw new ArgumentOutOfRangeException(nameof(feature), c.Kind, null),
            })
            .Select(c => new CommandTarget(c.Entity, CommandInput(c)));
        return new SubscriberTargets(feature.Name, feature.Qualifier, feature.Entities.Select(Entity), commands);
    }

    /// <summary>The SDK's contract kind for the metamodel's.</summary>
    public static SdkKind Kind(Karu.Metamodel.ContractKind kind) => kind switch
    {
        Karu.Metamodel.ContractKind.Calculation => SdkKind.Calculation,
        Karu.Metamodel.ContractKind.Rule => SdkKind.Rule,
        Karu.Metamodel.ContractKind.CommandHandler => SdkKind.CommandHandler,
        Karu.Metamodel.ContractKind.EventHandler => SdkKind.EventHandler,
        Karu.Metamodel.ContractKind.ApproverResolver => SdkKind.ApproverResolver,
        Karu.Metamodel.ContractKind.RowFilter => SdkKind.RowFilter,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };
}
