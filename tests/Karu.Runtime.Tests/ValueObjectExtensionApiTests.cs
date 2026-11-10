using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Logging;

namespace Karu.Runtime.Tests;

/// <summary>Runtime over a temp copy of fixtures/value-extensions (Customer with a billing value field, MoveLog with an
/// optional place, and the typed extensions of Runtime.ValueExtensions built), capturing every log line.</summary>
public sealed class ValueExtensionRuntimeFactory : RuntimeFactory
{
    public CapturingLoggerProvider Logs { get; } = new();

    public ValueExtensionRuntimeFactory() : base(null, "value-extensions", ExtensionFixture.SourcesBeforeBuild) { }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureLogging(l => l.AddProvider(Logs));
    }
}

/// <summary>
/// add-children-and-value-objects task 8.1/8.2 through the runtime (extension-sdk "Rule reads the billing country",
/// "Value fields in contract records"): a typed rule and calculation read the nested billing, a handler's whole-object
/// change is validated (part error text <c>billing.city</c>) and written as part columns, and a subscriber creates a
/// record with a value field.
/// </summary>
public class ValueObjectExtensionApiTests(ValueExtensionRuntimeFactory factory) : IClassFixture<ValueExtensionRuntimeFactory>
{
    private const string Data = "/api/data/customers";

    private static async Task<JsonElement> Json(HttpResponseMessage r) =>
        JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.Clone();

    private static object Billing(string country = "DE", string city = "Berlin") => new { line1 = "Main 1", city, country };

    private static async Task<long> Create(HttpClient client, string number, string country = "DE")
    {
        using var r = await client.PostAsJsonAsync($"{Data}/Customer", new { number, name = "Ada", billing = Billing(country) });
        Assert.True(r.StatusCode == HttpStatusCode.Created, $"{(int)r.StatusCode} {await r.Content.ReadAsStringAsync()}");
        return (await Json(r)).GetProperty("id").GetInt64();
    }

    private static async Task<JsonElement> Get(HttpClient client, long id)
    {
        using var r = await client.GetAsync($"{Data}/Customer/{id}");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return await Json(r);
    }

    private static async Task<List<JsonElement>> MoveLogs(HttpClient client, long customer)
    {
        using var r = await client.GetAsync($"{Data}/MoveLog?size=100");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return [.. (await Json(r)).GetProperty("items").EnumerateArray().Where(i => i.GetProperty("customer").GetProperty("id").GetInt64() == customer)];
    }

    /// <summary>Rule reads the billing country: 422 rule at <c>billing.country</c>, nothing stored.</summary>
    [Fact]
    public async Task A_typed_rule_refuses_the_billing_country_at_the_part()
    {
        var client = factory.CreateClient();

        using var r = await client.PostAsJsonAsync($"{Data}/Customer", new { number = "V-1", name = "Ada", billing = Billing("XX") });

        Assert.Equal(HttpStatusCode.UnprocessableEntity, r.StatusCode);
        Assert.Equal("""{"errors":[{"field":"billing.country","code":"rule","message":"We do not ship to XX."}]}""", await r.Content.ReadAsStringAsync());
        using var list = await client.GetAsync($"{Data}/Customer?size=100");
        Assert.DoesNotContain((await Json(list)).GetProperty("items").EnumerateArray(), c => c.GetProperty("number").GetString() == "V-1");
    }

    [Fact]
    public async Task A_calculation_reads_the_nested_billing_on_create_and_read()
    {
        var client = factory.CreateClient();
        var id = await Create(client, "V-2");

        var customer = await Get(client, id);

        Assert.Equal("Berlin, DE", customer.GetProperty("label").GetString());
        Assert.Equal("""{"line1":"Main 1","city":"Berlin","country":"DE"}""", customer.GetProperty("billing").GetRawText());
    }

