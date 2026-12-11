using Dapper;
using Karu.Data.Platform;
using Karu.Data.Records;
using Karu.Extensions.Sdk;
using Karu.Metamodel;
using Karu.Metamodel.Infra;

namespace Karu.Data.Notifications;

/// <summary>Writes the notification rows of one firing (design D6) on the scope's connection and transaction; never commits.
/// Attached as <c>SavePipeline.Notifications</c> by the runtime context; null for standalone services.</summary>
internal sealed class NotificationService(Karu.Data.Dialect.IDialectProvider provider, NotificationBindingDef binding)
{
    private readonly NotificationStore _store = new(provider);

    public NotificationBindingDef Binding => binding;

    /// <summary>Recipients per rule kind, distinct by user id in id order; none writes nothing. An unknown registry row
    /// (definition, entity type or channel) is an <see cref="InvalidOperationException"/>: startup synced them.</summary>
    public void Fire(SaveScope scope, NotificationDef rule, EntityDef entity, RecordKey recordId,
        IReadOnlyDictionary<string, object?> record, IReadOnlyList<PlatformUser>? approvers, long? requesterId)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(rule);
        ArgumentNullException.ThrowIfNull(entity);
        ArgumentNullException.ThrowIfNull(record);
        var recipients = rule.To.Kind switch
        {
            NotificationRecipientKind.Role => scope.Pipeline.ApprovalUsers is { } users && scope.Pipeline.ApproverDirectory is { } directory
                ? users.ForRole(rule.To.Role!, directory, scope.Connection, scope.Transaction).Select(u => u.Id) : [],
            NotificationRecipientKind.Approvers => (approvers ?? []).Select(u => u.Id),
            NotificationRecipientKind.Requester => requesterId is { } id ? [id] : [],
            _ => throw new InvalidOperationException($"Unknown notification recipient kind {rule.To.Kind}."),
        };
        var ids = recipients.Distinct().Order().ToArray();
        if (ids.Length == 0) return;

        var definitionId = Lookup(scope, PlatformTable.NotificationDefinition, PlatformColumn.QualifiedName, rule.QualifiedName, "definition");
        var entityTypeId = Lookup(scope, PlatformTable.EntityType, PlatformColumn.QualifiedName, entity.QualifiedName, "entity type");
        var channels = binding.Defaults.Select(name => (Name: name, Id: Lookup(scope, PlatformTable.NotificationChannel, PlatformColumn.Name, name, "channel"))).ToArray();
        var text = NotificationText.Render(rule, entity, record);
        var at = scope.Pipeline.Now();
        var deliveries = channels.Select(c => binding.Find(c.Name)?.Adapter == NotificationBindingDef.InAppAdapter
            ? new NewDelivery(c.Id, DeliveryStatus.Sent, 1, null, at)
            : new NewDelivery(c.Id, DeliveryStatus.Pending, 0, at, null)).ToArray();
        foreach (var recipient in ids)
            _store.Insert(scope.Connection, scope.Transaction,
                new NewNotification(definitionId, recipient, entityTypeId, recordId, rule.Message.Key, text, at), deliveries);
    }

    private long Lookup(SaveScope scope, PlatformTable table, PlatformColumn column, string name, string what)
    {
        var query = provider.QueryCompiler.Compile(new PlatformQuery(table, [PlatformColumn.Id], column, name));
        var row = scope.Connection.QuerySingleOrDefault(query.Sql, query.Parameters, scope.Transaction);
        return row is null ? throw new InvalidOperationException($"Notification {what} '{name}' is not registered.") : (long)row.id;
    }
}
