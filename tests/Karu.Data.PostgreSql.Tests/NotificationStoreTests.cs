using Karu.Extensions.Sdk;
using System.Data.Common;
using Dapper;
using Karu.Data.Notifications;
using Xunit;

namespace Karu.Data.PostgreSql.Tests;

public sealed class NotificationStoreTests
{
    static readonly DateTime T0 = new(2026, 11, 11, 10, 0, 0, 123, DateTimeKind.Utc);

    [PostgresFact]
    public void Insert_writes_the_notification_and_its_deliveries_and_returns_the_id()
    {
        using var f = new NotificationFixture();
        var id = f.Run((c, t) => f.Notifications.Insert(c, t, f.Notification(f.UserId),
        [
            new NewDelivery(f.InAppId, DeliveryStatus.Sent, 1, null, T0),
            new NewDelivery(f.LogId, DeliveryStatus.Pending, 0, T0, null)
        ]));
        var row = f.Run((c, t) => f.Notifications.Find(c, t, id, f.UserId))!;
        Assert.Equal(new NotificationRow(id, f.DefinitionId, "Catalogue.ProductAwaitsApproval", f.UserId, f.EntityTypeId, "Catalogue.Product", 7,
            "catalogue.notifications.productAwaitsApproval", "Product NT-1 (Lamp) awaits your approval", T0, null), row);
        var deliveries = f.Run((c, t) => f.Deliveries.ForNotification(c, t, id));
        Assert.Equal(["inApp", "log"], deliveries.Select(d => d.Channel));
        Assert.Equal([DeliveryStatus.Sent, DeliveryStatus.Pending], deliveries.Select(d => d.Status));
        Assert.Equal([1, 0], deliveries.Select(d => d.Attempts));
        Assert.Equal(T0, deliveries[0].SentAt);
        Assert.Null(deliveries[0].NextAttemptAt);
        Assert.Equal(T0, deliveries[1].NextAttemptAt);
        Assert.Null(deliveries[1].SentAt);
    }

    [PostgresFact]
    public void A_notification_without_a_record_link_has_no_entity()
    {
        using var f = new NotificationFixture();
        var id = f.Run((c, t) => f.Notifications.Insert(c, t, f.Notification(f.UserId, record: null), []));
        var row = f.Run((c, t) => f.Notifications.Find(c, t, id, f.UserId))!;
        Assert.Null(row.EntityTypeId); Assert.Null(row.Entity); Assert.Null(row.RecordId);
    }

    [PostgresFact]
    public void List_is_newest_first_with_paging_and_a_total_per_recipient()
    {
        using var f = new NotificationFixture();
        var ids = Enumerable.Range(0, 5).Select(i => f.Add(f.UserId, T0.AddMinutes(i))).ToArray();
        var other = f.Add(f.OtherUserId);
        Assert.Equal(5, f.Run((c, t) => f.Notifications.Count(c, t, f.UserId)));
        Assert.Equal(1, f.Run((c, t) => f.Notifications.Count(c, t, f.OtherUserId)));
        Assert.Equal(0, f.Run((c, t) => f.Notifications.Count(c, t, 999)));
        Assert.Equal([ids[4], ids[3]], f.Run((c, t) => f.Notifications.List(c, t, f.UserId, 1, 2)).Select(r => r.Id));
        Assert.Equal([ids[2], ids[1]], f.Run((c, t) => f.Notifications.List(c, t, f.UserId, 2, 2)).Select(r => r.Id));
        Assert.Equal([ids[0]], f.Run((c, t) => f.Notifications.List(c, t, f.UserId, 3, 2)).Select(r => r.Id));
        Assert.Empty(f.Run((c, t) => f.Notifications.List(c, t, f.UserId, 4, 2)));
        Assert.Empty(f.Run((c, t) => f.Notifications.List(c, t, f.UserId, int.MaxValue, 100)));
        Assert.Equal([other], f.Run((c, t) => f.Notifications.List(c, t, f.OtherUserId, 1, 25)).Select(r => r.Id));
        Assert.Equal(5, f.Run((c, t) => f.Notifications.List(c, t, f.UserId, 1, 100)).Count);
        Assert.Throws<ArgumentOutOfRangeException>(() => f.Run((c, t) => f.Notifications.List(c, t, f.UserId, 0, 25)));
        Assert.Throws<ArgumentOutOfRangeException>(() => f.Run((c, t) => f.Notifications.List(c, t, f.UserId, 1, 101)));
    }

