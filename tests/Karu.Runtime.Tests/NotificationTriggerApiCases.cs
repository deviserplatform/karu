using System.Net;
using System.Net.Http.Json;

namespace Karu.Runtime.Tests;

/// <summary>
/// add-notifications group 7 over HTTP on fixtures/notifications (tasks 7.1 to 7.3; spec "notifications": event triggers,
/// approval triggers, recipient resolution, the business transaction). Notifications are asserted from the platform tables.
/// Each case runs on SQLite and, through <see cref="PostgresNotificationTriggerApiTests"/>, on PostgreSQL.
/// </summary>
internal static class NotificationTriggerApiCases
{
    private static readonly string[] Users = ["manager.dev", "admin.dev", "finance.dev", "sales.dev"];

    private static async Task<Dictionary<string, HttpClient>> SignInAll(Microsoft.AspNetCore.Builder.WebApplication app, params string[] users)
    {
        var clients = new Dictionary<string, HttpClient>();
        foreach (var user in users.Length == 0 ? Users : users) clients[user] = await NotificationTriggerApiFixture.SignedIn(app, user);
        return clients;
    }

    /// <summary>"Step activation", "Completed after approval" and the second step's `requested`: the whole life of one run.
    /// ghost.dev (Sales, never signed in) is told nothing.</summary>
    public static async Task ApprovalLifecycle(bool postgres)
    {
        using var f = new NotificationTriggerApiFixture(postgres); await using var app = f.Build(); await app.StartAsync();
        var c = await SignInAll(app);

        var id = await NotificationTriggerApiFixture.CreateProduct(c["manager.dev"], "NT-1");

        // Recipients come in user id order, which here is sign-in order; the set is what matters.
        Assert.Equal(
        [
            "ProductAwaitsApproval → admin.dev: Product NT-1 (Lamp) awaits your approval",
            "ProductAwaitsApproval → manager.dev: Product NT-1 (Lamp) awaits your approval",
        ], f.Lines().Order().ToList());
        Assert.All(f.Notifications(), n => Assert.Equal(("Catalogue.Product", (long?)id, "catalogue.notifications.productAwaitsApproval"), (n.Entity, n.RecordId, n.Key)));

        var before = f.Lines().Count;
        using (var step1 = await NotificationTriggerApiFixture.Decide(c["admin.dev"], id)) Assert.Equal(HttpStatusCode.OK, step1.StatusCode);
        Assert.Equal(
        [
            "ProductDecided → manager.dev: A decision was made on NT-1",
            "FinanceAwaitsApproval → finance.dev: Product NT-1 awaits finance",
        ], f.Lines().Skip(before).ToList());

        before = f.Lines().Count;
        using (var step2 = await NotificationTriggerApiFixture.Decide(c["finance.dev"], id)) Assert.Equal(HttpStatusCode.OK, step2.StatusCode);
        Assert.Equal(
        [
            "ProductDecided → manager.dev: A decision was made on NT-1",
            "ProductApprovalDone → manager.dev: Product NT-1 is Active",
        ], f.Lines().Skip(before).ToList());
        Assert.DoesNotContain(f.Notifications(), n => n.Recipient == "ghost.dev" || n.Recipient == "sales.dev");
        Assert.Equal(f.Count("karu_notification"), f.Count("karu_notification_delivery WHERE status = 'Sent'"));
    }

    /// <summary>`decided` on reject, then `completed` with the product still Draft; no second step is requested.</summary>
    public static async Task Rejection(bool postgres)
    {
        using var f = new NotificationTriggerApiFixture(postgres); await using var app = f.Build(); await app.StartAsync();
        var c = await SignInAll(app);
        var id = await NotificationTriggerApiFixture.CreateProduct(c["manager.dev"], "NT-2");
        var before = f.Lines().Count;

        using (var r = await NotificationTriggerApiFixture.Decide(c["admin.dev"], id, "Rejected")) Assert.Equal(HttpStatusCode.OK, r.StatusCode);

        Assert.Equal(
        [
            "ProductDecided → manager.dev: A decision was made on NT-2",
            "ProductApprovalDone → manager.dev: Product NT-2 is Draft",
        ], f.Lines().Skip(before).ToList());
    }

    /// <summary>"Repricing notifies Sales" (manager.dev has the Sales role too, the acting user is included), "Event
    /// without subscribers", and role members who never signed in get none.</summary>
    public static async Task EventTriggers(bool postgres)
    {
        using var f = new NotificationTriggerApiFixture(postgres); await using var app = f.Build(); await app.StartAsync();
        var c = await SignInAll(app);
        var id = await NotificationTriggerApiFixture.CreateProduct(c["manager.dev"], "NT-3");
        var before = f.Lines().Count;

        using (var r = await NotificationTriggerApiFixture.Command(c["manager.dev"], "RepriceProduct", id, new { price = 12.5m })) Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal(
        [
            "ProductRepricedNotice → manager.dev: Product NT-3 costs 12.50 now",
            "ProductRepricedNotice → sales.dev: Product NT-3 costs 12.50 now",
        ], f.Lines().Skip(before).Order().ToList());
        Assert.All(f.Notifications().Skip(before), n => Assert.Equal(("Catalogue.Product", (long?)id), (n.Entity, n.RecordId)));

        before = f.Lines().Count;
        using (var r = await NotificationTriggerApiFixture.Command(c["manager.dev"], "PingProduct", id)) Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal(
        [
            "ProductPingedNotice → manager.dev: Product NT-3 was pinged",
            "ProductPingedNotice → sales.dev: Product NT-3 was pinged",
        ], f.Lines().Skip(before).Order().ToList());

        // Implicit update fires no rule.
        before = f.Lines().Count;
        using (var r = await c["manager.dev"].PutAsJsonAsync($"/api/data/catalogue/Product/{id}", new { sku = "NT-3", name = "Renamed", price = 12.5m, note = "x" }))
            Assert.True(r.StatusCode == HttpStatusCode.OK, await r.Content.ReadAsStringAsync());
        Assert.Equal(before, f.Lines().Count);
    }

