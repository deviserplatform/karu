namespace Karu.Metamodel;

/// <param name="Name">Feature folder name, e.g. catalogue.</param>
/// <param name="Qualifier">PascalCase qualifier, e.g. Catalogue.</param>
public sealed record FeatureDef(string Name, string Qualifier, IReadOnlyList<EntityDef> Entities)
{
    public FeatureDef(string name, string qualifier, IReadOnlyList<EntityDef> entities, IReadOnlyList<QueryDef> queries)
        : this(name, qualifier, entities) => Queries = queries;

    /// <summary>Value objects in declaration order.</summary>
    public IReadOnlyList<ValueObjectDef> ValueObjects { get => _valueObjects; init => _valueObjects = Array.AsReadOnly(value.ToArray()); }
    private readonly IReadOnlyList<ValueObjectDef> _valueObjects = Array.AsReadOnly(Array.Empty<ValueObjectDef>());

    /// <summary>Named queries in declaration order.</summary>
    public IReadOnlyList<QueryDef> Queries { get; init; } = [];

    /// <summary>Sql queries (developer-written SQL) in declaration order.</summary>
    public IReadOnlyList<SqlQueryDef> SqlQueries { get; init; } = [];

    /// <summary>Commands in declaration order.</summary>
    public IReadOnlyList<CommandDef> Commands { get; init; } = [];

    /// <summary>Contracts (calculations, rules, command handlers and event handlers) in declaration order.</summary>
    public IReadOnlyList<ContractDef> Contracts { get; init; } = [];

    /// <summary>Events in declaration order.</summary>
    public IReadOnlyList<EventDef> Events { get; init; } = [];

    /// <summary>Subscribers in declaration order.</summary>
    public IReadOnlyList<SubscriberDef> Subscribers { get; init; } = [];

    /// <summary>Approval definitions in declaration order.</summary>
    public IReadOnlyList<ApprovalDef> Approvals { get => _approvals; init => _approvals = Array.AsReadOnly(value.ToArray()); }
    private readonly IReadOnlyList<ApprovalDef> _approvals = Array.AsReadOnly(Array.Empty<ApprovalDef>());

    /// <summary>Notification rules in declaration order.</summary>
    public IReadOnlyList<NotificationDef> Notifications { get => _notifications; init => _notifications = Array.AsReadOnly(value.ToArray()); }
    private readonly IReadOnlyList<NotificationDef> _notifications = Array.AsReadOnly(Array.Empty<NotificationDef>());

    /// <summary>Ports in declaration order.</summary>
    public IReadOnlyList<PortDef> Ports { get => _ports; init => _ports = Array.AsReadOnly(value.ToArray()); }
    private readonly IReadOnlyList<PortDef> _ports = Array.AsReadOnly(Array.Empty<PortDef>());
}
