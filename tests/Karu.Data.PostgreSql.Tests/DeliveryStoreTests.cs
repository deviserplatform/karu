using System.Data.Common;
using Dapper;
using Karu.Data.Notifications;
using Xunit;

namespace Karu.Data.PostgreSql.Tests;

public sealed class DeliveryStoreTests
{
    static readonly DateTime T0 = new(2026, 11, 11, 10, 0, 0, 0, DateTimeKind.Utc);
    static readonly TimeSpan Lease = TimeSpan.FromMinutes(5);

    static long Pending(NotificationFixture f, DateTime next, long? channel = null)
    {
        var notification = f.Add(f.UserId, T0, [new NewDelivery(channel ?? f.LogId, DeliveryStatus.Pending, 0, next, null)]);
        return f.Run((c, t) => f.Deliveries.ForNotification(c, t, notification)).Single().Id;
    }

    [PostgresFact]
    public void Due_returns_pending_rows_that_are_due_oldest_first_up_to_the_limit()
    {
        using var f = new NotificationFixture();
        var late = Pending(f, T0.AddMinutes(-1));
        var oldest = Pending(f, T0.AddMinutes(-10));
        var tieA = Pending(f, T0.AddMinutes(-5));
        var tieB = Pending(f, T0.AddMinutes(-5));
        var exactlyNow = Pending(f, T0);
        Pending(f, T0.AddMilliseconds(1));
        var sent = Pending(f, T0.AddMinutes(-20));
        f.Run((c, t) => f.Deliveries.MarkSent(c, t, sent, T0));
        var failed = Pending(f, T0.AddMinutes(-30));
        f.Run((c, t) => f.Deliveries.Fail(c, t, failed, "x"));
        Assert.Equal([oldest, tieA, tieB, late, exactlyNow], f.Run((c, t) => f.Deliveries.Due(c, t, T0, 50)).Select(d => d.Id));
        Assert.Equal([oldest, tieA], f.Run((c, t) => f.Deliveries.Due(c, t, T0, 2)).Select(d => d.Id));
        var first = f.Run((c, t) => f.Deliveries.Due(c, t, T0, 1)).Single();
        Assert.Equal(new DeliveryRow(oldest, first.NotificationId, f.LogId, "log", DeliveryStatus.Pending, 0, null, T0.AddMinutes(-10), null), first);
        Assert.Throws<ArgumentOutOfRangeException>(() => f.Run((c, t) => f.Deliveries.Due(c, t, T0, 0)));
    }

    [PostgresFact]
    public void Claim_counts_the_attempt_leases_the_row_and_hides_it_until_the_lease_ends()
    {
        using var f = new NotificationFixture();
        var id = Pending(f, T0.AddSeconds(-1));
        Assert.True(f.Run((c, t) => f.Deliveries.Claim(c, t, id, 0, T0, Lease)));
        var row = f.Run((c, t) => f.Deliveries.Get(c, t, id))!;
        Assert.Equal(DeliveryStatus.Pending, row.Status);
        Assert.Equal(1, row.Attempts);
        Assert.Equal(T0 + Lease, row.NextAttemptAt);
        Assert.Empty(f.Run((c, t) => f.Deliveries.Due(c, t, T0.AddMinutes(4), 50)));
        // Same view, same attempts: refused. The lease must run out before a new claim, and then it needs the new count.
        Assert.False(f.Run((c, t) => f.Deliveries.Claim(c, t, id, 0, T0, Lease)));
        Assert.False(f.Run((c, t) => f.Deliveries.Claim(c, t, id, 1, T0.AddMinutes(4), Lease)));
        Assert.Equal([id], f.Run((c, t) => f.Deliveries.Due(c, t, T0.AddMinutes(5), 50)).Select(d => d.Id));
        Assert.False(f.Run((c, t) => f.Deliveries.Claim(c, t, id, 0, T0.AddMinutes(5), Lease)));
        Assert.True(f.Run((c, t) => f.Deliveries.Claim(c, t, id, 1, T0.AddMinutes(5), Lease)));
        Assert.Equal(2, f.Run((c, t) => f.Deliveries.Get(c, t, id))!.Attempts);
    }

