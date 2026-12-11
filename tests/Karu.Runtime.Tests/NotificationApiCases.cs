using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using static Karu.Runtime.Tests.NotificationApiFixture;

namespace Karu.Runtime.Tests;

/// <summary>Add-notifications group 8 (design D11), shared by the SQLite and PostgreSQL classes.</summary>
internal static class NotificationApiCases
{
    private static string[] Keys(JsonElement value) => value.EnumerateObject().Select(p => p.Name).ToArray();
    private static JsonElement[] Items(JsonElement page) => page.GetProperty("items").EnumerateArray().ToArray();

    private static async Task<(HttpStatusCode Status, string Raw)> Send(HttpClient client, HttpMethod method, string url)
    {
        using var request = new HttpRequestMessage(method, url);
        using var response = await client.SendAsync(request);
        return (response.StatusCode, await response.Content.ReadAsStringAsync());
    }

    private static async Task<JsonElement> Get(HttpClient client, string url)
    {
        var (status, raw) = await Send(client, HttpMethod.Get, url);
        Assert.True(status == HttpStatusCode.OK, raw);
        return JsonDocument.Parse(raw).RootElement;
    }

    private static void AssertError(HttpStatusCode expected, (HttpStatusCode Status, string Raw) answer, string code, string? field, string message)
    {
        Assert.Equal(expected, answer.Status);
        var body = JsonDocument.Parse(answer.Raw).RootElement;
        Assert.Equal(["errors"], Keys(body));
        var error = Assert.Single(body.GetProperty("errors").EnumerateArray());
        Assert.Equal(["field", "code", "message"], Keys(error));
        Assert.Equal(field, error.GetProperty("field").GetString());
        Assert.Equal(code, error.GetProperty("code").GetString());
        Assert.Equal(message, error.GetProperty("message").GetString());
    }

    public static async Task PrivateList(bool postgres)
    {
        using var h = new NotificationApiFixture(postgres); await using var app = h.Build(); await app.StartAsync();
        using var manager = await SignedIn(app); using var sales = await SignedIn(app, "sales.dev");
        var first = h.Add("manager.dev", "Product NT-1 (Lamp) awaits your approval", at: At);
        var second = h.Add("manager.dev", "Second", at: At.AddMinutes(1), record: 8);
        var foreign = h.Add("sales.dev", "Only for sales");
        var noLink = h.Add("manager.dev", "No link", entity: null);

        var page = await Get(manager, "/api/notifications");
        Assert.Equal(["items", "total", "unread", "page", "size"], Keys(page));
        Assert.Equal((3L, 3L, 1, 25), (page.GetProperty("total").GetInt64(), page.GetProperty("unread").GetInt64(), page.GetProperty("page").GetInt32(), page.GetProperty("size").GetInt32()));
        var items = Items(page);
        Assert.Equal([noLink, second, first], items.Select(i => i.GetProperty("id").GetInt64()));
        Assert.DoesNotContain(foreign, items.Select(i => i.GetProperty("id").GetInt64()));
        var item = items[2];
        Assert.Equal(["id", "definition", "message", "createdAt", "readAt", "record"], Keys(item));
        Assert.Equal("Catalogue.ProductAwaitsApproval", item.GetProperty("definition").GetString());
        Assert.Equal(["key", "text"], Keys(item.GetProperty("message")));
        Assert.Equal("catalogue.notifications.productAwaitsApproval", item.GetProperty("message").GetProperty("key").GetString());
        Assert.Equal("Product NT-1 (Lamp) awaits your approval", item.GetProperty("message").GetProperty("text").GetString());
        Assert.Equal("2026-11-11T10:00:00.123Z", item.GetProperty("createdAt").GetString());
        Assert.Equal(JsonValueKind.Null, item.GetProperty("readAt").ValueKind);
        var record = item.GetProperty("record");
        Assert.Equal(["entity", "id", "detailPage"], Keys(record));
        Assert.Equal(("Catalogue.Product", 7L, "ProductDetail"), (record.GetProperty("entity").GetString(), record.GetProperty("id").GetInt64(), record.GetProperty("detailPage").GetString()));
        Assert.Equal(JsonValueKind.Null, items[0].GetProperty("record").ValueKind); // no link: null, not absent

        var sizeOne = await Get(manager, "/api/notifications?page=2&size=1");
        Assert.Equal([second], Items(sizeOne).Select(i => i.GetProperty("id").GetInt64()));
        Assert.Equal((3L, 3L, 2, 1), (sizeOne.GetProperty("total").GetInt64(), sizeOne.GetProperty("unread").GetInt64(), sizeOne.GetProperty("page").GetInt32(), sizeOne.GetProperty("size").GetInt32()));
        Assert.Empty(Items(await Get(manager, "/api/notifications?page=9")));
        Assert.Empty(Items(await Get(manager, "/api/notifications?page=2147483647&size=100")));

        var theirs = await Get(sales, "/api/notifications");
        Assert.Equal([foreign], Items(theirs).Select(i => i.GetProperty("id").GetInt64()));
        Assert.Equal(1, theirs.GetProperty("total").GetInt64());
        Assert.DoesNotContain("Lamp", theirs.GetRawText());
    }

