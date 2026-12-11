using System.Data.Common;
using System.Globalization;
using Dapper;
using Karu.Data.Dialect;
using Karu.Data.Approvals;
using Karu.Data.Platform;
using Karu.Extensions.Sdk;

namespace Karu.Data.Notifications;

/// <summary>Delivery state of one notification on one channel (<c>karu_notification_delivery.status</c>).</summary>
public enum DeliveryStatus { Pending, Sent, Failed }

/// <summary>A notification to insert. <paramref name="EntityTypeId"/> and <paramref name="RecordId"/> are both set or both null.
/// <paramref name="CreatedAt"/> must be UTC; it is stored with millisecond precision.</summary>
public sealed record NewNotification(long DefinitionId, long RecipientId, long? EntityTypeId, RecordKey? RecordId,
    string MessageKey, string MessageText, DateTime CreatedAt);

/// <summary>A delivery to insert with its notification. Pending needs <paramref name="NextAttemptAt"/>; Sent needs
/// <paramref name="SentAt"/>; the database checks both.</summary>
public sealed record NewDelivery(long ChannelId, DeliveryStatus Status, int Attempts, DateTime? NextAttemptAt, DateTime? SentAt);

/// <summary>A stored notification with its registry names resolved. <paramref name="Entity"/> is the qualified entity name
/// of the link (null with no link); times are UTC with millisecond precision.</summary>
public sealed record NotificationRow(long Id, long DefinitionId, string Definition, long RecipientId, long? EntityTypeId, string? Entity,
    RecordKey? RecordId, string MessageKey, string MessageText, DateTime CreatedAt, DateTime? ReadAt);

/// <summary>Notification rows of the platform tables. Every method runs on the caller's connection and transaction and never
/// commits, rolls back or opens a connection. Every read and write of a user's notifications filters by recipient id.</summary>
public sealed class NotificationStore(IDialectProvider provider)
{
    private static readonly PlatformColumn[] Columns =
    [
        PlatformColumn.Id, PlatformColumn.DefinitionId, PlatformColumn.RecipientId, PlatformColumn.EntityTypeId, PlatformColumn.RecordId,
        PlatformColumn.MessageKey, PlatformColumn.MessageText, PlatformColumn.CreatedAt, PlatformColumn.ReadAt
    ];

    /// <summary>Inserts the notification and its deliveries; returns the generated notification id.</summary>
    public long Insert(DbConnection connection, DbTransaction transaction, NewNotification notification, IReadOnlyList<NewDelivery> deliveries)
    {
        ArgumentNullException.ThrowIfNull(notification);
        ArgumentNullException.ThrowIfNull(deliveries);
        ApprovalStorage.CheckScope(connection, transaction);
        var id = ApprovalStorage.Insert(provider, connection, transaction, PlatformTable.Notification, new Dictionary<string, object?>
        {
            ["definition_id"] = notification.DefinitionId, ["recipient_id"] = notification.RecipientId,
            ["entity_type_id"] = notification.EntityTypeId, ["record_key"] = notification.RecordId is { } key ? ApprovalStorage.KeyText(key) : null,
            ["message_key"] = notification.MessageKey, ["message_text"] = notification.MessageText,
            ["created_at"] = ApprovalStorage.Timestamp(provider, notification.CreatedAt), ["read_at"] = null
        });
        foreach (var delivery in deliveries)
            ApprovalStorage.Insert(provider, connection, transaction, PlatformTable.NotificationDelivery, new Dictionary<string, object?>
            {
                ["notification_id"] = id, ["channel_id"] = delivery.ChannelId, ["status"] = delivery.Status.ToString(),
                ["attempts"] = delivery.Attempts, ["last_error"] = null,
                ["next_attempt_at"] = delivery.NextAttemptAt is { } next ? ApprovalStorage.Timestamp(provider, next) : null,
                ["sent_at"] = delivery.SentAt is { } sent ? ApprovalStorage.Timestamp(provider, sent) : null
            });
        return id;
    }

    /// <summary>One page of the recipient's notifications, newest (highest id) first. Page is 1-based, size 1..100.</summary>
    public IReadOnlyList<NotificationRow> List(DbConnection connection, DbTransaction transaction, long recipientId, int page, int size)
    {
        if (page < 1 || size is < 1 or > 100) throw new ArgumentOutOfRangeException(nameof(page), "Page must be at least 1 and size 1 to 100.");
        var offset = ((long)page - 1) * size;
        if (offset > int.MaxValue) return []; // A valid far-away page is empty, not an overflowing offset.
        var rows = ApprovalStorage.Read(provider, connection, transaction, new PlatformQuery(PlatformTable.Notification, Columns,
            PlatformColumn.RecipientId, recipientId, [(PlatformColumn.Id, true)], size, Offset: (int)offset));
        return Map(connection, transaction, rows);
    }

    /// <summary>All notifications of the recipient.</summary>
    public long Count(DbConnection connection, DbTransaction transaction, long recipientId) =>
        CountOf(connection, transaction, new PlatformQuery(PlatformTable.Notification, [PlatformColumn.Id], PlatformColumn.RecipientId, recipientId, Count: true));