    [PostgresFact]
    public void Claim_refuses_a_row_that_is_not_yet_due_unknown_or_no_longer_pending()
    {
        using var f = new NotificationFixture();
        var future = Pending(f, T0.AddSeconds(1));
        Assert.False(f.Run((c, t) => f.Deliveries.Claim(c, t, future, 0, T0, Lease)));
        Assert.Equal(0, f.Run((c, t) => f.Deliveries.Get(c, t, future))!.Attempts);
        Assert.False(f.Run((c, t) => f.Deliveries.Claim(c, t, future + 1000, 0, T0, Lease)));
        var done = Pending(f, T0);
        Assert.True(f.Run((c, t) => f.Deliveries.MarkSent(c, t, done, T0)));
        Assert.False(f.Run((c, t) => f.Deliveries.Claim(c, t, done, 0, T0, Lease)));
        Assert.Throws<ArgumentOutOfRangeException>(() => f.Run((c, t) => f.Deliveries.Claim(c, t, done, -1, T0, Lease)));
        Assert.Throws<ArgumentOutOfRangeException>(() => f.Run((c, t) => f.Deliveries.Claim(c, t, done, 0, T0, TimeSpan.Zero)));
    }

    [PostgresFact]
    public void Two_competing_claims_on_two_connections_succeed_once()
    {
        using var f = new NotificationFixture();
        var id = Pending(f, T0);
        using var first = f.Open(); using var second = f.Open();
        using var firstTx = f.Provider.BeginWriteTransaction(first, TimeSpan.FromSeconds(10));
        Assert.True(f.Deliveries.Claim(first, firstTx, id, 0, T0, Lease));
        firstTx.Commit();
        using var secondTx = f.Provider.BeginWriteTransaction(second, TimeSpan.FromSeconds(10));
        Assert.False(f.Deliveries.Claim(second, secondTx, id, 0, T0, Lease));
        secondTx.Commit();
        Assert.Equal(1, f.Run((c, t) => f.Deliveries.Get(c, t, id))!.Attempts);
    }

    [PostgresFact]
    public async Task A_claim_waiting_on_an_uncommitted_claim_loses_without_the_writer_gate()
    {
        using var f = new NotificationFixture();
        var id = Pending(f, T0);
        using var first = f.Open(); using var second = f.Open();
        using var firstTx = first.BeginTransaction();
        Assert.True(f.Deliveries.Claim(first, firstTx, id, 0, T0, Lease));
        var competing = Task.Run(() =>
        {
            using var secondTx = second.BeginTransaction();
            var won = f.Deliveries.Claim(second, secondTx, id, 0, T0, Lease);
            secondTx.Commit();
            return won;
        });
        await Task.Delay(300); // the competing UPDATE now waits on the row lock
        Assert.False(competing.IsCompleted);
        firstTx.Commit();
        Assert.False(await competing);
        Assert.Equal(1, f.Run((c, t) => f.Deliveries.Get(c, t, id))!.Attempts);
    }

    [PostgresFact]
    public async Task Concurrent_claims_from_many_connections_succeed_exactly_once()
    {
        using var f = new NotificationFixture();
        var id = Pending(f, T0);
        using var start = new ManualResetEventSlim(false);
        var claims = Enumerable.Range(0, 4).Select(_ => Task.Run(() =>
        {
            using var connection = f.Open();
            start.Wait();
            using var transaction = f.Provider.BeginWriteTransaction(connection, TimeSpan.FromSeconds(20));
            var won = f.Deliveries.Claim(connection, transaction, id, 0, T0, Lease);
            transaction.Commit();
            return won;
        })).ToArray();
        start.Set();
        var results = await Task.WhenAll(claims);
        Assert.Single(results, won => won);
        Assert.Equal(1, f.Run((c, t) => f.Deliveries.Get(c, t, id))!.Attempts);
    }

    [PostgresFact]
    public void MarkSent_ends_the_row_keeps_the_last_error_and_cannot_repeat()
    {
        using var f = new NotificationFixture();
        var id = Pending(f, T0);
        Assert.True(f.Run((c, t) => f.Deliveries.Claim(c, t, id, 0, T0, Lease)));
        Assert.True(f.Run((c, t) => f.Deliveries.Retry(c, t, id, "Unavailable", T0.AddSeconds(30))));
        Assert.True(f.Run((c, t) => f.Deliveries.Claim(c, t, id, 1, T0.AddSeconds(30), Lease)));
        var sentAt = T0.AddSeconds(31).AddMilliseconds(7);
        Assert.True(f.Run((c, t) => f.Deliveries.MarkSent(c, t, id, sentAt)));
        var row = f.Run((c, t) => f.Deliveries.Get(c, t, id))!;
        Assert.Equal(DeliveryStatus.Sent, row.Status);
        Assert.Equal(2, row.Attempts);
        Assert.Equal(sentAt, row.SentAt);
        Assert.Null(row.NextAttemptAt);
        Assert.Equal("Unavailable", row.LastError);
        Assert.False(f.Run((c, t) => f.Deliveries.MarkSent(c, t, id, T0.AddHours(1))));
        Assert.False(f.Run((c, t) => f.Deliveries.Retry(c, t, id, "late", T0)));
        Assert.False(f.Run((c, t) => f.Deliveries.Fail(c, t, id, "late")));
        Assert.Equal(sentAt, f.Run((c, t) => f.Deliveries.Get(c, t, id))!.SentAt);
        Assert.Empty(f.Run((c, t) => f.Deliveries.Due(c, t, T0.AddDays(1), 50)));
    }

