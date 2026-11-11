using System.Net.Http.Json;
using System.Text.Json;

namespace Karu.Runtime.Tests;

/// <summary>The reply of a sample request: status, raw body and a few readers.</summary>
internal sealed record SampleReply(int Status, string Body)
{
    public JsonElement Json => JsonDocument.Parse(Body).RootElement;
    public long Id => Json.GetProperty("id").GetInt64();
    public string[] Errors => [.. Json.GetProperty("errors").EnumerateArray()
        .Select(e => $"{e.GetProperty("field").GetString() ?? "-"}:{e.GetProperty("code").GetString()}")];
    public string[] Props => [.. Json.EnumerateObject().Select(p => p.Name)];
    public string[] Skus => [.. Json.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("sku").GetString()!)];
    public int Total => Json.GetProperty("total").GetInt32();
}

/// <summary>Requests and records shared by the sample tests of add-conditions-audit-row-filter group 12 (they run on the
/// REAL sample: a temp copy of samples/backoffice with its built extension project, on SQLite and on PostgreSQL).</summary>
internal static class SampleApi
{
    public const string Products = "/api/data/catalogue/Product";
    public const string Customers = "/api/data/customers/Customer";

    public static async Task<SampleReply> Send(HttpClient client, string method, string path, object? body = null)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), path);
        if (body is not null) request.Content = JsonContent.Create(body);
        using var response = await client.SendAsync(request);
        return new((int)response.StatusCode, await response.Content.ReadAsStringAsync());
    }

    public static async Task Run(bool postgres, Func<SampleCustomerHarness, Task> body)
    {
        using var harness = await SampleCustomerHarness.Start(postgres);
        await body(harness);
    }

    /// <summary>A brand and a category (as manager.dev), returned as their ids.</summary>
    public static async Task<(long Brand, long Category)> Refs(HttpClient manager)
    {
        var brand = await Send(manager, "POST", "/api/data/catalogue/Brand", new { name = "Lumina" });
        var category = await Send(manager, "POST", "/api/data/catalogue/Category", new { name = "Televisions" });
        Assert.Equal((201, 201), (brand.Status, category.Status));
        return (brand.Id, category.Id);
    }

    public static Dictionary<string, object?> Product((long Brand, long Category) refs, string sku, string name, string price = "100.00") => new()
    {
        ["sku"] = sku, ["name"] = name, ["brand"] = refs.Brand, ["category"] = refs.Category, ["price"] = price, ["warrantyMonths"] = 12,
    };

    /// <summary>Creates a Draft product as the manager and, when <paramref name="active"/>, approves its ProductApproval.</summary>
    public static async Task<long> CreateProduct(HttpClient manager, (long Brand, long Category) refs, string sku, string name, string price = "100.00", bool active = false)
    {
        var created = await Send(manager, "POST", Products, Product(refs, sku, name, price));
        Assert.Equal(201, created.Status);
        if (active) await TestSupport.Decide(manager, created.Id, "Approved", "Looks good");
        return created.Id;
    }
}

/// <summary>
/// add-conditions-audit-row-filter group 12.2 / 12.3 on the real sample: field-conditions "Business customer without a tax
/// number", "Active product price refused", "Price left out keeps its value", "Draft product price changes" and
/// "Reprice an active product", data-api "Change a price" on a Draft product, and the ui-metadata "Customer tax number".
/// </summary>
internal static class SampleConditionsCases
{
    private static Dictionary<string, object?> Customer(string number, string segment, string? taxNumber = null)
    {
        var body = new Dictionary<string, object?>
        {
            ["number"] = number, ["name"] = "Acme " + number, ["email"] = $"{number.ToLowerInvariant()}@example.test", ["segment"] = segment,
            ["billing"] = new Dictionary<string, object?> { ["line1"] = "Main St 1", ["city"] = "Berlin", ["postalCode"] = "10115", ["country"] = "DE" },
        };
        if (taxNumber is not null) body["taxNumber"] = taxNumber;
        return body;
    }