    [PostgresFact]
    public void MarkRead_on_own_row_keeps_the_first_time_on_repeat_and_updates_the_unread_count()
    {
        using var f = new NotificationFixture();
        var first = f.Add(f.UserId); var second = f.Add(f.UserId);
        Assert.Equal(2, f.Run((c, t) => f.Notifications.Unread(c, t, f.UserId)));
        var read = f.Run((c, t) => f.Notifications.MarkRead(c, t, first, f.UserId, T0))!;
        Assert.Equal(T0, read.ReadAt);
        Assert.Equal(first, read.Id);
        Assert.Equal(1, f.Run((c, t) => f.Notifications.Unread(c, t, f.UserId)));
        var again = f.Run((c, t) => f.Notifications.MarkRead(c, t, first, f.UserId, T0.AddHours(1)))!;
        Assert.Equal(T0, again.ReadAt);
        Assert.Equal(1, f.Run((c, t) => f.Notifications.Unread(c, t, f.UserId)));
        Assert.Null(f.Run((c, t) => f.Notifications.Find(c, t, second, f.UserId))!.ReadAt);
        Assert.Equal(2, f.Run((c, t) => f.Notifications.Count(c, t, f.UserId)));
    }

    [PostgresFact]
    public void MarkRead_on_another_recipients_or_unknown_row_answers_null_and_changes_nothing()
    {
        using var f = new NotificationFixture();
        var mine = f.Add(f.UserId);
        Assert.Null(f.Run((c, t) => f.Notifications.MarkRead(c, t, mine, f.OtherUserId, T0)));
        Assert.Null(f.Run((c, t) => f.Notifications.MarkRead(c, t, mine + 1000, f.UserId, T0)));
        Assert.Null(f.Run((c, t) => f.Notifications.Find(c, t, mine, f.OtherUserId)));
        Assert.Null(f.Run((c, t) => f.Notifications.Find(c, t, mine, f.UserId))!.ReadAt);
        Assert.Equal(1, f.Run((c, t) => f.Notifications.Unread(c, t, f.UserId)));
    }

    [PostgresFact]
    public void MarkAllRead_marks_only_the_recipients_unread_rows_and_keeps_earlier_read_times()
    {
        using var f = new NotificationFixture();
        var a = f.Add(f.UserId); var b = f.Add(f.UserId); var c1 = f.Add(f.UserId); var theirs = f.Add(f.OtherUserId);
        f.Run((c, t) => f.Notifications.MarkRead(c, t, a, f.UserId, T0));
        Assert.Equal(2, f.Run((c, t) => f.Notifications.MarkAllRead(c, t, f.UserId, T0.AddMinutes(5))));
        Assert.Equal(0, f.Run((c, t) => f.Notifications.Unread(c, t, f.UserId)));
        Assert.Equal(0, f.Run((c, t) => f.Notifications.MarkAllRead(c, t, f.UserId, T0.AddMinutes(9))));
        var rows = f.Run((c, t) => f.Notifications.List(c, t, f.UserId, 1, 25)).ToDictionary(r => r.Id);
        Assert.Equal(T0, rows[a].ReadAt);
        Assert.Equal(T0.AddMinutes(5), rows[b].ReadAt);
        Assert.Equal(T0.AddMinutes(5), rows[c1].ReadAt);
        Assert.Equal(1, f.Run((c, t) => f.Notifications.Unread(c, t, f.OtherUserId)));
        Assert.Null(f.Run((c, t) => f.Notifications.Find(c, t, theirs, f.OtherUserId))!.ReadAt);
    }

