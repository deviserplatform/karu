using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dapper;
using Karu.Data.Dialect;
using Karu.Data.Notifications;
using Karu.Data.PostgreSql;
using Karu.Data.Sqlite;
using Karu.Runtime;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Karu.Runtime.Tests;

/// <summary>
/// A runtime over a temp copy of fixtures/notification-channels on SQLite or, with <c>postgres: true</c>, on a fresh
/// PostgreSQL schema (add-notifications group 9). The adapters of the
/// fixture's extension project leave their calls in <c>&lt;adapter&gt;.calls</c> files next to their assembly, so each copy has
/// its own record. The binding's defaults are chosen per test.
/// </summary>
internal sealed class ChannelsFixture : IDisposable
{
    private readonly PgSchema? schema;
    private readonly string connectionVariable = TestSupport.NewConnectionVariable();
    public string Root { get; }
    public IDialectProvider Provider { get; }
    public bool Postgres => schema is not null;

    /// <summary>A unique prefix of this copy's skus: the adapters record into shared files, the tests read their own lines by it.</summary>
    public const string Plain = "notification-channels-plain";
    public string Tag { get; } = Guid.NewGuid().ToString("N")[..8];
    public string Sku(string name) => $"{Tag}-{name}";

    /// <param name="defaults">The default channels, for example <c>inApp, capture</c>.</param>
    /// <param name="extraChannels">More lines under <c>channels:</c> (each two spaces indented, newline ended).</param>
    /// <param name="fixture">notification-channels (roles, rules, adapters) or notification-channels-plain (no roles, no
    /// devIdentity, no extensions: it may start outside Development).</param>
    public ChannelsFixture(string defaults = "inApp, capture", string extraChannels = "", string fixture = "notification-channels", bool postgres = false)
    {
        if (postgres) schema = new PgSchema();
        Root = TestSupport.CopyFixture(fixture, root =>
        {
            if (Directory.Exists(Path.Combine(root, "extensions"))) ExtensionFixture.SourcesBeforeBuild(root);
            var binding = Path.Combine(root, "infra", "notifications.yaml");
            var text = System.Text.RegularExpressions.Regex.Replace(File.ReadAllText(binding), @"defaults: \{ channels: \[[^\]]*\] \}", $"defaults: {{ channels: [{defaults}] }}");
            File.WriteAllText(binding, text.Replace("defaults:", extraChannels + "defaults:"));
            if (postgres) TestSupport.AddPostgresDataSource(root, connectionVariable);
        });
        Provider = postgres ? new PostgreSqlProvider(schema!.ConnectionString) : new SqliteProvider(TestSupport.DatabaseOf(Root));
        Provider.RegisterTypeHandlers();
        if (postgres) TestSupport.MigratePostgres(Root, schema!.ConnectionString); else TestSupport.Migrate(Root);
    }

    public static Func<string, string?> Env => n => n == "KARU_MODEL_COMMIT" ? RuntimeFactory.Commit : null;

    public WebApplication Build(ILoggerProvider? logs = null) => RuntimeHost.Build(new RuntimeOptions(Root, DataSource: Postgres ? "postgres" : null),
        TestSupport.Development("--urls", "http://127.0.0.1:0"), b => { b.ClearProviders(); if (logs is not null) b.AddProvider(logs); },
        n => n == connectionVariable ? schema?.ConnectionString : Env(n));

    public static async Task<HttpClient> SignedIn(WebApplication app, string user) =>
        await TestSupport.SignIn(new HttpClient(new HttpClientHandler { UseCookies = true }) { BaseAddress = new(app.Urls.Single()) }, user);

    public static async Task<(HttpStatusCode Status, long Id)> CreateProduct(HttpClient client, string sku)
    {
        using var r = await client.PostAsJsonAsync("/api/data/catalogue/Product", new { sku, name = "Lamp" });
        var id = r.StatusCode == HttpStatusCode.Created ? JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.GetProperty("id").GetInt64() : 0;
        return (r.StatusCode, id);
    }

    public List<long> NotificationIds()
    {
        using var c = Provider.Connections.Open();
        return c.Query<long>("SELECT id FROM karu_notification ORDER BY id").ToList();
    }

    /// <summary>Every delivery of every notification, in id order.</summary>
    public List<DeliveryRow> Deliveries()
    {
        var store = new DeliveryStore(Provider);
        using var c = Provider.Connections.Open();
        using var t = c.BeginTransaction();
        return NotificationIds().SelectMany(n => store.ForNotification(c, t, n)).OrderBy(d => d.Id).ToList();
    }

    public DeliveryRow? Delivery(string channel) => Deliveries().SingleOrDefault(d => d.Channel == channel);

