using Karu.Tests;
using Xunit;

namespace Karu.Data.PostgreSql.Tests;

public sealed class TestClockTests
{
    static readonly DateTimeOffset T0 = new(2026, 11, 13, 9, 0, 0, TimeSpan.FromHours(1));

    [Fact]
    public void Set_and_Advance_move_GetUtcNow_and_the_value_is_UTC()
    {
        var clock = new TestClock();
        clock.Set(T0);
        Assert.Equal(TimeSpan.Zero, clock.GetUtcNow().Offset);
        Assert.Equal(T0.UtcDateTime, clock.UtcNow);
        Assert.Equal(DateTimeKind.Utc, clock.UtcNow.Kind);
        clock.Advance(TimeSpan.FromMinutes(90));
        Assert.Equal(new DateTime(2026, 11, 13, 9, 30, 0, DateTimeKind.Utc), clock.UtcNow);
        clock.Set(new DateTime(2030, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        Assert.Equal(new DateTimeOffset(2030, 1, 1, 0, 0, 0, TimeSpan.Zero), clock.GetUtcNow());
        Assert.Throws<ArgumentException>(() => clock.Set(new DateTime(2030, 1, 1, 0, 0, 0, DateTimeKind.Local)));
        Assert.Throws<ArgumentException>(() => clock.Set(new DateTime(2030, 1, 1, 0, 0, 0, DateTimeKind.Unspecified)));
        Assert.Equal(new DateTimeOffset(2030, 1, 1, 0, 0, 0, TimeSpan.Zero), clock.GetUtcNow());
    }

    [Fact]
    public void The_time_stands_still_until_set_or_advanced()
    {
        var clock = new TestClock(T0);
        var first = clock.GetUtcNow();
        Thread.Sleep(20);
        Assert.Equal(first, clock.GetUtcNow());
    }

    [Fact]
    public async Task Timers_still_fire_in_real_time_whatever_the_test_time_is()
    {
        var clock = new TestClock(T0);
        using var fired = new SemaphoreSlim(0);
        using var timer = clock.CreateTimer(_ => fired.Release(), null, TimeSpan.FromMilliseconds(30), Timeout.InfiniteTimeSpan);
        Assert.True(await fired.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.Equal(T0.UtcDateTime, clock.UtcNow); // firing did not move the test time
    }

    [Fact]
    public async Task A_timer_does_not_fire_just_because_the_test_time_advances()
    {
        var clock = new TestClock(T0);
        using var fired = new SemaphoreSlim(0);
        using var timer = clock.CreateTimer(_ => fired.Release(), null, TimeSpan.FromHours(1), Timeout.InfiniteTimeSpan);
        clock.Advance(TimeSpan.FromDays(2));
        Assert.False(await fired.WaitAsync(TimeSpan.FromMilliseconds(200)));
    }
}