    /// <summary>"Subscriber failure after a notification": the first event's rule fired, the second event's subscriber
    /// refuses; 422 `subscriber`, price unchanged, no notification of that command.</summary>
    public static async Task SubscriberFailureAfterANotification(bool postgres)
    {
        using var f = new NotificationTriggerApiFixture(postgres); await using var app = f.Build(); await app.StartAsync();
        var c = await SignInAll(app);
        var id = await NotificationTriggerApiFixture.CreateProduct(c["manager.dev"], "NT-4");
        var before = f.Lines();

        using var r = await NotificationTriggerApiFixture.Command(c["manager.dev"], "RepriceThenRefuse", id, new { price = 99m });

        Assert.Equal(HttpStatusCode.UnprocessableEntity, r.StatusCode);
        Assert.Equal("subscriber", (await NotificationTriggerApiFixture.Json(r)).GetProperty("errors")[0].GetProperty("code").GetString());
        Assert.Equal(before, f.Lines());
        using var read = await c["manager.dev"].GetAsync($"/api/data/catalogue/Product/{id}");
        Assert.Equal("10.50", (await NotificationTriggerApiFixture.Json(read)).GetProperty("price").GetString());
        using var plain = await NotificationTriggerApiFixture.Command(c["manager.dev"], "RefuseProduct", id);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, plain.StatusCode);
        Assert.Equal(before, f.Lines());
    }

    /// <summary>"Rolled-back decision notifies nobody": nobody holds Finance (finance.dev never signed in), so the first
    /// decision cannot activate step two (422 `approvalUnavailable`); no `decided` or `requested` row, assignment still pending.</summary>
    public static async Task RolledBackDecisionNotifiesNobody(bool postgres)
    {
        using var f = new NotificationTriggerApiFixture(postgres); await using var app = f.Build(); await app.StartAsync();
        var c = await SignInAll(app, "manager.dev", "admin.dev");
        var id = await NotificationTriggerApiFixture.CreateProduct(c["manager.dev"], "NT-5");
        var before = f.Lines();
        var deliveries = f.Count("karu_notification_delivery");
        Assert.Equal(2, before.Count);

        using var r = await NotificationTriggerApiFixture.Decide(c["admin.dev"], id);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, r.StatusCode);
        Assert.Equal("approvalUnavailable", (await NotificationTriggerApiFixture.Json(r)).GetProperty("errors")[0].GetProperty("code").GetString());
        Assert.Equal(before, f.Lines());
        Assert.Equal(deliveries, f.Count("karu_notification_delivery"));
        Assert.Equal(2, f.Count("karu_approval_assignment WHERE status = 'Pending'"));
    }

    /// <summary>"Insert failure": the database refuses the notification insert; the command answers a server error and
    /// neither the price change nor a notification commits.</summary>
    public static async Task InsertFailure(bool postgres)
    {
        using var f = new NotificationTriggerApiFixture(postgres); await using var app = f.Build(); await app.StartAsync();
        var c = await SignInAll(app);
        var id = await NotificationTriggerApiFixture.CreateProduct(c["manager.dev"], "NT-6");
        var before = f.Lines();
        f.InstallInsertFailure();

        using var r = await NotificationTriggerApiFixture.Command(c["manager.dev"], "RepriceProduct", id, new { price = 12.5m });

        Assert.True((int)r.StatusCode >= 500, $"{(int)r.StatusCode}");
        Assert.DoesNotContain("private injected", await r.Content.ReadAsStringAsync());
        Assert.Equal(before, f.Lines());
        using var read = await c["manager.dev"].GetAsync($"/api/data/catalogue/Product/{id}");
        Assert.Equal("10.50", (await NotificationTriggerApiFixture.Json(read)).GetProperty("price").GetString());

        // A creation fails whole too: no product, no run, no notification.
        using var created = await c["manager.dev"].PostAsJsonAsync("/api/data/catalogue/Product", new { sku = "NT-7", name = "Lamp", price = 1m });
        Assert.True((int)created.StatusCode >= 500, $"{(int)created.StatusCode}");
        Assert.Equal("0", f.Scalar("SELECT COUNT(*) FROM catalogue_product WHERE sku = 'NT-7'"));
        Assert.Equal(before, f.Lines());
    }
}