    /// <summary>The lines an adapter recorded (notificationId, outcome, message JSON); empty when it was never called.</summary>
    public List<(long Id, string Outcome, JsonElement Message)> Calls(string adapter)
    {
        var file = Path.Combine(AppContext.BaseDirectory, adapter + ".calls");
        if (!File.Exists(file)) return [];
        using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = new StreamReader(stream);
        var lines = new List<(long, string, JsonElement)>();
        while (reader.ReadLine() is { Length: > 0 } line)
        {
            var p = line.Split('\t');
            var message = JsonDocument.Parse(p[2]).RootElement.Clone();
            if (message.GetProperty("body").GetString()!.Contains(Tag, StringComparison.Ordinal)) lines.Add((long.Parse(p[0]), p[1], message));
        }
        return lines;
    }

    /// <summary>Polls until <paramref name="condition"/> holds (the deadline only bounds a failure; a pass returns at once).</summary>
    public static async Task Until(Func<bool> condition, string what, int seconds = 10)
    {
        var deadline = DateTime.UtcNow.AddSeconds(seconds);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline) Assert.Fail($"Timed out waiting for {what}.");
            await Task.Delay(20);
        }
    }

    /// <summary>Moves the retry time of a Pending delivery into the past (what waiting out the backoff does), keeping its error.</summary>
    public void MakeDue(DeliveryRow row)
    {
        using var c = Provider.Connections.Open();
        using var t = c.BeginTransaction();
        Assert.True(new DeliveryStore(Provider).Retry(c, t, row.Id, row.LastError!, DateTime.UtcNow.AddMinutes(-1)));
        t.Commit();
    }

    public void Dispose()
    {
        (Provider as IDisposable)?.Dispose(); schema?.Dispose();
        try { Directory.Delete(Path.GetDirectoryName(Root)!, true); } catch (IOException) { }
    }
}

/// <summary>Tasks 9.2 and 9.4 over HTTP: delivery after commit, retries recorded on the delivery only, restart, the wake signal.</summary>
public sealed class NotificationDeliveryTests
{
    [Fact]
    public Task Fixture_adapter_delivers_through_the_runtime_shortly_after_the_commit_through_the_wake() => FixtureAdapterThroughTheWake(false);

    /// <summary>Shared with <see cref="PostgresNotificationDeliveryTests"/>.</summary>
    internal static async Task FixtureAdapterThroughTheWake(bool postgres)
    {
        using var f = new ChannelsFixture("inApp, capture", postgres: postgres);
        await using var app = f.Build(); await app.StartAsync();
        var manager = await ChannelsFixture.SignedIn(app, "manager.dev");

        var (status, id) = await ChannelsFixture.CreateProduct(manager, f.Sku("DL-1"));
        Assert.Equal(HttpStatusCode.Created, status);

        // The worker polls every 5 s; being Sent well before that proves the commit woke it. (The deadline only bounds a failure.)
        await ChannelsFixture.Until(() => f.Delivery("capture")?.Status == DeliveryStatus.Sent, "the capture delivery", seconds: 4);
        var call = Assert.Single(f.Calls("capture"));
        Assert.Equal("sent", call.Outcome);
        var message = call.Message;
        Assert.Equal("capture", message.GetProperty("channel").GetString());
        Assert.Equal("Catalogue.ProductAwaitsApproval", message.GetProperty("definition").GetString());
        Assert.Equal("dev:manager.dev", message.GetProperty("recipient").GetProperty("subject").GetString());
        Assert.Equal($"Product {f.Sku("DL-1")} (Lamp) awaits your approval", message.GetProperty("body").GetString());
        Assert.Equal($"Product {f.Sku("DL-1")} (Lamp) awaits your approval", message.GetProperty("subject").GetString());
        Assert.Equal("catalogue.notifications.productAwaitsApproval", message.GetProperty("messageKey").GetString());
        Assert.StartsWith("/", message.GetProperty("link").GetString());
        Assert.EndsWith($"/{id}", message.GetProperty("link").GetString());
        var inApp = f.Delivery("inApp")!;
        Assert.Equal(DeliveryStatus.Sent, inApp.Status); // Sent at insert; no adapter is involved
        var sent = f.Delivery("capture")!;
        Assert.Equal((DeliveryStatus.Sent, 1, (DateTime?)null), (sent.Status, sent.Attempts, sent.NextAttemptAt));
    }

    [Fact]
    public Task A_failing_adapter_leaves_the_write_201_and_only_the_delivery_records_the_failure() => FailingAdapterLeavesTheWrite(false);

