using Dapper;
using Karu.Data.Platform;

namespace Karu.Data.SqlServer.Tests;

/// <summary>sqlserver-dialect "Concurrent first sign-in on SQL Server" (design D13).</summary>
public sealed class UserStoreConcurrencyTests(MigratedPlatform platform) : IClassFixture<MigratedPlatform>
{
    [DbFact]
    public void Two_first_sign_ins_at_once_give_one_row_and_the_same_id()
    {
        var db = platform.Db;
        var users = new PlatformUserStore(db.Provider);
        var prefix = Guid.NewGuid().ToString("N");
        for (var round = 0; round < 20; round++)
        {
            var subject = "dev:racer-" + prefix + "-" + round;
            using var barrier = new Barrier(2);
            PlatformUser Run(string name) => Task.Run(() =>
            {
                barrier.SignalAndWait();
                return users.Upsert(subject, name, name + "@example.test");
            }).GetAwaiter().GetResult();
            var first = Task.Run(() => Run("one"));
            var second = Task.Run(() => Run("two"));
            Task.WaitAll(first, second);

            Assert.Equal(first.Result.Id, second.Result.Id);
            using var c = db.Open();
            Assert.Equal(1, c.QuerySingle<int>("SELECT COUNT(*) FROM karu_user WHERE subject = @subject", new { subject }));
            // The row holds one of the two names; the later writer wins.
            Assert.Contains(c.QuerySingle<string>("SELECT display_name FROM karu_user WHERE subject = @subject", new { subject }), new[] { "one", "two" });
        }
        using var all = db.Open();
        Assert.Equal(20, all.QuerySingle<int>("SELECT COUNT(*) FROM karu_user WHERE subject LIKE @p", new { p = "dev:racer-" + prefix + "-%" }));
    }

    [DbFact]
    public void A_repeat_sign_in_updates_the_row_and_keeps_the_first_seen_time()
    {
        var db = platform.Db;
        var tag = Guid.NewGuid().ToString("N");
        var clock = new Clock(new DateTimeOffset(2026, 11, 1, 8, 0, 0, 123, TimeSpan.Zero));
        var users = new PlatformUserStore(db.Provider, clock);
        var first = users.Upsert("dev:ann-" + tag, "Ann", null);
        clock.Now = clock.Now.AddHours(2);
        var again = users.Upsert("dev:ann-" + tag, "Ann B.", "ann@example.test");

        Assert.Equal(first.Id, again.Id);
        Assert.Equal("Ann B.", again.DisplayName);
        Assert.Equal("ann@example.test", again.Email);
        Assert.Equal(first.FirstSeenAt, again.FirstSeenAt);
        Assert.Equal(first.FirstSeenAt.AddHours(2), again.LastSeenAt);
        Assert.Null(first.Email);
        // A second subject that differs only in case is another user (binary collation).
        Assert.NotEqual(first.Id, users.Upsert("dev:ANN-" + tag, "Ann", null).Id);
    }

    private sealed class Clock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;
        public override DateTimeOffset GetUtcNow() => Now;
    }
}
