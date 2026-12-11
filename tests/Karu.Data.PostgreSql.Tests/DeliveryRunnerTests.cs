using Karu.Data.Notifications;
using Karu.Extensions.Sdk;
using Karu.Metamodel.Infra;
using Xunit;

namespace Karu.Data.PostgreSql.Tests;

/// <summary>add-notifications group 9: the delivery runner over a migrated PostgreSQL database, an injected clock (the run time is
/// passed in) and in-test adapters. The PostgreSQL twin in Karu.Data.PostgreSql.Tests runs the same scenarios.</summary>
public sealed class DeliveryRunnerTests
{
    static readonly DateTime T0 = new(2026, 11, 11, 10, 0, 0, 0, DateTimeKind.Utc);

    /// <summary>Answers from a script (the last answer repeats), records every message, optionally waits.</summary>
    sealed class Adapter(params ChannelResult[] script) : INotificationChannel
    {
        int _calls;
        public List<ChannelMessage> Received { get; } = [];
        public TimeSpan Delay { get; init; }
        public Exception? Throws { get; init; }
        public int Calls => Volatile.Read(ref _calls);

        public async Task<ChannelResult> SendAsync(ChannelMessage message, CancellationToken cancellationToken)
        {
            lock (Received) Received.Add(message);
            var n = Interlocked.Increment(ref _calls);
            if (Delay > TimeSpan.Zero) await Task.Delay(Delay, cancellationToken);
            if (Throws is not null) throw Throws;
            return script[Math.Min(n, script.Length) - 1];
        }
    }

    static NotificationBindingDef Binding(bool withLog = true) => new(
        withLog ? [new("inApp", "InAppChannel"), new("log", "CapturingChannel")] : [new("inApp", "InAppChannel")],
        withLog ? ["inApp", "log"] : ["inApp"]);

    static DeliveryRunner Runner(NotificationFixture f, Adapter? adapter, bool withLog = true, TimeSpan? timeout = null, TimeSpan? lease = null,
        Func<string, RecordKey, string?>? link = null) =>
        new(f.Provider, Binding(withLog), adapter is null ? new Dictionary<string, INotificationChannel>() : new() { ["log"] = adapter },
            link ?? ((entity, id) => $"/{entity}/{id}"), timeout, lease);

    static long Pending(NotificationFixture f, DateTime? due = null, long? channel = null, long? user = null)
    {
        var notification = f.Add(user ?? f.UserId, T0, [new NewDelivery(channel ?? f.LogId, DeliveryStatus.Pending, 0, due ?? T0, null)]);
        return f.Run((c, t) => f.Deliveries.ForNotification(c, t, notification)).Single().Id;
    }

    static DeliveryRow Row(NotificationFixture f, long id) => f.Run((c, t) => f.Deliveries.Get(c, t, id))!;

    [PostgresFact]
    public async Task Recovers_on_the_third_attempt()
    {
        using var f = new NotificationFixture();
        var id = Pending(f);
        var adapter = new Adapter(ChannelResult.Failed("Unavailable"), ChannelResult.Failed("Unavailable"), ChannelResult.Sent());
        var runner = Runner(f, adapter);

        Assert.Equal(new DeliveryRunSummary(0, 1, 0, 0), await runner.RunOnceAsync(T0));
        var first = Row(f, id);
        Assert.Equal((DeliveryStatus.Pending, 1, "Unavailable", T0.AddSeconds(30)), (first.Status, first.Attempts, first.LastError, first.NextAttemptAt));

        Assert.Equal(new DeliveryRunSummary(0, 0, 0, 0), await runner.RunOnceAsync(T0.AddSeconds(29)));
        Assert.Equal(1, adapter.Calls);

        Assert.Equal(new DeliveryRunSummary(0, 1, 0, 0), await runner.RunOnceAsync(T0.AddSeconds(30)));
        var second = Row(f, id);
        Assert.Equal((DeliveryStatus.Pending, 2, "Unavailable", T0.AddSeconds(30).AddMinutes(2)), (second.Status, second.Attempts, second.LastError, second.NextAttemptAt));

        var done = T0.AddSeconds(30).AddMinutes(2);
        Assert.Equal(new DeliveryRunSummary(1, 0, 0, 0), await runner.RunOnceAsync(done));
        var third = Row(f, id);
        Assert.Equal((DeliveryStatus.Sent, 3, "Unavailable", (DateTime?)null, (DateTime?)done), (third.Status, third.Attempts, third.LastError, third.NextAttemptAt, third.SentAt));
        Assert.Equal(3, adapter.Calls);
    }