    /// <summary>Shared with <see cref="PostgresNotificationDeliveryTests"/>.</summary>
    internal static async Task FailingAdapterLeavesTheWrite(bool postgres)
    {
        using var f = new ChannelsFixture("inApp, failing", postgres: postgres);
        await using var app = f.Build(); await app.StartAsync();
        var manager = await ChannelsFixture.SignedIn(app, "manager.dev");

        var (status, id) = await ChannelsFixture.CreateProduct(manager, f.Sku("DL-2"));
        Assert.Equal(HttpStatusCode.Created, status);

        // Claiming increments Attempts before the adapter runs; wait for its persisted outcome too.
        await ChannelsFixture.Until(() => f.Delivery("failing") is { Attempts: >= 1, LastError: not null }, "the failed attempt");
        var failing = f.Delivery("failing")!;
        Assert.Equal((DeliveryStatus.Pending, 1, "Server unreachable"), (failing.Status, failing.Attempts, failing.LastError));
        Assert.NotNull(failing.NextAttemptAt);
        Assert.InRange((failing.NextAttemptAt!.Value - DateTime.UtcNow).TotalSeconds, 20, 31); // 30 s backoff after the first failure
        // The business write and its notification stand; the in-app delivery is untouched by the failure.
        Assert.Single(f.NotificationIds());
        Assert.Equal(DeliveryStatus.Sent, f.Delivery("inApp")!.Status);
        using var get = await manager.GetAsync($"/api/data/catalogue/Product/{id}");
        Assert.Equal(HttpStatusCode.OK, get.StatusCode);
        using var unread = await manager.GetAsync("/api/notifications/unread");
        Assert.Equal(1, JsonDocument.Parse(await unread.Content.ReadAsStringAsync()).RootElement.GetProperty("count").GetInt32());
    }

    [Fact]
    public Task A_write_rolled_back_before_delivery_sends_nothing() => A_write_rolled_back_before_delivery_sends_nothingCase(false);

    /// <summary>Shared with <see cref="PostgresNotificationDeliveryTests"/>.</summary>
    internal static async Task A_write_rolled_back_before_delivery_sends_nothingCase(bool postgres)
    {
        using var f = new ChannelsFixture("inApp, capture", postgres: postgres);
        await using var app = f.Build(); await app.StartAsync();
        var manager = await ChannelsFixture.SignedIn(app, "manager.dev");
        await ChannelsFixture.SignedIn(app, "sales.dev"); // the refused event's rule would tell sales.dev

        var (_, id) = await ChannelsFixture.CreateProduct(manager, f.Sku("DL-3"));
        await ChannelsFixture.Until(() => f.Delivery("capture")?.Status == DeliveryStatus.Sent, "the first delivery");
        var before = f.NotificationIds();

        using var refused = await manager.PostAsJsonAsync($"/api/command/catalogue/RefuseProduct/{id}", new { });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, refused.StatusCode);
        Assert.Equal(before, f.NotificationIds());
        Assert.Equal(2, f.Deliveries().Count);