    /// <summary>Handler change to the value field: the whole nested object is written, the rule sees the new value, and the
    /// subscriber's create carries a value field.</summary>
    [Fact]
    public async Task A_handler_sets_the_whole_billing_and_the_subscriber_creates_a_record_with_a_value_field()
    {
        var client = factory.CreateClient();
        var id = await Create(client, "V-3");

        using var r = await client.PostAsJsonAsync($"/api/command/customers/MoveCustomer/{id}", new { city = "Kiel" });

        Assert.True(r.StatusCode == HttpStatusCode.OK, $"{(int)r.StatusCode} {await r.Content.ReadAsStringAsync()}");
        var moved = await Json(r);
        Assert.Equal("""{"line1":"Main 1","city":"Kiel","country":"DE"}""", moved.GetProperty("billing").GetRawText());
        Assert.Equal("Kiel, DE", moved.GetProperty("label").GetString());
        Assert.Equal("""{"line1":"Main 1","city":"Kiel","country":"DE"}""", (await Get(client, id)).GetProperty("billing").GetRawText());
        var log = Assert.Single(await MoveLogs(client, id));
        Assert.Equal("""{"line1":null,"city":"Kiel","country":null}""", log.GetProperty("place").GetRawText());
    }

    /// <summary>A handler change is validated by the value-field rules: a move without a city fails with the part error
    /// (<c>billing.city</c>) in the log, the response is the generic extension failure and nothing changed.</summary>
    [Fact]
    public async Task A_handler_change_with_a_part_error_is_an_extension_failure_naming_billing_city()
    {
        var client = factory.CreateClient();
        var id = await Create(client, "V-4");
        var path = $"/api/command/customers/MoveCustomer/{id}";

        using var r = await client.PostAsJsonAsync(path, new { line1 = "Dock 2" });

        Assert.Equal(HttpStatusCode.InternalServerError, r.StatusCode);
        Assert.Equal("""{"errors":[{"field":null,"code":"extensionFailed","message":"Customers.MoveBilling failed."}]}""", await r.Content.ReadAsStringAsync());
        Assert.Contains(factory.Logs.Messages, m => m.Contains("Customers.MoveBilling") && m.Contains("the handler set 'billing'") && m.Contains("billing.city: City is required."));
        Assert.Equal("Berlin", (await Get(client, id)).GetProperty("billing").GetProperty("city").GetString());
        Assert.Empty(await MoveLogs(client, id));
    }

    /// <summary>The entity rules run again on the changed billing: moving to country XX is 422 rule at
    /// <c>billing.country</c> and rolls everything back.</summary>
    [Fact]
    public async Task A_handler_change_is_checked_by_the_rules_again()
    {
        var client = factory.CreateClient();
        var id = await Create(client, "V-5");

        using var r = await client.PostAsJsonAsync($"/api/command/customers/MoveCustomer/{id}", new { city = "Moscow", country = "XX" });

        Assert.Equal(HttpStatusCode.UnprocessableEntity, r.StatusCode);
        Assert.Equal("""{"errors":[{"field":"billing.country","code":"rule","message":"We do not ship to XX."}]}""", await r.Content.ReadAsStringAsync());
        Assert.Equal("DE", (await Get(client, id)).GetProperty("billing").GetProperty("country").GetString());
        Assert.Empty(await MoveLogs(client, id));
    }

    /// <summary>A subscriber write with a value field is validated by the same rules: a three-letter country in
    /// <c>place</c> refuses the write, and the move rolls back.</summary>
    [Fact]
    public async Task A_subscriber_write_with_an_invalid_value_part_is_a_subscriber_refusal_and_rolls_back()
    {
        var client = factory.CreateClient();
        var id = await Create(client, "V-6");

        using var r = await client.PostAsJsonAsync($"/api/command/customers/MoveCustomerBadly/{id}", new { city = "Kiel" });

        Assert.Equal(HttpStatusCode.UnprocessableEntity, r.StatusCode);
        var error = Assert.Single((await Json(r)).GetProperty("errors").EnumerateArray());
        Assert.Equal(JsonValueKind.Null, error.GetProperty("field").ValueKind);
        Assert.Equal("subscriber", error.GetProperty("code").GetString());
        Assert.StartsWith("Customers.LogBadMove could not create ", error.GetProperty("message").GetString());
        Assert.Contains("Country", error.GetProperty("message").GetString());
        Assert.Equal("Berlin", (await Get(client, id)).GetProperty("billing").GetProperty("city").GetString());
        Assert.Empty(await MoveLogs(client, id));
    }
}