    [PostgresFact]
    public void Ids_are_64_bit_and_times_are_millisecond_utc()
    {
        using var f = new NotificationFixture();
        f.SeedIdsAbove32Bits("karu_notification");
        var precise = new DateTime(2026, 11, 11, 10, 0, 0, 123, DateTimeKind.Utc).AddTicks(4567);
        var id = f.Run((c, t) => f.Notifications.Insert(c, t, f.Notification(f.UserId, precise, 9223372036854770000), []));
        Assert.Equal(4294967297L, id);
        var row = f.Run((c, t) => f.Notifications.Find(c, t, id, f.UserId))!;
        Assert.Equal(RecordKey.Of(9223372036854770000L), row.RecordId);
        Assert.Equal(T0, row.CreatedAt);
        Assert.Equal(DateTimeKind.Utc, row.CreatedAt.Kind);
        var read = f.Run((c, t) => f.Notifications.MarkRead(c, t, id, f.UserId, new DateTime(2026, 11, 11, 11, 0, 0, 999, DateTimeKind.Utc)))!;
        Assert.Equal(new DateTime(2026, 11, 11, 11, 0, 0, 999, DateTimeKind.Utc), read.ReadAt);
        Assert.Equal(DateTimeKind.Utc, read.ReadAt!.Value.Kind);
        Assert.Throws<ArgumentException>(() => f.Run((c, t) => f.Notifications.MarkRead(c, t, id, f.UserId, new DateTime(2026, 11, 11, 11, 0, 0, DateTimeKind.Local))));
    }

    [PostgresFact]
    public void It_never_commits_or_opens_a_connection_and_a_rollback_leaves_nothing()
    {
        using var f = new NotificationFixture();
        using (var connection = f.Open())
        using (var transaction = connection.BeginTransaction())
        {
            var id = f.Notifications.Insert(connection, transaction, f.Notification(f.UserId),
                [new NewDelivery(f.LogId, DeliveryStatus.Pending, 0, T0, null)]);
            Assert.Equal(1, f.Notifications.Count(connection, transaction, f.UserId));
            Assert.Single(f.Deliveries.ForNotification(connection, transaction, id));
            // Nothing is visible to another connection before the caller commits.
            using (var reader = f.Open()) Assert.Equal(0, reader.QuerySingle<int>("SELECT count(*) FROM karu_notification"));
            transaction.Rollback();
        }
        Assert.Equal(0, f.Run((c, t) => f.Notifications.Count(c, t, f.UserId)));
        using var other = f.Open();
        using var foreign = f.Open();
        using var foreignTransaction = foreign.BeginTransaction();
        Assert.Throws<ArgumentException>(() => f.Notifications.Count(other, foreignTransaction, f.UserId));
        Assert.Throws<ArgumentNullException>(() => f.Notifications.Count(other, null!, f.UserId));
    }

    [PostgresFact]
    public void A_notification_with_a_half_set_link_or_unknown_foreign_key_is_refused()
    {
        using var f = new NotificationFixture();
        Assert.ThrowsAny<DbException>(() => f.Run((c, t) => f.Notifications.Insert(c, t, f.Notification(f.UserId) with { RecordId = null }, [])));
        Assert.ThrowsAny<DbException>(() => f.Run((c, t) => f.Notifications.Insert(c, t, f.Notification(f.UserId) with { RecipientId = 999 }, [])));
        Assert.ThrowsAny<DbException>(() => f.Run((c, t) => f.Notifications.Insert(c, t, f.Notification(f.UserId),
            [new NewDelivery(f.LogId, DeliveryStatus.Pending, 0, null, null)])));
        Assert.Equal(0, f.Run((c, t) => f.Notifications.Count(c, t, f.UserId)));
    }

    [PostgresFact]
    public void String_and_uuid_record_keys_round_trip_through_a_notification()
    {
        using var f = new NotificationFixture();
        foreach (var key in new[] { RecordKey.Of("EU/WEST"), RecordKey.Of(Guid.NewGuid()), RecordKey.Of(7L) })
        {
            var id = f.Run((c, t) => f.Notifications.Insert(c, t, f.Notification(f.UserId) with { RecordId = key }, []));
            Assert.Equal(key, f.Run((c, t) => f.Notifications.Find(c, t, id, f.UserId))!.RecordId);
        }
    }
}