        // A later successful write wakes the worker; still only the committed notifications reach the adapter.
        var (_, second) = await ChannelsFixture.CreateProduct(manager, f.Sku("DL-3b"));
        await ChannelsFixture.Until(() => f.Calls("capture").Count == 2, "the second delivery");
        Assert.Equal([$"Product {f.Sku("DL-3")} (Lamp) awaits your approval", $"Product {f.Sku("DL-3b")} (Lamp) awaits your approval"],
            f.Calls("capture").Select(c => c.Message.GetProperty("body").GetString()!).ToList());
        Assert.DoesNotContain(f.Calls("capture"), c => c.Message.GetProperty("body").GetString()!.Contains("refused"));
        Assert.NotEqual(0, second);
    }

    [Fact]
    public Task A_slow_adapter_does_not_delay_the_response() => A_slow_adapter_does_not_delay_the_responseCase(false);

    /// <summary>Shared with <see cref="PostgresNotificationDeliveryTests"/>.</summary>
    internal static async Task A_slow_adapter_does_not_delay_the_responseCase(bool postgres)
    {
        using var f = new ChannelsFixture("inApp, slow", postgres: postgres);
        await using var app = f.Build(); await app.StartAsync();
        var manager = await ChannelsFixture.SignedIn(app, "manager.dev");

        var (status, _) = await ChannelsFixture.CreateProduct(manager, f.Sku("DL-4"));

        // The adapter takes 2 s; the response is back while the delivery is not Sent.
        Assert.Equal(HttpStatusCode.Created, status);
        Assert.NotEqual(DeliveryStatus.Sent, f.Delivery("slow")!.Status);
        await ChannelsFixture.Until(() => f.Delivery("slow")?.Status == DeliveryStatus.Sent, "the slow delivery");
        Assert.Equal(["started", "sent"], f.Calls("slow").Select(c => c.Outcome).ToList());
    }

    [Fact]
    public Task Pending_rows_are_resumed_after_a_restart() => Pending_rows_are_resumed_after_a_restartCase(false);

    /// <summary>Shared with <see cref="PostgresNotificationDeliveryTests"/>.</summary>
    internal static async Task Pending_rows_are_resumed_after_a_restartCase(bool postgres)
    {
        using var f = new ChannelsFixture("inApp, flaky", postgres: postgres);
        long notification;
        await using (var first = f.Build())
        {
            await first.StartAsync();
            var manager = await ChannelsFixture.SignedIn(first, "manager.dev");
            Assert.Equal(HttpStatusCode.Created, (await ChannelsFixture.CreateProduct(manager, f.Sku("DL-5"))).Status);
            // Claiming counts the attempt before the adapter runs; wait for its persisted outcome too.
            await ChannelsFixture.Until(() => f.Delivery("flaky") is { Attempts: 1, LastError: not null }, "the first, failed attempt");
            Assert.Equal((DeliveryStatus.Pending, "Mailbox busy"), (f.Delivery("flaky")!.Status, f.Delivery("flaky")!.LastError));
            notification = f.Delivery("flaky")!.NotificationId;
            await first.StopAsync();
        }
        f.MakeDue(f.Delivery("flaky")!); // the 30 s backoff has passed while the runtime was down

        await using var second = f.Build(); await second.StartAsync(); // no request: the worker's first run finds the row
        await ChannelsFixture.Until(() => f.Delivery("flaky")?.Status == DeliveryStatus.Sent, "the resumed delivery");
        var resumed = f.Delivery("flaky")!;
        Assert.Equal((DeliveryStatus.Sent, 2, notification), (resumed.Status, resumed.Attempts, resumed.NotificationId));
        Assert.Equal(["failed", "sent"], f.Calls("flaky").Select(c => c.Outcome).ToList());
    }

    [Fact]
    public Task A_row_that_is_not_yet_due_is_left_alone_by_a_restart() => A_row_that_is_not_yet_due_is_left_alone_by_a_restartCase(false);

    /// <summary>Shared with <see cref="PostgresNotificationDeliveryTests"/>.</summary>
    internal static async Task A_row_that_is_not_yet_due_is_left_alone_by_a_restartCase(bool postgres)
    {
        using var f = new ChannelsFixture("inApp, failing", postgres: postgres);
        await using (var first = f.Build())
        {
            await first.StartAsync();
            var manager = await ChannelsFixture.SignedIn(first, "manager.dev");
            await ChannelsFixture.CreateProduct(manager, f.Sku("DL-6"));
            await ChannelsFixture.Until(() => f.Delivery("failing") is { Attempts: 1, LastError: not null }, "the failed attempt");
            await first.StopAsync();
        }
        await using var second = f.Build(); await second.StartAsync();
        var manager2 = await ChannelsFixture.SignedIn(second, "manager.dev");
        await ChannelsFixture.CreateProduct(manager2, f.Sku("DL-6b")); // wakes the worker, which skips the first row (due in 30 s)
        await ChannelsFixture.Until(() => f.Deliveries().Count(d => d.Channel == "failing" && d is { Attempts: 1, LastError: not null }) == 2, "the second row's attempt");
        Assert.Equal(2, f.Calls("failing").Count);
    }

    [Fact]
    public Task Wake_never_throws_however_often_or_late_it_is_called_and_the_worker_stops_with_the_host() => Wake_never_throws_however_often_or_late_it_is_called_and_the_worker_stops_with_the_hostCase(false);

    /// <summary>Shared with <see cref="PostgresNotificationDeliveryTests"/>.</summary>
    internal static async Task Wake_never_throws_however_often_or_late_it_is_called_and_the_worker_stops_with_the_hostCase(bool postgres)
    {
        using var f = new ChannelsFixture("inApp, capture", postgres: postgres);
        var app = f.Build();
        await app.StartAsync();
        var worker = app.Services.GetRequiredService<NotificationDeliveryWorker>();
        Assert.Same(worker, app.Services.GetServices<IHostedService>().Single(s => s is NotificationDeliveryWorker));

        for (var i = 0; i < 10_000; i++) worker.Wake();
        Parallel.For(0, 10_000, _ => worker.Wake());

        await app.StopAsync();
        Assert.True(worker.ExecuteTask!.IsCompleted, "the worker stops with the host");
        for (var i = 0; i < 100; i++) worker.Wake();

        await app.DisposeAsync();
        for (var i = 0; i < 100; i++) worker.Wake();
        worker.Dispose();
        worker.Wake();
    }

    [Fact]
    public async Task A_model_without_rules_and_with_only_the_in_app_channel_has_no_worker()
    {
        var model = TestSupport.CopyFixture("catalogue-ui");
        TestSupport.Migrate(model);
        await using var app = RuntimeHost.Build(new RuntimeOptions(model), TestSupport.Development("--urls", "http://127.0.0.1:0"), b => b.ClearProviders(), ChannelsFixture.Env);
        Assert.Null(app.Services.GetService<NotificationDeliveryWorker>());
    }
}
