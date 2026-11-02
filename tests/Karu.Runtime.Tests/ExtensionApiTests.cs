using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Logging;

namespace Karu.Runtime.Tests;

/// <summary>Runtime over a temp copy of fixtures/extensions (Product with the stored calculation <c>premium</c>, the
/// calculation <c>label</c> that is not stored, and Runtime.Extensions built), capturing every log line.</summary>
public sealed class ExtensionRuntimeFactory : RuntimeFactory
{
    /// <summary>Initialised before the base constructor builds the server, so startup lines are captured too.</summary>
    public CapturingLoggerProvider Logs { get; } = new();

    public ExtensionRuntimeFactory() : this(null) { }

    /// <param name="prepare">Edits the copy after its sources are set before its build (see
    /// <see cref="ExtensionFixture.SourcesBeforeBuild"/>).</param>
    internal ExtensionRuntimeFactory(Action<string>? prepare) : base(null, "extensions", m =>
    {
        ExtensionFixture.SourcesBeforeBuild(m);
        prepare?.Invoke(m);
    })
    { }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureLogging(l => l.AddProvider(Logs));
    }
}

/// <summary>
/// add-extension-sdk task 9.2 over fixtures/extensions: business-rules "Calculation throws", computed-fields "Body sets
/// a computed field" and "Read calculates the value", and a stored value in the create response (design D10).
/// </summary>
public class ExtensionApiTests(ExtensionRuntimeFactory factory) : IClassFixture<ExtensionRuntimeFactory>
{
    private const string Products = "/api/data/catalogue/Product";

    private static async Task<JsonElement> Json(HttpResponseMessage r) =>
        JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.Clone();

    private async Task<JsonElement> Create(HttpClient client, string sku, string name, decimal price)
    {
        using var r = await client.PostAsJsonAsync(Products, new { sku, name, price });
        Assert.True(r.StatusCode == HttpStatusCode.Created, $"{(int)r.StatusCode} {await r.Content.ReadAsStringAsync()}");
        return await Json(r);
    }

    private async Task<List<JsonElement>> List(HttpClient client)
    {
        using var r = await client.GetAsync($"{Products}?size=100");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return (await Json(r)).GetProperty("items").EnumerateArray().ToList();
    }

    [Fact]
    public async Task Create_returns_the_stored_value_and_the_value_calculated_on_read()
    {
        var client = factory.CreateClient();
        var created = await Create(client, "TV-55", "OLED", 1299.00m);
        Assert.True(created.GetProperty("premium").GetBoolean());
        Assert.Equal("TV-55 OLED", created.GetProperty("label").GetString());

        var cheap = await Create(client, "SP-1", "Sound", 99m);
        Assert.False(cheap.GetProperty("premium").GetBoolean());
        Assert.Equal("SP-1 Sound", cheap.GetProperty("label").GetString());
    }

    [Fact]
    public async Task Read_calculates_the_value_by_id_and_in_the_list()
    {
        var client = factory.CreateClient();
        var id = (await Create(client, "TV-77", "QLED", 899m)).GetProperty("id").GetInt64();

        using var r = await client.GetAsync($"{Products}/{id}");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var record = await Json(r);
        Assert.Equal("TV-77 QLED", record.GetProperty("label").GetString());
        Assert.False(record.GetProperty("premium").GetBoolean());

        var item = Assert.Single(await List(client), i => i.GetProperty("id").GetInt64() == id);
        Assert.Equal("TV-77 QLED", item.GetProperty("label").GetString());
        Assert.False(item.GetProperty("premium").GetBoolean());
    }

    [Fact]
    public async Task Body_sets_a_computed_field_is_422_readOnly()
    {
        var client = factory.CreateClient();
        using var r = await client.PostAsJsonAsync(Products, new { sku = "RO-1", name = "Read only", price = 10m, premium = true });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, r.StatusCode);
        Assert.Equal("""{"errors":[{"field":"premium","code":"readOnly","message":"Premium is calculated and cannot be set."}]}""",
            await r.Content.ReadAsStringAsync());
        Assert.DoesNotContain(await List(client), i => i.GetProperty("sku").GetString() == "RO-1");
    }

    [Fact]
    public async Task Sort_on_a_field_that_is_not_stored_is_400()
    {
        using var r = await factory.CreateClient().GetAsync($"{Products}?sort=label");
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Contains("\"field\":\"sort\"", await r.Content.ReadAsStringAsync());
    }

    private const string FailedBody =
        """{"errors":[{"field":null,"code":"extensionFailed","message":"Catalogue.IsPremium failed."}]}""";

    [Fact]
    public async Task Calculation_throws_on_create_is_500_without_a_row_and_the_failure_is_logged_only()
    {
        var client = factory.CreateClient();
        using var r = await client.PostAsJsonAsync(Products, new { sku = "BOOM", name = "Bang", price = 10m });
        Assert.Equal(HttpStatusCode.InternalServerError, r.StatusCode);
        var body = await r.Content.ReadAsStringAsync();
        Assert.Equal(FailedBody, body);
        Assert.DoesNotContain("boom", body);
        Assert.DoesNotContain(await List(client), i => i.GetProperty("sku").GetString() == "BOOM");
        Assert.Contains(factory.Logs.Messages, m =>
            m == $"Extension contract Catalogue.IsPremium failed on POST {Products}: Contract 'Catalogue.IsPremium' failed: boom");
    }

    [Fact]
    public async Task Calculation_throws_on_update_is_500_and_the_record_is_unchanged()
    {
        var client = factory.CreateClient();
        var id = (await Create(client, "UP-1", "Before", 5m)).GetProperty("id").GetInt64();
        using var r = await client.PutAsJsonAsync($"{Products}/{id}", new { sku = "BOOM", name = "After", price = 5m });
        Assert.Equal(HttpStatusCode.InternalServerError, r.StatusCode);
        Assert.Equal(FailedBody, await r.Content.ReadAsStringAsync());
        using var get = await client.GetAsync($"{Products}/{id}");
        var record = await Json(get);
        Assert.Equal("UP-1", record.GetProperty("sku").GetString());
        Assert.Equal("Before", record.GetProperty("name").GetString());
        Assert.Contains(factory.Logs.Messages, m => m.StartsWith($"Extension contract Catalogue.IsPremium failed on PUT {Products}/{id}: "));
    }
}
