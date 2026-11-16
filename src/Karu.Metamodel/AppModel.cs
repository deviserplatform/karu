namespace Karu.Metamodel;

/// <summary>The application metamodel. <see cref="DataSource"/> is the data source named default;
/// <see cref="DataSources"/> lists every declared data source in declaration order.</summary>
public sealed record AppModel(string Name, string Label, IReadOnlyList<FeatureDef> Features, DataSourceDef DataSource)
{
    /// <summary>Builds a model from every declared data source; <see cref="DataSource"/> becomes the one named default.</summary>
    public AppModel(string name, string label, IReadOnlyList<FeatureDef> features, IReadOnlyList<DataSourceDef> dataSources)
        : this(name, label, features, dataSources.FirstOrDefault(d => d.Name == "default")
            ?? throw new ArgumentException("the data sources must include one named 'default'", nameof(dataSources)))
    {
        DataSources = dataSources;
    }

    /// <summary>Every declared data source in declaration order; just <see cref="DataSource"/> when built from one.</summary>
    public IReadOnlyList<DataSourceDef> DataSources { get; init; } = [DataSource];

    /// <summary>The manifest's roles in declaration order; empty when it declares none.</summary>
    public IReadOnlyList<string> Roles { get; init; } = [];

    /// <summary>True when the model declares roles: access is then denied unless a permission list allows it
    /// (design D4). Without roles every caller is allowed everything.</summary>
    public bool AccessChecks => Roles.Count > 0;

    /// <summary>Every value object, feature by feature, each feature's in declaration order.</summary>
    public IEnumerable<ValueObjectDef> ValueObjects => Features.SelectMany(f => f.ValueObjects);

    /// <summary>A value object by qualified name (e.g. Customers.Address), or null.</summary>
    public ValueObjectDef? FindValueObject(string qualifiedName) => ValueObjects.FirstOrDefault(v => v.QualifiedName == qualifiedName);

    public IEnumerable<EntityDef> Entities => Features.SelectMany(f => f.Entities);

    /// <summary>Every command, feature by feature, each feature's in declaration order.</summary>
    public IEnumerable<CommandDef> Commands => Features.SelectMany(f => f.Commands);

    /// <summary>A command by feature folder name (e.g. catalogue) and command name (e.g. PublishProduct).</summary>
    public CommandDef? FindCommand(string feature, string name) =>
        Features.FirstOrDefault(f => f.Name == feature)?.Commands.FirstOrDefault(c => c.Name == name);

    public IEnumerable<QueryDef> Queries => Features.SelectMany(f => f.Queries);

    /// <summary>Every sql query, feature by feature, each feature's in declaration order.</summary>
    public IEnumerable<SqlQueryDef> SqlQueries => Features.SelectMany(f => f.SqlQueries);

    /// <summary>A sql query by feature folder name (e.g. catalogue) and query name (e.g. BrandSummary).</summary>
    public SqlQueryDef? FindSqlQuery(string feature, string name) =>
        Features.FirstOrDefault(f => f.Name == feature)?.SqlQueries.FirstOrDefault(q => q.Name == name);

    /// <summary>Every contract, feature by feature, each feature's in declaration order.</summary>
    public IEnumerable<ContractDef> Contracts => Features.SelectMany(f => f.Contracts);

    /// <summary>A contract by qualified name, e.g. Catalogue.IsPremium.</summary>
    public ContractDef? FindContract(string qualifiedName) =>
        Contracts.FirstOrDefault(c => c.QualifiedName == qualifiedName);

    /// <summary>Every port, feature by feature, each feature's in declaration order.</summary>
    public IEnumerable<PortDef> Ports => Features.SelectMany(f => f.Ports);

    /// <summary>A port by qualified name, e.g. Customers.TaxRegistry.</summary>
    public PortDef? FindPort(string qualifiedName) => Ports.FirstOrDefault(p => p.QualifiedName == qualifiedName);

    /// <summary>Every event, feature by feature, each feature's in declaration order.</summary>
    public IEnumerable<EventDef> Events => Features.SelectMany(f => f.Events);

    /// <summary>Approval definitions in feature and declaration order.</summary>
    public IEnumerable<ApprovalDef> Approvals => Features.SelectMany(f => f.Approvals);

    /// <summary>Notification rules in feature and declaration order.</summary>
    public IEnumerable<NotificationDef> Notifications => Features.SelectMany(f => f.Notifications);

    /// <summary>The rules triggered by a domain event (qualified name), in model order.</summary>
    public IReadOnlyList<NotificationDef> NotificationsOnEvent(string qualifiedEvent) =>
        Notifications.Where(n => n.Trigger.Kind == NotificationTriggerKind.Event && n.Trigger.Source == qualifiedEvent).ToArray();

    /// <summary>The rules triggered by an approval event (approval by qualified name), in model order. A rule's optional
    /// step filter is not applied here.</summary>
    public IReadOnlyList<NotificationDef> NotificationsOnApproval(string qualifiedApproval, ApprovalNotificationEvent approvalEvent) =>
        Notifications.Where(n => n.Trigger.Kind == NotificationTriggerKind.Approval && n.Trigger.Source == qualifiedApproval
            && n.Trigger.ApprovalEvent == approvalEvent).ToArray();

    /// <summary>An event by qualified name, e.g. Catalogue.ProductRepriced.</summary>
    public EventDef? FindEvent(string qualifiedName) =>
        Events.FirstOrDefault(e => e.QualifiedName == qualifiedName);

    /// <summary>The subscribers of an event (qualified name) across all features, in manifest order, then each
    /// feature's declaration order; empty when it has none.</summary>
    public IReadOnlyList<SubscriberDef> SubscribersOf(string qualifiedEvent) =>
        Features.SelectMany(f => f.Subscribers).Where(s => s.Event == qualifiedEvent).ToArray();

    public EntityDef? FindEntity(string qualifiedName) =>
        Entities.FirstOrDefault(e => e.QualifiedName == qualifiedName);

    /// <summary>A named query by feature folder name (e.g. catalogue) and query name (e.g. AllProducts).</summary>
    public QueryDef? FindQuery(string feature, string name) =>
        Features.FirstOrDefault(f => f.Name == feature)?.Queries.FirstOrDefault(q => q.Name == name);
}
