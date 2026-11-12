using System.Data.Common;
using Karu.Data.Approvals;
using Karu.Data.Dialect;
using Karu.Data.Platform;

namespace Karu.Data.Notifications;

/// <summary>A stored delivery with its channel name. Times are UTC, millisecond precision.</summary>
public sealed record DeliveryRow(long Id, long NotificationId, long ChannelId, string Channel, DeliveryStatus Status, int Attempts,
    string? LastError, DateTime? NextAttemptAt, DateTime? SentAt);

/// <summary>What a delivery worker needs to build a channel message: the delivery, its notification (definition name, entity name,
/// record id, key, text) and the recipient user.</summary>
public sealed record DeliveryDetails(DeliveryRow Delivery, NotificationRow Notification, PlatformUser Recipient);

/// <summary>Delivery rows of the platform tables, with the claim/lease semantics of design D10. Every method runs on the
/// caller's connection and transaction and never commits; each state change is a guarded single-row UPDATE and returns whether
/// it won (false: another worker or an earlier call already moved the row).</summary>
public sealed class DeliveryStore(IDialectProvider provider)
{
    private static readonly PlatformColumn[] Columns =
    [
        PlatformColumn.Id, PlatformColumn.NotificationId, PlatformColumn.ChannelId, PlatformColumn.Status, PlatformColumn.Attempts,
        PlatformColumn.LastError, PlatformColumn.NextAttemptAt, PlatformColumn.SentAt
    ];

    /// <summary>Up to <paramref name="limit"/> Pending rows whose <c>next_attempt_at</c> is at or before <paramref name="now"/>,
    /// ordered by <c>next_attempt_at</c> then id (oldest due first).</summary>
    public IReadOnlyList<DeliveryRow> Due(DbConnection connection, DbTransaction transaction, DateTime now, int limit)
    {
        if (limit < 1) throw new ArgumentOutOfRangeException(nameof(limit));
        return Map(connection, transaction, ApprovalStorage.Read(provider, connection, transaction, new PlatformQuery(PlatformTable.NotificationDelivery, Columns,
            PlatformColumn.Status, nameof(DeliveryStatus.Pending), [(PlatformColumn.NextAttemptAt, false), (PlatformColumn.Id, false)], limit,
            Ranges: [new(PlatformColumn.NextAttemptAt, PlatformOperator.LessOrEqual, ApprovalStorage.Timestamp(provider, now))])));
    }

    /// <summary>One delivery by id, or null.</summary>
    public DeliveryRow? Get(DbConnection connection, DbTransaction transaction, long id) =>
        Map(connection, transaction, ApprovalStorage.Read(provider, connection, transaction,
            new PlatformQuery(PlatformTable.NotificationDelivery, Columns, PlatformColumn.Id, id))).SingleOrDefault();

    /// <summary>Every delivery of a notification, in id order.</summary>
    public IReadOnlyList<DeliveryRow> ForNotification(DbConnection connection, DbTransaction transaction, long notificationId) =>
        Map(connection, transaction, ApprovalStorage.Read(provider, connection, transaction, new PlatformQuery(PlatformTable.NotificationDelivery, Columns,
            PlatformColumn.NotificationId, notificationId, [(PlatformColumn.Id, false)])));

    /// <summary>The delivery with its notification and recipient; null when the delivery is unknown.</summary>
    public DeliveryDetails? Details(DbConnection connection, DbTransaction transaction, long id)
    {
        if (Get(connection, transaction, id) is not { } delivery) return null;
        var notification = new NotificationStore(provider).Get(connection, transaction, delivery.NotificationId)
            ?? throw new InvalidOperationException("Delivery has no notification.");
        var row = ApprovalStorage.Read(provider, connection, transaction, new PlatformQuery(PlatformTable.User,
            [PlatformColumn.Id, PlatformColumn.Subject, PlatformColumn.DisplayName, PlatformColumn.Email, PlatformColumn.FirstSeenAt, PlatformColumn.LastSeenAt],
            PlatformColumn.Id, notification.RecipientId)).Single();
        var recipient = new PlatformUser(ApprovalStorage.Id(row), ApprovalStorage.Text(row, "subject"), ApprovalStorage.Text(row, "display_name"),
            (string?)row["email"], ApprovalStorage.Utc(row["first_seen_at"]!), ApprovalStorage.Utc(row["last_seen_at"]!));
        return new DeliveryDetails(delivery, notification, recipient);
    }