    public static async Task NotSignedIn(bool postgres)
    {
        using var h = new NotificationApiFixture(postgres); await using var app = h.Build(); await app.StartAsync();
        using var anonymous = Client(app);
        using (await SignedIn(app)) h.Add("manager.dev", "x"); // exists, but never reaches a stranger
        foreach (var (method, url) in new[]
        {
            (HttpMethod.Get, "/api/notifications"), (HttpMethod.Get, "/api/notifications/unread"),
            (HttpMethod.Post, "/api/notifications/1/read"), (HttpMethod.Post, "/api/notifications/read-all"),
            (HttpMethod.Get, "/api/notifications?x=1"), (HttpMethod.Get, "/api/notifications?page=0"), (HttpMethod.Get, "/api/notifications/unread?x=1"),
            (HttpMethod.Post, "/api/notifications/abc/read"),
        })
            AssertError(HttpStatusCode.Unauthorized, await Send(anonymous, method, url), "unauthenticated", null, "Sign in to use this application.");
    }

    public static async Task Parameters(bool postgres)
    {
        using var h = new NotificationApiFixture(postgres); await using var app = h.Build(); await app.StartAsync();
        using var manager = await SignedIn(app);
        h.Add("manager.dev", "x");
        AssertError(HttpStatusCode.BadRequest, await Send(manager, HttpMethod.Get, "/api/notifications?x=1"), "unknownParameter", "x", "Unknown notification query parameter 'x'.");
        AssertError(HttpStatusCode.BadRequest, await Send(manager, HttpMethod.Get, "/api/notifications?page=1&filter=a"), "unknownParameter", "filter", "Unknown notification query parameter 'filter'.");
        AssertError(HttpStatusCode.BadRequest, await Send(manager, HttpMethod.Get, "/api/notifications/unread?page=1"), "unknownParameter", "page", "Unknown notification query parameter 'page'.");
        // The unknown parameter wins over an invalid page: 401 -> 400 (names) before the paging values.
        AssertError(HttpStatusCode.BadRequest, await Send(manager, HttpMethod.Get, "/api/notifications?page=0&x=1"), "unknownParameter", "x", "Unknown notification query parameter 'x'.");
        foreach (var page in new[] { "0", "-1", "abc", "", "1.5", "99999999999" })
            AssertError(HttpStatusCode.BadRequest, await Send(manager, HttpMethod.Get, "/api/notifications?page=" + page), "invalidPaging", "page", "Page must be a positive integer.");
        foreach (var size in new[] { "0", "101", "-5", "abc", "" })
            AssertError(HttpStatusCode.BadRequest, await Send(manager, HttpMethod.Get, "/api/notifications?size=" + size), "invalidPaging", "size", "Size must be an integer between 1 and 100.");
        Assert.Single(Items(await Get(manager, "/api/notifications?size=100")));
        var unread = await Get(manager, "/api/notifications/unread");
        Assert.Equal(["count"], Keys(unread)); Assert.Equal(1, unread.GetProperty("count").GetInt64());
    }

