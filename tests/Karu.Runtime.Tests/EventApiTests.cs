using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Logging;

namespace Karu.Runtime.Tests;

/// <summary>Runtime over a temp copy of fixtures/events (Product with emitting commands, PriceChange, Tag and Note, and
/// the subscribers of Runtime.Events built), capturing every log line.</summary>
public sealed class EventRuntimeFactory : RuntimeFactory
{
    /// <summary>Initialised before the base constructor builds the server, so startup lines are captured too.</summary>
    public CapturingLoggerProvider Logs { get; } = new();

    public EventRuntimeFactory() : base(null, "events", ExtensionFixture.SourcesBeforeBuild) { }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureLogging(l => l.AddProvider(Logs));
    }
}

/// <summary>
/// add-handlers-and-events task 8.4 over fixtures/events (design D8, event-subscribers spec): the command endpoint
/// answers 200 with the subscriber's PriceChange committed, 422 <c>subscriber</c> for a refusal and 500
/// <c>extensionFailed</c> for a throwing subscriber (<c>boom</c> in the log only), each failure rolling the reprice back;
/// and <c>POST /api/data</c> through the explicit <c>kind: create</c> command fires its event, whose subscriber's write
/// (a Tag, through CreateTag) emits in turn.
/// </summary>
public class EventApiTests(EventRuntimeFactory factory) : IClassFixture<EventRuntimeFactory>
{
    private const string Data = "/api/data/catalogue";

    private static async Task<JsonElement> Json(HttpResponseMessage r) =>
        JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.Clone();

    private static async Task<long> Create(HttpClient client, string sku, decimal price)
    {
        using var r = await client.PostAsJsonAsync($"{Data}/Product", new { sku, name = "OLED", price });
        Assert.True(r.StatusCode == HttpStatusCode.Created, $"{(int)r.StatusCode} {await r.Content.ReadAsStringAsync()}");
        return (await Json(r)).GetProperty("id").GetInt64();
    }

    private static async Task<string> Price(HttpClient client, long id)
    {
        using var r = await client.GetAsync($"{Data}/Product/{id}");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return (await Json(r)).GetProperty("price").GetString()!;
    }

    private static async Task<List<JsonElement>> Items(HttpClient client, string entity)
    {
        using var r = await client.GetAsync($"{Data}/{entity}?size=100");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return [.. (await Json(r)).GetProperty("items").EnumerateArray()];
    }

    private static async Task<List<JsonElement>> PriceChanges(HttpClient client, long product) =>
        (await Items(client, "PriceChange")).Where(i => i.GetProperty("product").GetProperty("id").GetInt64() == product).ToList();

    /// <summary>event-subscribers "Price change recorded with the reprice": 200, and a PriceChange for the product with
    /// price 110.00 and percent 10.00 is live.</summary>
    [Fact]
    public async Task Reprice_is_200_and_the_price_change_is_recorded()
    {
        var client = factory.CreateClient();
        var id = await Create(client, "EV-1", 100.00m);

        using var r = await client.PostAsJsonAsync($"/api/command/catalogue/RepriceProduct/{id}", new { percent = 10 });

        Assert.True(r.StatusCode == HttpStatusCode.OK, $"{(int)r.StatusCode} {await r.Content.ReadAsStringAsync()}");
        Assert.Equal("110.00", (await Json(r)).GetProperty("price").GetString());
        var change = Assert.Single(await PriceChanges(client, id));
        Assert.Equal("110.00", change.GetProperty("price").GetString());
        Assert.Equal("10.00", change.GetProperty("percent").GetString());
    }

    /// <summary>event-subscribers "Subscriber refuses": 422 with the refusal on no field, and the reprice rolled back.</summary>
    [Fact]
    public async Task Subscriber_refuses_is_422_subscriber_and_nothing_is_written()
    {
        var client = factory.CreateClient();
        var id = await Create(client, "EV-2", 100.00m);

        using var r = await client.PostAsJsonAsync($"/api/command/catalogue/FreezePrice/{id}", new { percent = 10 });

        Assert.Equal(HttpStatusCode.UnprocessableEntity, r.StatusCode);
        Assert.Equal("""{"errors":[{"field":null,"code":"subscriber","message":"Prices are frozen."}]}""",
            await r.Content.ReadAsStringAsync());
        Assert.Equal("100.00", await Price(client, id));
    }

    /// <summary>event-subscribers "Subscriber throws": 500 extensionFailed naming the subscriber, the price unchanged,
    /// no PriceChange stored, and the log (only) holds boom.</summary>
    [Fact]
    public async Task Subscriber_throws_is_500_extensionFailed_and_boom_is_logged_only()
    {
        var client = factory.CreateClient();
        var id = await Create(client, "EV-3", 100.00m);
        var path = $"/api/command/catalogue/CrashPrice/{id}";

        using var r = await client.PostAsJsonAsync(path, new { percent = 10 });

        Assert.Equal(HttpStatusCode.InternalServerError, r.StatusCode);
        var body = await r.Content.ReadAsStringAsync();
        Assert.Equal("""{"errors":[{"field":null,"code":"extensionFailed","message":"Catalogue.ThrowsOnEvent failed."}]}""", body);
        Assert.DoesNotContain("boom", body);
        Assert.Contains(factory.Logs.Messages, m =>
            m == $"Extension contract Catalogue.ThrowsOnEvent failed on POST {path}: Contract 'Catalogue.ThrowsOnEvent' failed: boom");
        Assert.Equal("100.00", await Price(client, id));
        Assert.Empty(await PriceChanges(client, id));
    }

    /// <summary>event-subscribers "Nested events" over the data API: POST /api/data runs the explicit CreateProduct, whose
    /// ProductCreated subscriber creates a Tag; that write runs CreateTag, whose TagCreated subscriber creates a Note.
    /// Everything commits with the product.</summary>
    [Fact]
    public async Task Create_through_the_data_api_fires_its_event_and_the_subscriber_write_emits_too()
    {
        var client = factory.CreateClient();

        var id = await Create(client, "EV-4", 100.00m);

        Assert.Equal("100.00", await Price(client, id));
        Assert.Single(await Items(client, "Tag"), t => t.GetProperty("code").GetString() == "EV-4");
        Assert.Single(await Items(client, "Note"), n => n.GetProperty("text").GetString() == "tagged EV-4");

        // A refused subscriber write rolls the client's create back: the Tag code EV-4 is taken.
        using var dup = await client.PostAsJsonAsync($"{Data}/Tag", new { code = "EV-5" });
        Assert.Equal(HttpStatusCode.Created, dup.StatusCode);
        using var refused = await client.PostAsJsonAsync($"{Data}/Product", new { sku = "EV-5", name = "OLED", price = 100.00m });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, refused.StatusCode);
        Assert.Equal("""{"errors":[{"field":null,"code":"subscriber","message":"Catalogue.TagNewProduct could not create Tag: Code is already used."}]}""",
            await refused.Content.ReadAsStringAsync());
        Assert.DoesNotContain(await Items(client, "Product"), p => p.GetProperty("sku").GetString() == "EV-5");
        Assert.Single(await Items(client, "Note"), n => n.GetProperty("text").GetString() == "tagged EV-5");
    }
}
