using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Logging;

namespace Karu.Runtime.Tests;

/// <summary>Runtime over a temp copy of fixtures/handlers (Product with the command handlers of Runtime.Handlers built),
/// capturing every log line.</summary>
public sealed class HandlerRuntimeFactory : RuntimeFactory
{
    /// <summary>Initialised before the base constructor builds the server, so startup lines are captured too.</summary>
    public CapturingLoggerProvider Logs { get; } = new();

    public HandlerRuntimeFactory() : base(null, "handlers", ExtensionFixture.SourcesBeforeBuild) { }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureLogging(l => l.AddProvider(Logs));
    }
}

/// <summary>
/// add-handlers-and-events task 6.4 over fixtures/handlers: the command endpoint answers 200 with the handler's change,
/// 422 <c>handler</c> for a refusal and 500 <c>extensionFailed</c> for a throwing handler (the failure text in the log
/// only); <c>DELETE</c> answers 422 with the delete handler's error (design D7, <c>DeleteStatus.Invalid</c>).
/// </summary>
public class HandlerApiTests(HandlerRuntimeFactory factory) : IClassFixture<HandlerRuntimeFactory>
{
    private const string Products = "/api/data/catalogue/Product";

    private static async Task<JsonElement> Json(HttpResponseMessage r) =>
        JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.Clone();

    private static async Task<long> Create(HttpClient client, string sku, decimal price)
    {
        using var r = await client.PostAsJsonAsync(Products, new { sku, name = "OLED", price });
        Assert.True(r.StatusCode == HttpStatusCode.Created, $"{(int)r.StatusCode} {await r.Content.ReadAsStringAsync()}");
        return (await Json(r)).GetProperty("id").GetInt64();
    }

    private static async Task<string> Price(HttpClient client, long id)
    {
        using var r = await client.GetAsync($"{Products}/{id}");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return (await Json(r)).GetProperty("price").GetString()!;
    }

    [Fact]
    public async Task Reprice_is_200_with_the_changed_price()
    {
        var client = factory.CreateClient();
        var id = await Create(client, "TV-55", 100.00m);

        using var r = await client.PostAsJsonAsync($"/api/command/catalogue/RepriceProduct/{id}", new { percent = 10 });

        Assert.True(r.StatusCode == HttpStatusCode.OK, $"{(int)r.StatusCode} {await r.Content.ReadAsStringAsync()}");
        Assert.Equal("110.00", (await Json(r)).GetProperty("price").GetString());
        Assert.Equal("110.00", await Price(client, id));
    }

    [Fact]
    public async Task Handler_refuses_is_422_handler_and_nothing_is_written()
    {
        var client = factory.CreateClient();
        var id = await Create(client, "TV-56", 100.00m);

        using var r = await client.PostAsync($"/api/command/catalogue/RefuseReprice/{id}", null);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, r.StatusCode);
        Assert.Equal("""{"errors":[{"field":"price","code":"handler","message":"Price changes need a reason."}]}""",
            await r.Content.ReadAsStringAsync());
        Assert.Equal("100.00", await Price(client, id));
    }

    [Fact]
    public async Task Handler_throws_is_500_extensionFailed_and_the_failure_is_logged_only()
    {
        var client = factory.CreateClient();
        var id = await Create(client, "TV-57", 100.00m);
        var path = $"/api/command/catalogue/CrashProduct/{id}";

        using var r = await client.PostAsync(path, null);

        Assert.Equal(HttpStatusCode.InternalServerError, r.StatusCode);
        var body = await r.Content.ReadAsStringAsync();
        Assert.Equal("""{"errors":[{"field":null,"code":"extensionFailed","message":"Catalogue.ThrowsInHandle failed."}]}""", body);
        Assert.DoesNotContain("handler boom", body);
        Assert.Contains(factory.Logs.Messages, m =>
            m == $"Extension contract Catalogue.ThrowsInHandle failed on POST {path}: Contract 'Catalogue.ThrowsInHandle' failed: handler boom");
        Assert.Equal("100.00", await Price(client, id));
    }

    [Fact]
    public async Task Delete_handler_refuses_is_422_and_the_product_stays_live()
    {
        var client = factory.CreateClient();
        var kept = await Create(client, "KEEP-1", 100.00m);

        using var r = await client.DeleteAsync($"{Products}/{kept}");

        Assert.Equal(HttpStatusCode.UnprocessableEntity, r.StatusCode);
        Assert.Equal("""{"errors":[{"field":null,"code":"handler","message":"Kept products cannot be deleted."}]}""",
            await r.Content.ReadAsStringAsync());
        Assert.Equal("100.00", await Price(client, kept));

        // A product the handler accepts is deleted.
        var other = await Create(client, "TV-58", 100.00m);
        using var deleted = await client.DeleteAsync($"{Products}/{other}");
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        using var gone = await client.GetAsync($"{Products}/{other}");
        Assert.Equal(HttpStatusCode.NotFound, gone.StatusCode);
    }
}