    [PostgresFact]
    public async Task Gives_up_after_five_attempts_with_the_backoff_30s_2min_10min_1h_and_never_sends_again()
    {
        using var f = new NotificationFixture();
        var id = Pending(f);
        var adapter = new Adapter(ChannelResult.Failed("Unavailable"), ChannelResult.Failed("Unavailable"), ChannelResult.Failed("Unavailable"),
            ChannelResult.Failed("Unavailable"), ChannelResult.Failed("Still down"));
        var runner = Runner(f, adapter);
        TimeSpan[] waits = [TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(10), TimeSpan.FromHours(1)];
        var now = T0;
        for (var attempt = 1; attempt <= 4; attempt++)
        {
            Assert.Equal(new DeliveryRunSummary(0, 1, 0, 0), await runner.RunOnceAsync(now));
            var row = Row(f, id);
            Assert.Equal((DeliveryStatus.Pending, attempt, now + waits[attempt - 1]), (row.Status, row.Attempts, row.NextAttemptAt!.Value));
            now += waits[attempt - 1];
        }
        Assert.Equal(new DeliveryRunSummary(0, 0, 1, 0), await runner.RunOnceAsync(now));
        var failed = Row(f, id);
        Assert.Equal((DeliveryStatus.Failed, 5, "Still down", (DateTime?)null, (DateTime?)null),
            (failed.Status, failed.Attempts, failed.LastError, failed.NextAttemptAt, failed.SentAt));

        Assert.Equal(new DeliveryRunSummary(0, 0, 0, 0), await runner.RunOnceAsync(now.AddDays(1)));
        Assert.Equal(5, adapter.Calls);
        Assert.Equal(failed, Row(f, id));
    }

    [PostgresFact]
    public async Task Two_workers_send_each_due_row_once()
    {
        using var f = new NotificationFixture();
        var ids = Enumerable.Range(0, 12).Select(_ => Pending(f)).ToArray();
        // One shared adapter that waits, so both workers read the same due rows before either has finished.
        var adapter = new Adapter(ChannelResult.Sent()) { Delay = TimeSpan.FromMilliseconds(50) };
        var a = Runner(f, adapter);
        var b = Runner(f, adapter);

        var runs = await Task.WhenAll(Task.Run(() => a.RunOnceAsync(T0)), Task.Run(() => b.RunOnceAsync(T0)));

        Assert.Equal(ids.Length, runs.Sum(r => r.Sent));
        Assert.Equal(ids.Length, adapter.Calls);
        Assert.Equal(ids.Length, adapter.Received.Select(m => m.NotificationId).Distinct().Count());
        Assert.All(ids, id => Assert.Equal((DeliveryStatus.Sent, 1), (Row(f, id).Status, Row(f, id).Attempts)));
    }