    public static async Task UnreadAndLinks(bool postgres)
    {
        using var h = new NotificationApiFixture(postgres); await using var app = h.Build(); await app.StartAsync();
        using var manager = await SignedIn(app); using var warehouse = await SignedIn(app, "warehouse.dev");
        Assert.Equal(0, (await Get(manager, "/api/notifications/unread")).GetProperty("count").GetInt64());
        h.Add("manager.dev", "one");
        Assert.Equal(1, (await Get(manager, "/api/notifications/unread")).GetProperty("count").GetInt64());
        var goneEntity = h.Add("warehouse.dev", "entity gone", entity: "Catalogue.Gone", record: 3);
        var goneDefinition = h.Add("warehouse.dev", "definition gone", definition: "Catalogue.GoneRule");
        var readable = h.Add("warehouse.dev", "no read permission"); // Warehouse may not read Product
        h.Add("manager.dev", "two");
        Assert.Equal(2, (await Get(manager, "/api/notifications/unread")).GetProperty("count").GetInt64());
        Assert.Equal(3, (await Get(warehouse, "/api/notifications/unread")).GetProperty("count").GetInt64());

        var page = await Get(warehouse, "/api/notifications");
        var byId = Items(page).ToDictionary(i => i.GetProperty("id").GetInt64());
        Assert.Equal(JsonValueKind.Null, byId[readable].GetProperty("record").GetProperty("detailPage").ValueKind);
        Assert.Equal("Catalogue.Product", byId[readable].GetProperty("record").GetProperty("entity").GetString());
        Assert.Equal(7, byId[readable].GetProperty("record").GetProperty("id").GetInt64());
        // The entity is gone: the id is the stored key text (a string), not the integer form.
        Assert.Equal(("Catalogue.Gone", "3"), (byId[goneEntity].GetProperty("record").GetProperty("entity").GetString(), byId[goneEntity].GetProperty("record").GetProperty("id").GetString()));
        Assert.Equal(JsonValueKind.Null, byId[goneEntity].GetProperty("record").GetProperty("detailPage").ValueKind);
        Assert.Equal("Catalogue.GoneRule", byId[goneDefinition].GetProperty("definition").GetString()); // listed with its stored name
        Assert.Equal("definition gone", byId[goneDefinition].GetProperty("message").GetProperty("text").GetString());

        var managerPage = await Get(manager, "/api/notifications");
        Assert.All(Items(managerPage), i => Assert.Equal("ProductDetail", i.GetProperty("record").GetProperty("detailPage").GetString()));
        Assert.Equal(2, managerPage.GetProperty("unread").GetInt64());
    }

    public static async Task Marking(bool postgres)
    {
        using var h = new NotificationApiFixture(postgres); await using var app = h.Build(); await app.StartAsync();
        using var manager = await SignedIn(app); using var sales = await SignedIn(app, "sales.dev");
        var mine = h.Add("manager.dev", "mine"); var other = h.Add("manager.dev", "mine too"); var theirs = h.Add("sales.dev", "theirs");

        // Another user's id and an unknown id answer with the same body; nothing changes.
        var foreign = await Send(manager, HttpMethod.Post, $"/api/notifications/{theirs}/read");
        var unknown = await Send(manager, HttpMethod.Post, "/api/notifications/999999/read");
        AssertError(HttpStatusCode.NotFound, foreign, "notFound", null, "Notification was not found.");
        Assert.Equal(unknown, foreign);
        foreach (var bad in new[] { "abc", "0", "-1", "1.5", "99999999999999999999", "1e3", "%20", "01x" })
            Assert.Equal(unknown, await Send(manager, HttpMethod.Post, $"/api/notifications/{bad}/read"));
        Assert.Null(h.Row(theirs).ReadAt);

        var answer = await Send(manager, HttpMethod.Post, $"/api/notifications/{mine}/read");
        Assert.Equal(HttpStatusCode.OK, answer.Status);
        var body = JsonDocument.Parse(answer.Raw).RootElement;
        Assert.Equal(["id", "readAt"], Keys(body));
        Assert.Equal(mine, body.GetProperty("id").GetInt64());
        var readAt = body.GetProperty("readAt").GetString()!;
        Assert.Matches(@"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}\.\d{3}Z$", readAt);
        Assert.InRange(DateTime.Parse(readAt, null, System.Globalization.DateTimeStyles.RoundtripKind), DateTime.UtcNow.AddMinutes(-5), DateTime.UtcNow.AddMinutes(1));

        await Task.Delay(30);
        var repeat = JsonDocument.Parse((await Send(manager, HttpMethod.Post, $"/api/notifications/{mine}/read")).Raw).RootElement;
        Assert.Equal(readAt, repeat.GetProperty("readAt").GetString()); // the first read time is kept
        var listed = Items(await Get(manager, "/api/notifications")).Single(i => i.GetProperty("id").GetInt64() == mine);
        Assert.Equal(readAt, listed.GetProperty("readAt").GetString());
        var page = await Get(manager, "/api/notifications");
        Assert.Equal((2L, 1L), (page.GetProperty("total").GetInt64(), page.GetProperty("unread").GetInt64()));

        // Mark all: only the caller's unread rows; the answer counts what changed.
        var all = await Send(manager, HttpMethod.Post, "/api/notifications/read-all");
        Assert.Equal(HttpStatusCode.OK, all.Status);
        var marked = JsonDocument.Parse(all.Raw).RootElement;
        Assert.Equal(["marked"], Keys(marked)); Assert.Equal(1, marked.GetProperty("marked").GetInt32());
        Assert.Equal(0, JsonDocument.Parse((await Send(manager, HttpMethod.Post, "/api/notifications/read-all")).Raw).RootElement.GetProperty("marked").GetInt32());
        Assert.Equal(readAt, h.Row(mine).ReadAt is null ? null : Millis(h.Row(mine).ReadAt!));
        Assert.NotNull(h.Row(other).ReadAt);
        Assert.Null(h.Row(theirs).ReadAt);
        Assert.Equal(0, (await Get(manager, "/api/notifications/unread")).GetProperty("count").GetInt64());
        Assert.Equal(1, (await Get(sales, "/api/notifications/unread")).GetProperty("count").GetInt64());
        Assert.Equal(1, JsonDocument.Parse((await Send(sales, HttpMethod.Post, "/api/notifications/read-all")).Raw).RootElement.GetProperty("marked").GetInt32());
    }