    [PostgresFact]
    public void Retry_keeps_the_row_pending_with_the_error_and_the_next_time()
    {
        using var f = new NotificationFixture();
        var id = Pending(f, T0);
        Assert.True(f.Run((c, t) => f.Deliveries.Claim(c, t, id, 0, T0, Lease)));
        Assert.True(f.Run((c, t) => f.Deliveries.Retry(c, t, id, "Unavailable", T0.AddSeconds(30))));
        var row = f.Run((c, t) => f.Deliveries.Get(c, t, id))!;
        Assert.Equal(DeliveryStatus.Pending, row.Status);
        Assert.Equal(1, row.Attempts);
        Assert.Equal("Unavailable", row.LastError);
        Assert.Equal(T0.AddSeconds(30), row.NextAttemptAt);
        Assert.Empty(f.Run((c, t) => f.Deliveries.Due(c, t, T0.AddSeconds(29), 50)));
        Assert.Equal([id], f.Run((c, t) => f.Deliveries.Due(c, t, T0.AddSeconds(30), 50)).Select(d => d.Id));
    }

    [PostgresFact]
    public void Fail_ends_the_row_for_good_with_the_error()
    {
        using var f = new NotificationFixture();
        var id = Pending(f, T0);
        Assert.True(f.Run((c, t) => f.Deliveries.Fail(c, t, id, "Channel 'log' is not bound in infra/notifications.yaml.")));
        var row = f.Run((c, t) => f.Deliveries.Get(c, t, id))!;
        Assert.Equal(DeliveryStatus.Failed, row.Status);
        Assert.Equal(0, row.Attempts);
        Assert.Equal("Channel 'log' is not bound in infra/notifications.yaml.", row.LastError);
        Assert.Null(row.NextAttemptAt); Assert.Null(row.SentAt);
        Assert.False(f.Run((c, t) => f.Deliveries.Fail(c, t, id, "again")));
        Assert.False(f.Run((c, t) => f.Deliveries.MarkSent(c, t, id, T0)));
        Assert.False(f.Run((c, t) => f.Deliveries.Retry(c, t, id, "again", T0)));
        Assert.False(f.Run((c, t) => f.Deliveries.Claim(c, t, id, 0, T0.AddDays(1), Lease)));
        Assert.Empty(f.Run((c, t) => f.Deliveries.Due(c, t, T0.AddDays(1), 50)));
    }

    [PostgresFact]
    public void Five_failed_attempts_follow_the_claim_retry_fail_cycle()
    {
        using var f = new NotificationFixture();
        var id = Pending(f, T0);
        var now = T0;
        for (var attempt = 0; attempt < 5; attempt++)
        {
            Assert.True(f.Run((c, t) => f.Deliveries.Claim(c, t, id, attempt, now, Lease)));
            if (attempt < 4) { now = now.AddHours(1); Assert.True(f.Run((c, t) => f.Deliveries.Retry(c, t, id, "Unavailable", now))); }
            else Assert.True(f.Run((c, t) => f.Deliveries.Fail(c, t, id, "Unavailable")));
        }
        var row = f.Run((c, t) => f.Deliveries.Get(c, t, id))!;
        Assert.Equal((DeliveryStatus.Failed, 5, "Unavailable"), (row.Status, row.Attempts, row.LastError));
    }

    [PostgresFact]
    public void Details_answer_the_recipient_definition_entity_and_record_for_a_channel_message()
    {
        using var f = new NotificationFixture();
        var id = Pending(f, T0);
        var details = f.Run((c, t) => f.Deliveries.Details(c, t, id))!;
        Assert.Equal(id, details.Delivery.Id);
        Assert.Equal("log", details.Delivery.Channel);
        Assert.Equal("Catalogue.ProductAwaitsApproval", details.Notification.Definition);
        Assert.Equal("Catalogue.Product", details.Notification.Entity);
        Assert.Equal(7, details.Notification.RecordId);
        Assert.Equal("catalogue.notifications.productAwaitsApproval", details.Notification.MessageKey);
        Assert.Equal(("dev:manager", "Manager", "manager@example.test"), (details.Recipient.Subject, details.Recipient.DisplayName, details.Recipient.Email));
        Assert.Equal(f.UserId, details.Recipient.Id);
        Assert.Null(f.Run((c, t) => f.Deliveries.Details(c, t, id + 1000)));
    }
}
