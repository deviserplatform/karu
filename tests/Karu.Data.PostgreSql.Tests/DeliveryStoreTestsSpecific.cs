using Karu.Data.Notifications;
using Xunit;

namespace Karu.Data.PostgreSql.Tests;

public sealed class DeliveryStoreTestsSpecific
{
    static readonly DateTime T0 = new(2026, 11, 11, 10, 0, 0, 0, DateTimeKind.Utc);
    static readonly TimeSpan Lease = TimeSpan.FromMinutes(5);

    static long Pending(NotificationFixture f, DateTime next, long? channel = null)
    {
        var notification = f.Add(f.UserId, T0, [new NewDelivery(channel ?? f.LogId, DeliveryStatus.Pending, 0, next, null)]);
        return f.Run((c, t) => f.Deliveries.ForNotification(c, t, notification)).Single().Id;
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
}