    private static string Millis(string roundTrip) =>
        DateTime.Parse(roundTrip, null, System.Globalization.DateTimeStyles.RoundtripKind).ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", System.Globalization.CultureInfo.InvariantCulture);

    public static async Task TemplateChangedLater(bool postgres)
    {
        using var h = new NotificationApiFixture(postgres);
        long id;
        await using (var app = h.Build())
        {
            await app.StartAsync();
            using var manager = await SignedIn(app);
            id = h.Add("manager.dev", "Product NT-1 (Lamp) awaits your approval");
        }
        h.ReplaceInFeature("'Product {sku} ({name}) awaits your approval'", "'Please look at {sku}'");
        await using (var app = h.Build())
        {
            await app.StartAsync();
            using var manager = await SignedIn(app);
            var item = Items(await Get(manager, "/api/notifications")).Single(i => i.GetProperty("id").GetInt64() == id);
            Assert.Equal("Product NT-1 (Lamp) awaits your approval", item.GetProperty("message").GetProperty("text").GetString());
        }
    }

    public static async Task Metadata(bool postgres)
    {
        using var h = new NotificationApiFixture(postgres); await using var app = h.Build(); await app.StartAsync();
        using var manager = await SignedIn(app); using var warehouse = await SignedIn(app, "warehouse.dev");
        var meta = await Get(manager, "/api/metadata");
        Assert.Equal(["page", "unreadEndpoint", "readAllEndpoint"], Keys(meta.GetProperty("notifications")));
        Assert.Equal("/api/notifications/unread", meta.GetProperty("notifications").GetProperty("unreadEndpoint").GetString());
        Assert.Equal("karu.MyNotifications", meta.GetProperty("notifications").GetProperty("page").GetString());
        var names = meta.GetProperty("pages").EnumerateArray().Select(p => p.GetProperty("name").GetString()).ToArray();
        Assert.Equal(new string?[] { "karu.MyNotifications", "karu.MyApprovals" }, names[^2..]);
        Assert.DoesNotContain("karu.MyNotifications", meta.GetProperty("navigation").GetRawText());
        Assert.Equal("catalogue/product", meta.GetProperty("startRoute").GetString());
        var restricted = await Get(warehouse, "/api/metadata");
        Assert.Equal("karu.MyNotifications", restricted.GetProperty("pages").EnumerateArray().Last().GetProperty("name").GetString());
        Assert.NotEqual(JsonValueKind.Undefined, restricted.GetProperty("notifications").ValueKind);
    }

    public static async Task WithoutRules(bool postgres)
    {
        using var h = new NotificationApiFixture(postgres);
        var text = File.ReadAllText(h.Feature);
        var cut = text.IndexOf("\napprovals:", StringComparison.Ordinal); Assert.True(cut > 0);
        File.WriteAllText(h.Feature, text[..cut] + "\n");
        await using var app = h.Build(); await app.StartAsync();
        using var manager = await SignedIn(app);
        var meta = await Get(manager, "/api/metadata");
        Assert.False(meta.TryGetProperty("notifications", out _));
        Assert.DoesNotContain("karu.MyNotifications", meta.GetRawText());
    }
}