    public static Task CustomerTaxNumber(bool postgres) => SampleApi.Run(postgres, async h =>
    {
        var manager = await h.Client(TestSupport.Manager);

        var business = await SampleApi.Send(manager, "POST", SampleApi.Customers, Customer("B-1", "Business"));
        Assert.Equal(422, business.Status);
        Assert.Equal("""{"errors":[{"field":"taxNumber","code":"required","message":"Tax number is required."}]}""", business.Body);
        Assert.Equal(0, h.Count("SELECT count(*) FROM customers_customer"));

        var consumer = await SampleApi.Send(manager, "POST", SampleApi.Customers, Customer("B-2", "Consumer"));
        Assert.Equal(201, consumer.Status);
        Assert.Equal(JsonValueKind.Null, consumer.Json.GetProperty("taxNumber").ValueKind);

        var filled = await SampleApi.Send(manager, "POST", SampleApi.Customers, Customer("B-3", "Business", "DE123456789"));
        Assert.Equal(201, filled.Status);
        Assert.Equal("DE123456789", filled.Json.GetProperty("taxNumber").GetString());
        Assert.Equal(["DE123456789"], h.Strings($"SELECT tax_number FROM customers_customer WHERE id = {filled.Id}"));

        // switching a Consumer to Business without a tax number is the same 422, and the customer is unchanged
        var switched = await SampleApi.Send(manager, "PUT", $"{SampleApi.Customers}/{consumer.Id}", Customer("B-2", "Business"));
        Assert.Equal(422, switched.Status);
        Assert.Equal(["taxNumber:required"], switched.Errors);
        Assert.Equal(["Consumer"], h.Strings($"SELECT segment FROM customers_customer WHERE id = {consumer.Id}"));
        Assert.Equal(200, (await SampleApi.Send(manager, "PUT", $"{SampleApi.Customers}/{consumer.Id}", Customer("B-2", "Business", "FR99"))).Status);
    });

    public static Task ActivePrice(bool postgres) => SampleApi.Run(postgres, async h =>
    {
        var manager = await h.Client(TestSupport.Manager);
        var refs = await SampleApi.Refs(manager);
        var active = await SampleApi.CreateProduct(manager, refs, "ACT-1", "OLED TV", "1299.00", active: true);
        var draft = await SampleApi.CreateProduct(manager, refs, "DRF-1", "Lamp", "500.00");

        // field-conditions "Active product" and a Draft product's record: _readOnly before _actions, only while Active
        var read = await SampleApi.Send(manager, "GET", $"{SampleApi.Products}/{active}");
        Assert.Equal("""["price"]""", read.Json.GetProperty("_readOnly").GetRawText());
        Assert.Equal(["_readOnly", "_actions"], read.Props[^2..]);
        Assert.DoesNotContain("_readOnly", (await SampleApi.Send(manager, "GET", $"{SampleApi.Products}/{draft}")).Props);

        // "Active product price refused": 409 at price, nothing changed
        var refused = await SampleApi.Send(manager, "PUT", $"{SampleApi.Products}/{active}", SampleApi.Product(refs, "ACT-1", "OLED TV", "1199.00"));
        Assert.Equal(409, refused.Status);
        Assert.Equal("""{"errors":[{"field":"price","code":"notAvailable","message":"Price of Product OLED TV cannot be changed now."}]}""", refused.Body);
        var unchanged = (await SampleApi.Send(manager, "GET", $"{SampleApi.Products}/{active}")).Json;
        Assert.Equal(("1299.00", "OLED TV"), (unchanged.GetProperty("price").GetString(), unchanged.GetProperty("name").GetString()));

        // "Price left out keeps its value"
        var body = SampleApi.Product(refs, "ACT-1", "OLED TV 55", "1299.00");
        body.Remove("price");
        var renamed = await SampleApi.Send(manager, "PUT", $"{SampleApi.Products}/{active}", body);
        Assert.Equal(200, renamed.Status);
        Assert.Equal(("OLED TV 55", "1299.00"), (renamed.Json.GetProperty("name").GetString(), renamed.Json.GetProperty("price").GetString()));

        // the same price sent unchanged is no change at all
        Assert.Equal(200, (await SampleApi.Send(manager, "PUT", $"{SampleApi.Products}/{active}", SampleApi.Product(refs, "ACT-1", "OLED TV 55", "1299.00"))).Status);

        // data-api "Change a price" and "Draft product price changes": a Draft product's price is editable
        var changed = await SampleApi.Send(manager, "PUT", $"{SampleApi.Products}/{draft}", SampleApi.Product(refs, "DRF-1", "Lamp", "450.00"));
        Assert.Equal(200, changed.Status);
        Assert.Equal(("450.00", draft), (changed.Json.GetProperty("price").GetString(), changed.Id));
        Assert.Equal("450.00", (await SampleApi.Send(manager, "GET", $"{SampleApi.Products}/{draft}")).Json.GetProperty("price").GetString());
    });