    /// <summary>Claims a due Pending row: succeeds only while it is still Pending with <paramref name="seenAttempts"/> attempts and
    /// due at <paramref name="now"/>; then counts the attempt (<c>attempts = seenAttempts + 1</c>) and leases the row
    /// (<c>next_attempt_at = now + lease</c>). Of two competing claims exactly one returns true.</summary>
    public bool Claim(DbConnection connection, DbTransaction transaction, long id, int seenAttempts, DateTime now, TimeSpan lease)
    {
        if (seenAttempts < 0) throw new ArgumentOutOfRangeException(nameof(seenAttempts));
        if (lease <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(lease));
        return Update(connection, transaction, new PlatformUpdate(PlatformTable.NotificationDelivery,
            new Dictionary<PlatformColumn, object?>
            {
                [PlatformColumn.Attempts] = seenAttempts + 1, [PlatformColumn.NextAttemptAt] = ApprovalStorage.Timestamp(provider, now + lease)
            },
            [(PlatformColumn.Id, id), (PlatformColumn.Status, nameof(DeliveryStatus.Pending)), (PlatformColumn.Attempts, seenAttempts)],
            [new(PlatformColumn.NextAttemptAt, PlatformOperator.LessOrEqual, ApprovalStorage.Timestamp(provider, now))]));
    }

    /// <summary>Pending to Sent at <paramref name="at"/>; clears the next attempt and keeps the last error.</summary>
    public bool MarkSent(DbConnection connection, DbTransaction transaction, long id, DateTime at) =>
        Update(connection, transaction, new PlatformUpdate(PlatformTable.NotificationDelivery,
            new Dictionary<PlatformColumn, object?>
            {
                [PlatformColumn.Status] = nameof(DeliveryStatus.Sent), [PlatformColumn.SentAt] = ApprovalStorage.Timestamp(provider, at), [PlatformColumn.NextAttemptAt] = null
            },
            [(PlatformColumn.Id, id), (PlatformColumn.Status, nameof(DeliveryStatus.Pending))]));

    /// <summary>Keeps a Pending row Pending with its error and the next attempt time.</summary>
    public bool Retry(DbConnection connection, DbTransaction transaction, long id, string error, DateTime nextAt) =>
        Update(connection, transaction, new PlatformUpdate(PlatformTable.NotificationDelivery,
            new Dictionary<PlatformColumn, object?>
            {
                [PlatformColumn.LastError] = error, [PlatformColumn.NextAttemptAt] = ApprovalStorage.Timestamp(provider, nextAt)
            },
            [(PlatformColumn.Id, id), (PlatformColumn.Status, nameof(DeliveryStatus.Pending))]));

    /// <summary>Pending to Failed with the error; clears the next attempt. A Sent or Failed row is never changed.</summary>
    public bool Fail(DbConnection connection, DbTransaction transaction, long id, string error) =>
        Update(connection, transaction, new PlatformUpdate(PlatformTable.NotificationDelivery,
            new Dictionary<PlatformColumn, object?>
            {
                [PlatformColumn.Status] = nameof(DeliveryStatus.Failed), [PlatformColumn.LastError] = error, [PlatformColumn.NextAttemptAt] = null
            },
            [(PlatformColumn.Id, id), (PlatformColumn.Status, nameof(DeliveryStatus.Pending))]));

    private bool Update(DbConnection connection, DbTransaction transaction, PlatformUpdate update) =>
        ApprovalStorage.Update(provider, connection, transaction, update) == 1;

    private IReadOnlyList<DeliveryRow> Map(DbConnection connection, DbTransaction transaction, IReadOnlyList<IDictionary<string, object?>> rows)
    {
        if (rows.Count == 0) return [];
        var channels = NotificationStore.Registry(provider, connection, transaction, PlatformTable.NotificationChannel, PlatformColumn.Name);
        return Array.AsReadOnly(rows.Select(row =>
        {
            var channelId = ApprovalStorage.Id(row, "channel_id");
            return new DeliveryRow(ApprovalStorage.Id(row), ApprovalStorage.Id(row, "notification_id"), channelId, channels[channelId],
                Enum.Parse<DeliveryStatus>(ApprovalStorage.Text(row, "status")), Convert.ToInt32(row["attempts"], System.Globalization.CultureInfo.InvariantCulture),
                (string?)row["last_error"], ApprovalStorage.OptionalTime(row, "next_attempt_at"), ApprovalStorage.OptionalTime(row, "sent_at"));
        }).ToArray());
    }
}