    /// <summary>Notifications of the recipient with no <c>read_at</c>.</summary>
    public long Unread(DbConnection connection, DbTransaction transaction, long recipientId) =>
        CountOf(connection, transaction, new PlatformQuery(PlatformTable.Notification, [PlatformColumn.Id], PlatformColumn.RecipientId, recipientId,
            Conditions: [(PlatformColumn.ReadAt, null)], Count: true));

    /// <summary>The recipient's own notification, or null when the id is unknown or another user's.</summary>
    public NotificationRow? Find(DbConnection connection, DbTransaction transaction, long id, long recipientId) =>
        Map(connection, transaction, ApprovalStorage.Read(provider, connection, transaction, new PlatformQuery(PlatformTable.Notification, Columns,
            Conditions: [(PlatformColumn.Id, id), (PlatformColumn.RecipientId, recipientId)]))).SingleOrDefault();

    /// <summary>Any notification by id, without the recipient filter. For the platform's delivery worker only, never for a user-facing read.</summary>
    public NotificationRow? Get(DbConnection connection, DbTransaction transaction, long id) =>
        Map(connection, transaction, ApprovalStorage.Read(provider, connection, transaction, new PlatformQuery(PlatformTable.Notification, Columns,
            PlatformColumn.Id, id))).SingleOrDefault();

    /// <summary>Sets <c>read_at</c> when the recipient's row is still unread (the first time is kept on repeat) and returns the
    /// stored row; null when the id is unknown or another recipient's (nothing changes).</summary>
    public NotificationRow? MarkRead(DbConnection connection, DbTransaction transaction, long id, long recipientId, DateTime at)
    {
        ApprovalStorage.Update(provider, connection, transaction, new PlatformUpdate(PlatformTable.Notification,
            new Dictionary<PlatformColumn, object?> { [PlatformColumn.ReadAt] = ApprovalStorage.Timestamp(provider, at) },
            [(PlatformColumn.Id, id), (PlatformColumn.RecipientId, recipientId), (PlatformColumn.ReadAt, null)]));
        return Find(connection, transaction, id, recipientId);
    }

    /// <summary>Marks every unread notification of the recipient read at <paramref name="at"/>; returns how many changed.</summary>
    public int MarkAllRead(DbConnection connection, DbTransaction transaction, long recipientId, DateTime at) =>
        ApprovalStorage.Update(provider, connection, transaction, new PlatformUpdate(PlatformTable.Notification,
            new Dictionary<PlatformColumn, object?> { [PlatformColumn.ReadAt] = ApprovalStorage.Timestamp(provider, at) },
            [(PlatformColumn.RecipientId, recipientId), (PlatformColumn.ReadAt, null)]));

    private long CountOf(DbConnection connection, DbTransaction transaction, PlatformQuery query)
    {
        ApprovalStorage.CheckScope(connection, transaction);
        var sql = provider.QueryCompiler.Compile(query);
        return connection.QuerySingle<long>(sql.Sql, sql.Parameters, transaction);
    }

    private IReadOnlyList<NotificationRow> Map(DbConnection connection, DbTransaction transaction, IReadOnlyList<IDictionary<string, object?>> rows)
    {
        if (rows.Count == 0) return [];
        var definitions = Registry(provider, connection, transaction, PlatformTable.NotificationDefinition, PlatformColumn.QualifiedName);
        var entities = Registry(provider, connection, transaction, PlatformTable.EntityType, PlatformColumn.QualifiedName);
        return Array.AsReadOnly(rows.Select(row =>
        {
            var definitionId = ApprovalStorage.Id(row, "definition_id");
            long? entityTypeId = row["entity_type_id"] is null ? null : ApprovalStorage.Id(row, "entity_type_id");
            return new NotificationRow(ApprovalStorage.Id(row), definitionId, definitions[definitionId], ApprovalStorage.Id(row, "recipient_id"),
                entityTypeId, entityTypeId is { } type ? entities[type] : null,
                row["record_key"] is null ? null : ApprovalStorage.Key(row, "record_key"),
                ApprovalStorage.Text(row, "message_key"), ApprovalStorage.Text(row, "message_text"),
                ApprovalStorage.Utc(row["created_at"]!), ApprovalStorage.OptionalTime(row, "read_at"));
        }).ToArray());
    }

    /// <summary>A registry table is a handful of rows; reading all of it keeps the page query free of joins.</summary>
    internal static Dictionary<long, string> Registry(IDialectProvider provider, DbConnection connection, DbTransaction transaction, PlatformTable table, PlatformColumn nameColumn) =>
        ApprovalStorage.Read(provider, connection, transaction, new PlatformQuery(table, [PlatformColumn.Id, nameColumn]))
            .ToDictionary(row => ApprovalStorage.Id(row), row => ApprovalStorage.Text(row, PlatformSchema.ColumnName(nameColumn)));
}
