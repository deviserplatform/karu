using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dapper;
using Karu.Data.Notifications;
using Karu.Data.Sqlite;

namespace Karu.Runtime.Tests;

/// <summary>
/// add-notifications group 10 over a copy of the real sample (SQLite, Development, delivery worker running): the sample
/// rule <c>ProductAwaitsApproval</c> notifies the signed-in Managers, nobody else, and the sample binding delivers to
/// <c>inApp</c> and <c>log</c>. The runtime and its database are shared by the tests of this class, so every assertion
/// is relative to the products a test creates (a test-unique SKU) or to a count read before the action.
/// </summary>
public sealed class SampleNotificationApiTests(RuntimeFactory factory) : IClassFixture<RuntimeFactory>
{
    private const string Data = "/api/data/catalogue";
    private static long _brand, _category;
    private static readonly SemaphoreSlim Setup = new(1, 1);

    private static string Sku() => "NT-" + Guid.NewGuid().ToString("N")[..10];

    private async Task<HttpClient> Client(string user) => await TestSupport.SignIn(factory.CreateClient(), user);

    private static async Task<JsonElement> Json(HttpResponseMessage r, HttpStatusCode expected)
    {
        var text = await r.Content.ReadAsStringAsync();
        Assert.True(r.StatusCode == expected, $"{r.RequestMessage?.Method} {r.RequestMessage?.RequestUri}: {(int)r.StatusCode} {text}");
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    private async Task<long> CreateProduct(HttpClient creator, string sku, string name = "Lamp")
    {
        await Setup.WaitAsync();
        try
        {
            if (_modelOf != factory.ModelFolder)
            {
                _modelOf = factory.ModelFolder;
                _brand = (await Json(await creator.PostAsJsonAsync($"{Data}/Brand", new { name = "Lumina" }), HttpStatusCode.Created)).GetProperty("id").GetInt64();
                _category = (await Json(await creator.PostAsJsonAsync($"{Data}/Category", new { name = "Lamps" }), HttpStatusCode.Created)).GetProperty("id").GetInt64();
            }
        }
        finally { Setup.Release(); }
        var created = await Json(await creator.PostAsJsonAsync($"{Data}/Product",
            new { sku, name, brand = _brand, category = _category, price = "100.00", warrantyMonths = 12 }), HttpStatusCode.Created);
        return created.GetProperty("id").GetInt64();
    }

    private static string? _modelOf;

    private static async Task<int> Unread(HttpClient client) =>
        (await Json(await client.GetAsync("/api/notifications/unread"), HttpStatusCode.OK)).GetProperty("count").GetInt32();

    private static async Task<List<JsonElement>> Items(HttpClient client)
    {
        var page = await Json(await client.GetAsync("/api/notifications?size=100"), HttpStatusCode.OK);
        return [.. page.GetProperty("items").EnumerateArray()];
    }

    private static JsonElement? ForSku(IEnumerable<JsonElement> items, string sku) =>
        items.Where(i => i.GetProperty("message").GetProperty("text").GetString()!.Contains($"Product {sku} (", StringComparison.Ordinal))
             .Select(i => (JsonElement?)i).SingleOrDefault();

    // notifications "Step activation": manager.dev and admin.dev each get the text, committed with the product.
    [Fact]
    public async Task Creating_a_product_notifies_manager_dev_and_admin_dev_but_not_sales_dev()
    {
        var manager = await Client("manager.dev");
        var admin = await Client("admin.dev");
        var sales = await Client("sales.dev");
        var salesBefore = (await Items(sales)).Count;
        var sku = Sku();

        var id = await CreateProduct(manager, sku, "Desk lamp");

        foreach (var (user, client) in new[] { ("manager.dev", manager), ("admin.dev", admin) })
        {
            var item = ForSku(await Items(client), sku);
            Assert.True(item is not null, $"{user} got no notification for {sku}");
            Assert.Equal($"Product {sku} (Desk lamp) awaits your approval", item.Value.GetProperty("message").GetProperty("text").GetString());
            Assert.Equal("catalogue.notifications.productAwaitsApproval", item.Value.GetProperty("message").GetProperty("key").GetString());
            Assert.Equal("Catalogue.ProductAwaitsApproval", item.Value.GetProperty("definition").GetString());
            Assert.Equal(JsonValueKind.Null, item.Value.GetProperty("readAt").ValueKind);
            var record = item.Value.GetProperty("record");
            Assert.Equal(("Catalogue.Product", id), (record.GetProperty("entity").GetString(), record.GetProperty("id").GetInt64()));
        }

        // sales.dev holds the role Sales only: no notification and the same count as before.
        Assert.DoesNotContain(await Items(sales), i => i.GetProperty("message").GetProperty("text").GetString()!.Contains(sku, StringComparison.Ordinal));
        Assert.Equal(salesBefore, (await Items(sales)).Count);
        Assert.Equal(0, await Unread(sales));
    }

    // notifications "Count after a new notification"
    [Fact]
    public async Task Another_product_raises_the_unread_count_of_a_manager_by_one()
    {
        var manager = await Client("manager.dev");
        await Client("admin.dev");
        await CreateProduct(manager, Sku());
        var before = await Unread(manager);

        await CreateProduct(manager, Sku());

        Assert.Equal(before + 1, await Unread(manager));
    }

    // notifications "Mark all": marked equals the unread count, and the count is 0 afterwards
    [Fact]
    public async Task Read_all_marks_every_unread_notification_of_the_caller_only()
    {
        var manager = await Client("manager.dev");
        var admin = await Client("admin.dev");
        var skus = new[] { Sku(), Sku(), Sku() };
        foreach (var sku in skus) await CreateProduct(manager, sku);
        var mine = (await Items(manager)).Where(i => skus.Any(s => i.GetProperty("message").GetProperty("text").GetString()!.Contains(s))).ToList();
        Assert.Equal(3, mine.Count);
        using (var one = await manager.PostAsync($"/api/notifications/{mine[0].GetProperty("id").GetInt64()}/read", null))
            Assert.Equal(HttpStatusCode.OK, one.StatusCode);
        var adminBefore = await Unread(admin);
        var unread = await Unread(manager);
        Assert.True(unread >= 2);

        var marked = await Json(await manager.PostAsync("/api/notifications/read-all", null), HttpStatusCode.OK);

        Assert.Equal(unread, marked.GetProperty("marked").GetInt32());
        Assert.Equal(0, await Unread(manager));
        Assert.Equal(adminBefore, await Unread(admin));
        Assert.All(await Items(manager), i => Assert.NotEqual(JsonValueKind.Null, i.GetProperty("readAt").ValueKind));
    }

    // notification-channels "Sample deliveries": the in-app delivery is Sent when the product is committed; the log
    // delivery is stored for the worker, which sends it after commit (attempts 1, sent).
    [Fact]
    public async Task Each_sample_notification_has_an_in_app_delivery_sent_and_a_log_delivery_the_worker_sends()
    {
        var manager = await Client("manager.dev");
        await Client("admin.dev");
        var sku = Sku();
        await CreateProduct(manager, sku);
        var notification = ForSku(await Items(manager), sku)!.Value.GetProperty("id").GetInt64();

        var provider = new SqliteProvider(TestSupport.DatabaseOf(factory.ModelFolder));
        provider.RegisterTypeHandlers();
        List<DeliveryRow> Deliveries()
        {
            using var c = provider.Connections.Open();
            using var t = c.BeginTransaction();
            return new DeliveryStore(provider).ForNotification(c, t, notification).ToList();
        }

        var deadline = DateTime.UtcNow.AddSeconds(15);
        while (Deliveries().Any(d => d.Status != DeliveryStatus.Sent) && DateTime.UtcNow < deadline) await Task.Delay(50);

        var rows = Deliveries();
        Assert.Equal(["inApp", "log"], rows.Select(d => d.Channel).Order(StringComparer.Ordinal));
        var inApp = rows.Single(d => d.Channel == "inApp");
        Assert.Equal((DeliveryStatus.Sent, 1), (inApp.Status, inApp.Attempts));
        var log = rows.Single(d => d.Channel == "log");
        Assert.Equal((DeliveryStatus.Sent, 1, (string?)null), (log.Status, log.Attempts, log.LastError));
        Assert.NotNull(log.SentAt);
        // Both Manager recipients: one notification per user, each with its two deliveries.
        using var conn = provider.Connections.Open();
        Assert.Equal(2, conn.ExecuteScalar<long>(
            "SELECT COUNT(*) FROM karu_notification WHERE message_text LIKE @t",
            new { t = $"Product {sku} (%" }));
    }
}