    [PostgresFact]
    public async Task Two_workers_racing_for_one_row_call_the_adapter_once()
    {
        using var f = new NotificationFixture();
        var id = Pending(f);
        var adapter = new Adapter(ChannelResult.Sent()) { Delay = TimeSpan.FromMilliseconds(100) };
        var runs = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Task.Run(() => Runner(f, adapter).RunOnceAsync(T0))));
        Assert.Equal(1, adapter.Calls);
        Assert.Equal(1, runs.Sum(r => r.Sent));
        Assert.Equal((DeliveryStatus.Sent, 1), (Row(f, id).Status, Row(f, id).Attempts));
    }

    [PostgresFact]
    public async Task Channel_removed_fails_pending_rows_without_a_claim_or_an_adapter_call()
    {
        using var f = new NotificationFixture();
        var id = Pending(f);
        var adapter = new Adapter(ChannelResult.Sent());
        var runner = Runner(f, adapter, withLog: false);

        Assert.Equal(new DeliveryRunSummary(0, 0, 1, 0), await runner.RunOnceAsync(T0));

        var row = Row(f, id);
        Assert.Equal((DeliveryStatus.Failed, 0, "Channel 'log' is not bound in infra/notifications.yaml.", (DateTime?)null),
            (row.Status, row.Attempts, row.LastError, row.NextAttemptAt));
        Assert.Equal(0, adapter.Calls);
        Assert.NotNull(f.Run((c, t) => f.Notifications.Find(c, t, row.NotificationId, f.UserId)));
    }

    [PostgresFact]
    public async Task A_bound_channel_without_an_adapter_instance_counts_as_unbound()
    {
        using var f = new NotificationFixture();
        var id = Pending(f);
        await Runner(f, null).RunOnceAsync(T0);
        Assert.Equal(("Channel 'log' is not bound in infra/notifications.yaml.", DeliveryStatus.Failed), (Row(f, id).LastError, Row(f, id).Status));
    }

    [PostgresFact]
    public async Task A_crash_between_send_and_result_resends_after_the_five_minute_lease()
    {
        using var f = new NotificationFixture();
        var id = Pending(f);
        // The crashed worker: it claimed the row (attempt 1, leased) and died before MarkSent.
        Assert.True(f.Run((c, t) => f.Deliveries.Claim(c, t, id, 0, T0, TimeSpan.FromMinutes(5))));
        var adapter = new Adapter(ChannelResult.Sent());
        var runner = Runner(f, adapter);

        Assert.Equal(0, (await runner.RunOnceAsync(T0.AddMinutes(4).AddSeconds(59))).Handled);
        Assert.Equal(0, adapter.Calls);

        Assert.Equal(new DeliveryRunSummary(1, 0, 0, 0), await runner.RunOnceAsync(T0.AddMinutes(5)));
        var row = Row(f, id);
        Assert.Equal((DeliveryStatus.Sent, 2, 1), (row.Status, row.Attempts, adapter.Calls));

        Assert.Equal(0, (await runner.RunOnceAsync(T0.AddDays(1))).Handled);
        Assert.Equal(1, adapter.Calls);
    }

    [PostgresFact]
    public async Task The_lease_is_the_runners_own_and_a_row_in_flight_is_not_sent_by_a_second_run()
    {
        using var f = new NotificationFixture();
        var id = Pending(f);
        var adapter = new Adapter(ChannelResult.Sent());
        await Runner(f, adapter, lease: TimeSpan.FromMinutes(1)).RunOnceAsync(T0, CancellationToken.None);
        Assert.Equal(DeliveryStatus.Sent, Row(f, id).Status);

        var id2 = Pending(f);
        Assert.True(f.Run((c, t) => f.Deliveries.Claim(c, t, id2, 0, T0, TimeSpan.FromMinutes(1))));
        Assert.Equal(0, (await Runner(f, adapter).RunOnceAsync(T0.AddSeconds(59))).Handled);
        Assert.Equal(1, (await Runner(f, adapter).RunOnceAsync(T0.AddMinutes(1))).Sent);
    }

    [PostgresFact]
    public async Task The_message_carries_recipient_definition_link_and_a_subject_cut_to_120_characters()
    {
        using var f = new NotificationFixture();
        var longText = new string('x', 130);
        var notification = f.Run((c, t) => f.Notifications.Insert(c, t,
            f.Notification(f.UserId, T0) with { MessageText = longText }, [new NewDelivery(f.LogId, DeliveryStatus.Pending, 0, T0, null)]));
        var shortNotification = f.Add(f.OtherUserId, T0, [new NewDelivery(f.LogId, DeliveryStatus.Pending, 0, T0, null)]);
        var noLink = f.Run((c, t) => f.Notifications.Insert(c, t, f.Notification(f.OtherUserId, T0, record: null),
            [new NewDelivery(f.LogId, DeliveryStatus.Pending, 0, T0, null)]));
        var adapter = new Adapter(ChannelResult.Sent());

        await Runner(f, adapter).RunOnceAsync(T0);

        var byId = adapter.Received.ToDictionary(m => m.NotificationId);
        var message = byId[notification];
        Assert.Equal("log", message.Channel);
        Assert.Equal("Catalogue.ProductAwaitsApproval", message.Definition);
        Assert.Equal(new ChannelRecipient("dev:manager", "Manager", "manager@example.test"), message.Recipient);
        Assert.Equal("catalogue.notifications.productAwaitsApproval", message.MessageKey);
        Assert.Equal("/Catalogue.Product/7", message.Link);
        Assert.Equal(longText, message.Body);
        Assert.Equal(120, message.Subject.Length);
        Assert.Equal(new string('x', 119) + "…", message.Subject);

        var small = byId[shortNotification];
        Assert.Equal("Product NT-1 (Lamp) awaits your approval", small.Subject);
        Assert.Equal(small.Subject, small.Body);
        Assert.Equal(new ChannelRecipient("dev:other", "Other", null), small.Recipient);
        Assert.Null(byId[noLink].Link);
    }

    [PostgresFact]
    public async Task A_link_function_answering_null_gives_a_message_without_a_link()
    {
        using var f = new NotificationFixture();
        Pending(f);
        var adapter = new Adapter(ChannelResult.Sent());
        await Runner(f, adapter, link: (_, _) => null).RunOnceAsync(T0);
        Assert.Null(Assert.Single(adapter.Received).Link);
    }

    [PostgresFact]
    public void Subject_keeps_short_texts_and_never_splits_a_surrogate_pair()
    {
        Assert.Equal(new string('a', 120), DeliveryRunner.SubjectOf(new string('a', 120)));
        Assert.Equal(new string('a', 119) + "…", DeliveryRunner.SubjectOf(new string('a', 121)));
        var pair = new string('a', 118) + "😀" + "tail";
        var cut = DeliveryRunner.SubjectOf(pair);
        Assert.Equal(new string('a', 118) + "…", cut);
    }

    [PostgresFact]
    public async Task A_throwing_adapter_is_a_failed_attempt_with_its_type_and_message()
    {
        using var f = new NotificationFixture();
        var id = Pending(f);
        await Runner(f, new Adapter(ChannelResult.Sent()) { Throws = new TimeoutException("smtp") }).RunOnceAsync(T0);
        var row = Row(f, id);
        Assert.Equal((DeliveryStatus.Pending, 1, "TimeoutException: smtp"), (row.Status, row.Attempts, row.LastError));
    }

    [PostgresFact]
    public async Task A_slow_adapter_times_out_with_the_runners_own_timeout()
    {
        using var f = new NotificationFixture();
        var id = Pending(f);
        var runner = Runner(f, new Adapter(ChannelResult.Sent()) { Delay = TimeSpan.FromSeconds(10) }, timeout: TimeSpan.FromMilliseconds(200));
        var watch = System.Diagnostics.Stopwatch.StartNew();
        await runner.RunOnceAsync(T0);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), $"took {watch.Elapsed}");
        var row = Row(f, id);
        Assert.Equal((DeliveryStatus.Pending, 1, "Timed out after 0.2 s.", (DateTime?)T0.AddSeconds(30)), (row.Status, row.Attempts, row.LastError, row.NextAttemptAt));
    }

    [PostgresFact]
    public async Task Rows_that_are_not_due_sent_or_failed_are_left_alone_and_oldest_goes_first()
    {
        using var f = new NotificationFixture();
        var late = Pending(f, T0.AddMinutes(-1));
        var oldest = Pending(f, T0.AddMinutes(-10));
        var future = Pending(f, T0.AddMilliseconds(1));
        var sent = Pending(f, T0.AddMinutes(-20));
        f.Run((c, t) => f.Deliveries.MarkSent(c, t, sent, T0));
        var failed = Pending(f, T0.AddMinutes(-30));
        f.Run((c, t) => f.Deliveries.Fail(c, t, failed, "x"));
        var adapter = new Adapter(ChannelResult.Sent());

        Assert.Equal(2, (await Runner(f, adapter).RunOnceAsync(T0)).Sent);

        Assert.Equal(2, adapter.Calls);
        Assert.Equal([f.Run((c, t) => f.Deliveries.Get(c, t, oldest))!.NotificationId, f.Run((c, t) => f.Deliveries.Get(c, t, late))!.NotificationId],
            adapter.Received.Select(m => m.NotificationId));
        Assert.Equal((DeliveryStatus.Pending, 0), (Row(f, future).Status, Row(f, future).Attempts));
        Assert.Equal((DeliveryStatus.Failed, 0), (Row(f, failed).Status, Row(f, failed).Attempts));
    }

    [PostgresFact]
    public async Task A_pending_row_of_the_in_app_channel_is_settled_without_a_send()
    {
        using var f = new NotificationFixture();
        var id = Pending(f, channel: f.InAppId);
        var adapter = new Adapter(ChannelResult.Sent());
        Assert.Equal(1, (await Runner(f, adapter).RunOnceAsync(T0)).Sent);
        Assert.Equal((DeliveryStatus.Sent, 0), (Row(f, id).Status, Row(f, id).Attempts));
        Assert.Equal(0, adapter.Calls);
    }

    [PostgresFact]
    public async Task Cancellation_propagates_and_a_non_utc_time_is_refused()
    {
        using var f = new NotificationFixture();
        Pending(f);
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Runner(f, new Adapter(ChannelResult.Sent())).RunOnceAsync(T0, cts.Token));
        await Assert.ThrowsAsync<ArgumentException>(() => Runner(f, null).RunOnceAsync(DateTime.Now.AddYears(1)));
    }

    [PostgresFact]
    public async Task A_database_error_on_one_row_is_reported_and_the_run_goes_on()
    {
        using var f = new NotificationFixture();
        var broken = Pending(f);
        var good = Pending(f);
        // The link function throws once, after the claim: a row that breaks after its claim.
        var linkCalls = 0;
        var errors = new List<(long, Exception)>();
        var adapter = new Adapter(ChannelResult.Sent());
        var runner = new DeliveryRunner(f.Provider, Binding(), new Dictionary<string, INotificationChannel> { ["log"] = adapter },
            (_, _) => Interlocked.Increment(ref linkCalls) == 1 ? throw new InvalidOperationException("link") : "/x", onError: (id, e) => errors.Add((id, e)));
        var summary = await runner.RunOnceAsync(T0);
        Assert.Single(errors);
        Assert.Equal(broken, errors[0].Item1);
        Assert.Equal(1, summary.Sent);
        Assert.Equal(DeliveryStatus.Sent, Row(f, good).Status);
        // The failed one stays leased (attempt counted) and is tried again after the lease.
        Assert.Equal((DeliveryStatus.Pending, 1), (Row(f, broken).Status, Row(f, broken).Attempts));
        Assert.Equal(1, (await runner.RunOnceAsync(T0.AddMinutes(5))).Sent);
    }
}