    /// <summary>"Reprice an active product": the command is not a PUT, so the read-only price does not stop it.</summary>
    public static Task RepriceActive(bool postgres) => SampleApi.Run(postgres, async h =>
    {
        var manager = await h.Client(TestSupport.Manager);
        var refs = await SampleApi.Refs(manager);
        var active = await SampleApi.CreateProduct(manager, refs, "ACT-2", "Speaker", "100.00", active: true);
        var repriced = await SampleApi.Send(manager, "POST", $"/api/command/catalogue/RepriceProduct/{active}", new { percent = 10 });
        Assert.Equal(200, repriced.Status);
        Assert.Equal("110.00", repriced.Json.GetProperty("price").GetString());
        Assert.Equal(1, h.Count($"SELECT count(*) FROM catalogue_price_change WHERE product_id = {active}"));
    });

    /// <summary>ui-metadata "Customer list without value fields" and "Customer tax number" on the served metadata.</summary>
    public static Task CustomerMetadata(bool postgres) => SampleApi.Run(postgres, async h =>
    {
        var manager = await h.Client(TestSupport.Manager);
        var metadata = (await SampleApi.Send(manager, "GET", "/api/metadata")).Json;
        var pages = metadata.GetProperty("pages").EnumerateArray().ToDictionary(p => p.GetProperty("name").GetString()!);
        Assert.Equal(["number", "name", "email", "segment", "taxNumber", "status", "blockReason"],
            pages["CustomerList"].GetProperty("columns").EnumerateArray().Select(c => c.GetProperty("field").GetString()));
        foreach (var page in new[] { "CustomerCreate", "CustomerDetail" })
        {
            var field = pages[page].GetProperty("fields").EnumerateArray().Single(f => f.GetProperty("field").GetString() == "taxNumber");
            Assert.Equal(30, field.GetProperty("maxLength").GetInt32());
            Assert.Equal("""{"field":"segment","op":"eq","value":"Business"}""", field.GetProperty("requiredWhen").GetRawText());
            Assert.False(field.TryGetProperty("required", out _));
        }
        // the Product price carries no new key
        var price = pages["ProductDetail"].GetProperty("sections").EnumerateArray().SelectMany(s => s.GetProperty("fields").EnumerateArray())
            .FirstOrDefault(f => f.ValueKind == JsonValueKind.Object && f.GetProperty("field").GetString() == "price");
        if (price.ValueKind == JsonValueKind.Object) Assert.False(price.TryGetProperty("requiredWhen", out _));
    });
}

public sealed class SampleConditionsApiTests
{
    [Fact] public Task Customer_tax_number() => SampleConditionsCases.CustomerTaxNumber(false);
    [Fact] public Task Active_product_price() => SampleConditionsCases.ActivePrice(false);
    [Fact] public Task Reprice_an_active_product() => SampleConditionsCases.RepriceActive(false);
    [Fact] public Task Customer_metadata() => SampleConditionsCases.CustomerMetadata(false);
}

public sealed class PostgresSampleConditionsApiTests
{
    [PostgresFact] public Task Customer_tax_number() => SampleConditionsCases.CustomerTaxNumber(true);
    [PostgresFact] public Task Active_product_price() => SampleConditionsCases.ActivePrice(true);
    [PostgresFact] public Task Reprice_an_active_product() => SampleConditionsCases.RepriceActive(true);
    [PostgresFact] public Task Customer_metadata() => SampleConditionsCases.CustomerMetadata(true);
}
