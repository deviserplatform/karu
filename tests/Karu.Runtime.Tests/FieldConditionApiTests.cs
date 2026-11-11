using System.Data.Common;
using System.Net.Http.Json;
using System.Text.Json;
using Dapper;
using Karu.Data.PostgreSql;
using Karu.Data.Sqlite;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Karu.Runtime.Tests;

/// <summary>Runtime over a temp copy of fixtures/field-conditions (SQLite).</summary>
public sealed class FieldConditionRuntimeFactory() : RuntimeFactory(null, "field-conditions", ExtensionFixture.SourcesBeforeBuild);

/// <summary>Runtime over a temp copy of fixtures/field-conditions whose <c>postgres</c> data source reads a per-test
/// connection variable, migrated into a fresh schema and started with <c>--datasource postgres</c>.</summary>
public sealed class PgFieldConditionRuntimeFactory : WebApplicationFactory<Program>
{
    private readonly PgSchema _schema;

    public string ModelFolder { get; }
    public string ConnectionString => _schema.ConnectionString;

    public PgFieldConditionRuntimeFactory()
    {
        var variable = TestSupport.NewConnectionVariable();
        ModelFolder = TestSupport.CopyFixture("field-conditions", m =>
        {
            var file = Path.Combine(m, "infra", "datasources.yaml");
            var text = File.ReadAllText(file);
            Assert.Contains("KARU_POSTGRES_CONNECTION", text);
            File.WriteAllText(file, text.Replace("KARU_POSTGRES_CONNECTION", variable));
            ExtensionFixture.SourcesBeforeBuild(m);
        });
        _schema = new PgSchema();
        try
        {
            TestSupport.MigratePostgres(ModelFolder, _schema.ConnectionString);
            using (TestSupport.SetEnv(
                ("KARU_MODEL", ModelFolder), ("KARU_DATABASE", null), ("KARU_WEB_ROOT", null), ("KARU_DATASOURCE", null),
                ("KARU_MODEL_COMMIT", RuntimeFactory.Commit), (variable, _schema.ConnectionString)))
            {
                _ = Server; // build now, while the environment is set
            }
        }
        catch
        {
            _schema.Dispose();
            throw;
        }
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder) => builder.UseSetting("datasource", "postgres");

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (!disposing) return;
        _schema.Dispose();
        try { Directory.Delete(Path.GetDirectoryName(ModelFolder)!, true); } catch (IOException) { }
    }
}

/// <summary>One response of the field condition cases.</summary>
internal sealed record FcReply(string Name, int Status, string Body)
{
    public JsonElement Json => JsonDocument.Parse(Body).RootElement;
    public long Id => Json.GetProperty("id").GetInt64();
    public string[] Errors => [.. Json.GetProperty("errors").EnumerateArray()
        .Select(e => $"{e.GetProperty("field").GetString() ?? "-"}:{e.GetProperty("code").GetString()}")];
    public string[] Properties => [.. Json.EnumerateObject().Select(p => p.Name)];
    public string Text(string property) => Json.GetProperty(property).GetString()!;
}

/// <summary>The runtime of one provider, an HTTP client, and read access to its database.</summary>
internal sealed class FcHarness : IDisposable
{
    private readonly IDisposable _factory;
    private readonly Func<DbConnection> _open;

    private FcHarness(IDisposable factory, HttpClient client, Func<DbConnection> open) => (_factory, Client, _open) = (factory, client, open);

    public HttpClient Client { get; }
    public List<FcReply> Log { get; } = [];

    public static FcHarness Start(bool postgres)
    {
        if (postgres)
        {
            var pg = new PgFieldConditionRuntimeFactory();
            return new(pg, pg.CreateClient(), () => new PostgreSqlProvider(pg.ConnectionString).Connections.Open());
        }
        var sqlite = new FieldConditionRuntimeFactory();
        return new(sqlite, sqlite.CreateClient(), () => new SqliteProvider(TestSupport.DatabaseOf(sqlite.ModelFolder)).Connections.Open());
    }

    public async Task<FcReply> Send(string name, string method, string path, object? body = null)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), path);
        if (body is not null) request.Content = JsonContent.Create(body);
        using var response = await Client.SendAsync(request);
        var reply = new FcReply(name, (int)response.StatusCode, await response.Content.ReadAsStringAsync());
        Log.Add(reply);
        return reply;
    }

    public Task<FcReply> Get(string name, string path) => Send(name, "GET", path);
    public Task<FcReply> Post(string name, string path, object? body = null) => Send(name, "POST", path, body);
    public Task<FcReply> Put(string name, string path, object body) => Send(name, "PUT", path, body);
    public Task<FcReply> Delete(string name, string path) => Send(name, "DELETE", path);

    public long Count(string sql)
    {
        using var connection = _open();
        return Convert.ToInt64(connection.ExecuteScalar(sql));
    }

    public List<string> Strings(string sql)
    {
        using var connection = _open();
        return [.. connection.Query(sql).Select(r => string.Join("|", ((IDictionary<string, object?>)r).Values.Select(v => Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture)))) ];
    }

    public void Dispose()
    {
        Client.Dispose();
        _factory.Dispose();
    }
}

/// <summary>
/// Add-conditions-audit-row-filter group 8 over fixtures/field-conditions, on either provider (field-conditions spec:
/// "requiredWhen on create and update", "requiredWhen after commands", "Read-only fields on update", "Commands, create
/// and delete ignore field readonlyWhen", "Read-only fields listed on the record", "Field conditions on every provider").
/// </summary>
internal static class FieldConditionApiCases
{
    private const string Customers = "/api/data/shop/Customer";
    private const string Products = "/api/data/shop/Product";
    private const string Orders = "/api/data/shop/Order";

    public static Task Run(bool postgres, Func<FcHarness, Task> body) => RunAsync(postgres, body);

    private static async Task RunAsync(bool postgres, Func<FcHarness, Task> body)
    {
        using var harness = FcHarness.Start(postgres);
        await body(harness);
    }

    private static Dictionary<string, object?> Address(string city = "Paris", string country = "FR") => new() { ["city"] = city, ["country"] = country };

    private static Dictionary<string, object?> Customer(string name, string segment, string? taxNumber = null, object? billing = null, string? vatId = null)
    {
        var body = new Dictionary<string, object?> { ["name"] = name, ["segment"] = segment };
        if (taxNumber is not null) body["taxNumber"] = taxNumber;
        if (billing is not null) body["billing"] = billing;
        if (vatId is not null) body["vatId"] = vatId;
        return body;
    }

    private static Dictionary<string, object?> Product(string sku, string name, string? price = "500.00", object? origin = null)
    {
        var body = new Dictionary<string, object?> { ["sku"] = sku, ["name"] = name };
        if (price is not null) body["price"] = price;
        if (origin is not null) body["origin"] = origin;
        return body;
    }

    /// <summary>An Active product (created Draft, then published).</summary>
    private static async Task<long> ActiveProduct(FcHarness h, string sku, string name, string price, object? origin = null)
    {
        var created = await h.Post("createProduct", Products, Product(sku, name, price, origin));
        Assert.Equal(201, created.Status);
        var published = await h.Post("publish", $"/api/command/shop/PublishProduct/{created.Id}");
        Assert.Equal(200, published.Status);
        return created.Id;
    }

    private static async Task<long> NewOrder(FcHarness h, string number, string? shipTo = null)
    {
        var body = new Dictionary<string, object?> { ["number"] = number };
        if (shipTo is not null) body["shipTo"] = shipTo;
        var created = await h.Post("createOrder", Orders, body);
        Assert.Equal(201, created.Status);
        return created.Id;
    }

    private static async Task<long> SubmittedOrder(FcHarness h, string number, string shipTo)
    {
        var id = await NewOrder(h, number, shipTo);
        Assert.Equal(200, (await h.Post("submit", $"/api/command/shop/SubmitOrder/{id}")).Status);
        return id;
    }

    private static string OrderRow(FcHarness h, long id) => h.Strings($"SELECT status, COALESCE(ship_to, '-') FROM shop_order WHERE id = {id}").Single();

    // ---- 8.1 requiredWhen on create and update --------------------------------------------------------------------

    /// <summary>"Business customer without a tax number": the exact body, and nothing is created.</summary>
    public static Task BusinessWithoutTaxNumber(bool postgres) => Run(postgres, async h =>
    {
        var reply = await h.Post("create", Customers, Customer("Acme", "Business", billing: Address()));
        Assert.Equal(422, reply.Status);
        Assert.Equal("""{"errors":[{"field":"taxNumber","code":"required","message":"Tax number is required."}]}""", reply.Body);
        Assert.Equal(0, h.Count("SELECT count(*) FROM shop_customer"));

        // The errors come in field order: taxNumber, then the value field billing.
        var both = await h.Post("createBoth", Customers, Customer("Acme", "Business"));
        Assert.Equal(422, both.Status);
        Assert.Equal(["taxNumber:required", "billing:required"], both.Errors);
        Assert.Equal("Billing is required.", both.Json.GetProperty("errors")[1].GetProperty("message").GetString());
        Assert.Equal(0, h.Count("SELECT count(*) FROM shop_customer"));
    });

    /// <summary>"Consumer without a tax number" and the Business customer who has one.</summary>
    public static Task ConsumerWithoutTaxNumber(bool postgres) => Run(postgres, async h =>
    {
        Assert.Equal(201, (await h.Post("consumer", Customers, Customer("Eve", "Consumer"))).Status);
        Assert.Equal(201, (await h.Post("defaulted", Customers, new { name = "Dan" })).Status); // segment defaults to Consumer
        var business = await h.Post("business", Customers, Customer("Acme", "Business", "DE123", Address()));
        Assert.Equal(201, business.Status);
        Assert.Equal("DE123", business.Text("taxNumber"));
        Assert.Equal(3, h.Count("SELECT count(*) FROM shop_customer"));
    });

    /// <summary>"Switching to Business on update": 422 required at taxNumber, the customer unchanged.</summary>
    public static Task SwitchingToBusiness(bool postgres) => Run(postgres, async h =>
    {
        var id = (await h.Post("create", Customers, Customer("Eve", "Consumer", billing: Address()))).Id;

        var reply = await h.Put("switch", $"{Customers}/{id}", Customer("Eve", "Business", billing: Address()));
        Assert.Equal(422, reply.Status);
        Assert.Equal("""{"errors":[{"field":"taxNumber","code":"required","message":"Tax number is required."}]}""", reply.Body);
        Assert.Equal(["Consumer|-"], h.Strings($"SELECT segment, COALESCE(tax_number, '-') FROM shop_customer WHERE id = {id}"));

        var fixedUp = await h.Put("fixed", $"{Customers}/{id}", Customer("Eve", "Business", "DE777", Address()));
        Assert.Equal(200, fixedUp.Status);
        Assert.Equal(["Business|DE777"], h.Strings($"SELECT segment, tax_number FROM shop_customer WHERE id = {id}"));

        // Blank counts as empty; switching back lifts the requirement and clearing is fine.
        Assert.Equal(422, (await h.Put("blank", $"{Customers}/{id}", Customer("Eve", "Business", "", Address()))).Status);
        Assert.Equal(200, (await h.Put("back", $"{Customers}/{id}", Customer("Eve", "Consumer", billing: Address()))).Status);
    });

    /// <summary>Field errors stop the save before requiredWhen is evaluated; requiredWhen errors come before rule errors
    /// and join them in one answer.</summary>
    public static Task OrderingAmongErrors(bool postgres) => Run(postgres, async h =>
    {
        var typeError = await h.Post("fieldError", Customers, new { name = "Acme", segment = "Business", taxNumber = 5 });
        Assert.Equal(422, typeError.Status);
        Assert.Equal(["taxNumber:type"], typeError.Errors);

        var both = await h.Post("requiredAndRule", Customers, Customer("Acme", "Business", billing: Address(), vatId: "XX1"));
        Assert.Equal(422, both.Status);
        Assert.Equal(["taxNumber:required", "vatId:rule"], both.Errors);
        Assert.Equal(0, h.Count("SELECT count(*) FROM shop_customer"));
    });

    /// <summary>A value field with requiredWhen, and a condition on one of its parts.</summary>
    public static Task ValueFieldRequiredWhen(bool postgres) => Run(postgres, async h =>
    {
        // billing.country = DE makes vatId required.
        var german = await h.Post("german", Customers, Customer("Hans", "Consumer", billing: Address("Berlin", "DE")));
        Assert.Equal(422, german.Status);
        Assert.Equal("""{"errors":[{"field":"vatId","code":"required","message":"Vat id is required."}]}""", german.Body);
        Assert.Equal(201, (await h.Post("germanWithVat", Customers, Customer("Hans", "Consumer", billing: Address("Berlin", "DE"), vatId: "DE1"))).Status);
        Assert.Equal(201, (await h.Post("french", Customers, Customer("Luc", "Consumer", billing: Address()))).Status);
        Assert.Equal(201, (await h.Post("noBilling", Customers, Customer("Zed", "Consumer"))).Status);

        // The value field itself is required for Business customers.
        var business = await h.Post("noBillingBusiness", Customers, Customer("Acme", "Business", "T1"));
        Assert.Equal(422, business.Status);
        Assert.Equal(["billing:required"], business.Errors);
        Assert.Equal(3, h.Count("SELECT count(*) FROM shop_customer"));
    });

    /// <summary>An entity without the keyword saves as before.</summary>
    public static Task EntityWithoutTheKeyword(bool postgres) => Run(postgres, async h =>
    {
        var id = (await h.Post("create", Products, Product("TV-1", "OLED"))).Id;
        Assert.Equal(200, (await h.Put("update", $"{Products}/{id}", Product("TV-1", "OLED 2", "450.00"))).Status);
        var missing = await h.Put("missing", $"{Products}/{id}", new { sku = "TV-1", name = "OLED 2" });
        Assert.Equal(422, missing.Status);
        Assert.Equal(["price:required"], missing.Errors);
    });

    // ---- 8.2 requiredWhen after commands and handlers -------------------------------------------------------------

    /// <summary>"Transition makes a field required": 422 required at shipTo, the order still Draft.</summary>
    public static Task TransitionMakesAFieldRequired(bool postgres) => Run(postgres, async h =>
    {
        var id = await NewOrder(h, "O-9");
        var reply = await h.Post("submit", $"/api/command/shop/SubmitOrder/{id}");
        Assert.Equal(422, reply.Status);
        Assert.Equal("""{"errors":[{"field":"shipTo","code":"required","message":"Ship to is required."}]}""", reply.Body);
        Assert.Equal("Draft|-", OrderRow(h, id));

        // A Draft order saves without it, and with shipTo the transition goes through.
        Assert.Equal(200, (await h.Put("draftSave", $"{Orders}/{id}", new { number = "O-9", note = "x" })).Status);
        Assert.Equal(200, (await h.Put("addShipTo", $"{Orders}/{id}", new { number = "O-9", shipTo = "Main St 1" })).Status);
        Assert.Equal(200, (await h.Post("submit2", $"/api/command/shop/SubmitOrder/{id}")).Status);
        Assert.Equal("Submitted|Main St 1", OrderRow(h, id));
    });

    /// <summary>A <c>sets</c> that empties the field.</summary>
    public static Task SetsThatEmptiesTheField(bool postgres) => Run(postgres, async h =>
    {
        var id = await SubmittedOrder(h, "O-1", "Main St 1");

        var emptied = await h.Post("clear", $"/api/command/shop/ClearShipTo/{id}", new { });
        Assert.Equal(422, emptied.Status);
        Assert.Equal(["shipTo:required"], emptied.Errors);
        Assert.Equal("Submitted|Main St 1", OrderRow(h, id));

        var moved = await h.Post("move", $"/api/command/shop/ClearShipTo/{id}", new { shipTo = "Side St 2" });
        Assert.Equal(200, moved.Status);
        Assert.Equal("Submitted|Side St 2", OrderRow(h, id));
    });

    /// <summary>A handler change that empties the field.</summary>
    public static Task HandlerThatEmptiesTheField(bool postgres) => Run(postgres, async h =>
    {
        var id = await SubmittedOrder(h, "O-2", "Main St 1");
        var reply = await h.Post("drop", $"/api/command/shop/DropShipTo/{id}");
        Assert.Equal(422, reply.Status);
        Assert.Equal("""{"errors":[{"field":"shipTo","code":"required","message":"Ship to is required."}]}""", reply.Body);
        Assert.Equal("Submitted|Main St 1", OrderRow(h, id));
    });

    /// <summary>The explicit <c>kind: update</c> command's handler empties the field: a PUT on a Submitted order is 422, the
    /// same PUT on a Draft order saves (and the handler empties shipTo there, where nothing requires it); a save the handler
    /// leaves alone is untouched.</summary>
    public static Task ExplicitUpdateHandler(bool postgres) => Run(postgres, async h =>
    {
        var submitted = await SubmittedOrder(h, "O-3", "Main St 1");
        Assert.Equal(200, (await h.Put("plain", $"{Orders}/{submitted}", new { number = "O-3", shipTo = "Side St 1" })).Status);
        var reply = await h.Put("put", $"{Orders}/{submitted}", new { number = "O-3", shipTo = "Side St 2", note = "wipe" });
        Assert.Equal(422, reply.Status);
        Assert.Equal(["shipTo:required"], reply.Errors);
        Assert.Equal("Submitted|Side St 1", OrderRow(h, submitted));

        var draft = await NewOrder(h, "O-4", "Main St 1");
        var saved = await h.Put("putDraft", $"{Orders}/{draft}", new { number = "O-4", shipTo = "Side St 2", note = "wipe" });
        Assert.Equal(200, saved.Status);
        Assert.Equal("Draft|-", OrderRow(h, draft));
    });

    // ---- 8.3 Read-only fields --------------------------------------------------------------------------------------

    /// <summary>"Active product price refused": the exact body, the product unchanged.</summary>
    public static Task ActiveProductPriceRefused(bool postgres) => Run(postgres, async h =>
    {
        var id = await ActiveProduct(h, "TV-7", "OLED TV", "1299.00");
        var reply = await h.Put("put", $"{Products}/{id}", Product("TV-7", "OLED TV", "1199.00"));
        Assert.Equal(409, reply.Status);
        Assert.Equal("""{"errors":[{"field":"price","code":"notAvailable","message":"Price of Product OLED TV cannot be changed now."}]}""", reply.Body);
        Assert.Equal("1299.00", (await h.Get("read", $"{Products}/{id}")).Text("price"));

        // An invalid value counts as different, and null too.
        Assert.Equal(409, (await h.Put("garbage", $"{Products}/{id}", new { sku = "TV-7", name = "OLED TV", price = "abc" })).Status);
        Assert.Equal(409, (await h.Put("null", $"{Products}/{id}", new { sku = "TV-7", name = "OLED TV", price = (string?)null })).Status);
    });

    /// <summary>"Price left out keeps its value", and sending the stored value (in another spelling) saves too.</summary>
    public static Task PriceLeftOutKeepsItsValue(bool postgres) => Run(postgres, async h =>
    {
        var id = await ActiveProduct(h, "TV-7", "OLED TV", "1299.00");

        var left = await h.Put("leftOut", $"{Products}/{id}", new { sku = "TV-7", name = "OLED TV 2" });
        Assert.Equal(200, left.Status);
        Assert.Equal("OLED TV 2", left.Text("name"));
        Assert.Equal("1299.00", left.Text("price"));

        var same = await h.Put("same", $"{Products}/{id}", Product("TV-7", "OLED TV 3", "1299.0"));
        Assert.Equal(200, same.Status);
        Assert.Equal("1299.00", same.Text("price"));
        Assert.Equal("OLED TV 3", (await h.Get("read", $"{Products}/{id}")).Text("name"));
    });

    /// <summary>"Draft product price changes": the condition does not hold, so the price is writable and still required.</summary>
    public static Task DraftProductPriceChanges(bool postgres) => Run(postgres, async h =>
    {
        var id = (await h.Post("create", Products, Product("TV-8", "Plain TV", "500.00"))).Id;
        var reply = await h.Put("put", $"{Products}/{id}", Product("TV-8", "Plain TV", "450.00"));
        Assert.Equal(200, reply.Status);
        Assert.Equal("450.00", reply.Text("price"));
        var missing = await h.Put("missing", $"{Products}/{id}", new { sku = "TV-8", name = "Plain TV" });
        Assert.Equal(422, missing.Status);
        Assert.Equal(["price:required"], missing.Errors);
    });

    /// <summary>409 wins over another field's 422, and over the field errors of the same PUT.</summary>
    public static Task Refusal409WinsOver422(bool postgres) => Run(postgres, async h =>
    {
        var id = await ActiveProduct(h, "TV-7", "OLED TV", "1299.00");
        var reply = await h.Put("put", $"{Products}/{id}", new { sku = "TV-7", name = "", price = "1199.00" });
        Assert.Equal(409, reply.Status);
        Assert.Equal(["price:notAvailable"], reply.Errors);

        // Without the refused field the 422 shows.
        var invalid = await h.Put("invalid", $"{Products}/{id}", new { sku = "TV-7", name = "" });
        Assert.Equal(422, invalid.Status);
        Assert.Equal(["name:required"], invalid.Errors);
        Assert.Equal("OLED TV", (await h.Get("read", $"{Products}/{id}")).Text("name"));
    });

    /// <summary>A value field read-only by part: the same parts save, a changed part or a dropped value is 409.</summary>
    public static Task ValueFieldReadOnlyByPart(bool postgres) => Run(postgres, async h =>
    {
        var id = await ActiveProduct(h, "TV-9", "OLED TV", "1299.00", Address("Berlin", "DE"));

        var same = await h.Put("same", $"{Products}/{id}", Product("TV-9", "Renamed", null, Address("Berlin", "DE")));
        Assert.Equal(200, same.Status);
        Assert.Equal("Berlin", same.Json.GetProperty("origin").GetProperty("city").GetString());

        var part = await h.Put("part", $"{Products}/{id}", Product("TV-9", "Renamed", null, Address("Hamburg", "DE")));
        Assert.Equal(409, part.Status);
        Assert.Equal("""{"errors":[{"field":"origin","code":"notAvailable","message":"Origin of Product Renamed cannot be changed now."}]}""", part.Body);

        var dropped = await h.Put("dropped", $"{Products}/{id}", new { sku = "TV-9", name = "Renamed", origin = (object?)null });
        Assert.Equal(409, dropped.Status);

        var left = await h.Put("leftOut", $"{Products}/{id}", new { sku = "TV-9", name = "Again" });
        Assert.Equal(200, left.Status);
        Assert.Equal(["Berlin|DE"], h.Strings($"SELECT origin_city, origin_country FROM shop_product WHERE id = {id}"));
    });

    /// <summary>"Reprice an active product": a command writes the read-only price; so do delete and create.</summary>
    public static Task CommandsCreateAndDeleteAreUnaffected(bool postgres) => Run(postgres, async h =>
    {
        var id = await ActiveProduct(h, "TV-5", "OLED TV", "100.00");
        var reprice = await h.Post("reprice", $"/api/command/shop/RepriceProduct/{id}", new { percent = 10 });
        Assert.Equal(200, reprice.Status);
        Assert.Equal("110.00", reprice.Text("price"));
        Assert.Equal("110.00", (await h.Get("read", $"{Products}/{id}")).Text("price"));

        Assert.Equal(204, (await h.Delete("delete", $"{Products}/{id}")).Status);
        Assert.Equal(404, (await h.Get("gone", $"{Products}/{id}")).Status);
        Assert.Equal(201, (await h.Post("create", Products, Product("TV-6", "Another", "10.00"))).Status);
    });

    // ---- 8.4 _readOnly names ---------------------------------------------------------------------------------------

    /// <summary>"Active product": <c>_readOnly</c> lists the fields in field order before <c>_actions</c>; a Draft product
    /// has none; the flag follows the status.</summary>
    public static Task ReadOnlyNamesOnTheRecord(bool postgres) => Run(postgres, async h =>
    {
        var id = await ActiveProduct(h, "TV-7", "OLED TV", "1299.00", Address());
        var read = await h.Get("read", $"{Products}/{id}");
        Assert.Equal(["price", "origin"], read.Json.GetProperty("_readOnly").EnumerateArray().Select(e => e.GetString()!).ToArray());
        Assert.Equal(["_readOnly", "_actions"], read.Properties[^2..]);

        var draft = await h.Post("draft", Products, Product("TV-8", "Plain TV"));
        var draftRead = await h.Get("draftRead", $"{Products}/{draft.Id}");
        Assert.DoesNotContain("_readOnly", draftRead.Properties);
        Assert.Equal("_actions", draftRead.Properties[^1]);

        // An entity without field conditions never lists the flag.
        var order = await NewOrder(h, "O-1");
        Assert.DoesNotContain("_readOnly", (await h.Get("order", $"{Orders}/{order}")).Properties);
    });

    // ---- Same refusals on both providers ---------------------------------------------------------------------------

    public static async Task<List<string>> Transcript(bool postgres)
    {
        using var h = FcHarness.Start(postgres);
        await h.Post("businessNoTax", Customers, Customer("Acme", "Business", billing: Address()));
        await h.Post("businessBoth", Customers, Customer("Acme", "Business"));
        var eve = await h.Post("consumer", Customers, Customer("Eve", "Consumer", billing: Address()));
        await h.Put("switch", $"{Customers}/{eve.Id}", Customer("Eve", "Business", billing: Address()));
        await h.Post("requiredAndRule", Customers, Customer("Zed", "Business", billing: Address(), vatId: "XX1"));
        await h.Post("germanNoVat", Customers, Customer("Hans", "Consumer", billing: Address("Berlin", "DE")));

        var product = await ActiveProduct(h, "TV-7", "OLED TV", "1299.00", Address());
        await h.Put("priceRefused", $"{Products}/{product}", Product("TV-7", "OLED TV", "1199.00"));
        await h.Put("originRefused", $"{Products}/{product}", Product("TV-7", "OLED TV", null, Address("Hamburg")));
        await h.Put("leftOut", $"{Products}/{product}", new { sku = "TV-7", name = "OLED TV 2" });
        await h.Put("winsOver422", $"{Products}/{product}", new { sku = "TV-7", name = "", price = "1.00" });
        await h.Get("readActive", $"{Products}/{product}");
        await h.Post("reprice", $"/api/command/shop/RepriceProduct/{product}", new { percent = 10 });

        var order = await NewOrder(h, "O-9");
        await h.Post("submitRefused", $"/api/command/shop/SubmitOrder/{order}");
        var submitted = await SubmittedOrder(h, "O-1", "Main St 1");
        await h.Post("clearRefused", $"/api/command/shop/ClearShipTo/{submitted}", new { });
        await h.Post("dropRefused", $"/api/command/shop/DropShipTo/{submitted}");
        await h.Put("updateRefused", $"{Orders}/{submitted}", new { number = "O-1", shipTo = "Side St 2", note = "wipe" });

        var rows = h.Strings("SELECT 'c' || id || ':' || name || ':' || segment || ':' || COALESCE(tax_number, '-') FROM shop_customer ORDER BY id");
        rows.AddRange(h.Strings("SELECT 'p' || id || ':' || name || ':' || COALESCE(origin_city, '-') FROM shop_product ORDER BY id"));
        rows.AddRange(h.Strings("SELECT 'o' || id || ':' || status || ':' || COALESCE(ship_to, '-') FROM shop_order ORDER BY id"));
        return [.. h.Log.Select(r => $"{r.Name} {r.Status} {r.Body}"), .. rows];
    }

    public static void AssertTranscriptShape(List<string> transcript)
    {
        Assert.Contains(transcript, l => l.StartsWith("businessNoTax 422 ") && l.Contains("\"taxNumber\""));
        Assert.Contains(transcript, l => l.StartsWith("switch 422 "));
        Assert.Contains(transcript, l => l.StartsWith("requiredAndRule 422 ") && l.Contains("\"vatId\",\"code\":\"rule\""));
        Assert.Contains(transcript, l => l.StartsWith("priceRefused 409 "));
        Assert.Contains(transcript, l => l.StartsWith("winsOver422 409 "));
        Assert.Contains(transcript, l => l.StartsWith("submitRefused 422 "));
        Assert.Contains(transcript, l => l.StartsWith("readActive 200 ") && l.Contains("\"_readOnly\":[\"price\",\"origin\"]"));
        Assert.Contains(transcript, l => l.StartsWith("reprice 200 ") && l.Contains("\"price\":\"1428.90\""));
        Assert.Contains(transcript, l => l.StartsWith("p1:OLED TV 2:Paris"));
    }
}

/// <summary>Group 8 on SQLite.</summary>
public sealed class FieldConditionApiTests
{
    [Fact] public Task Business_customer_without_a_tax_number() => FieldConditionApiCases.BusinessWithoutTaxNumber(false);
    [Fact] public Task Consumer_without_a_tax_number() => FieldConditionApiCases.ConsumerWithoutTaxNumber(false);
    [Fact] public Task Switching_to_Business_on_update() => FieldConditionApiCases.SwitchingToBusiness(false);
    [Fact] public Task Required_errors_follow_field_errors_and_precede_rule_errors() => FieldConditionApiCases.OrderingAmongErrors(false);
    [Fact] public Task Value_field_with_requiredWhen_and_a_part_path() => FieldConditionApiCases.ValueFieldRequiredWhen(false);
    [Fact] public Task Entity_without_the_keyword_is_unchanged() => FieldConditionApiCases.EntityWithoutTheKeyword(false);
    [Fact] public Task Transition_makes_a_field_required() => FieldConditionApiCases.TransitionMakesAFieldRequired(false);
    [Fact] public Task Sets_that_empties_the_field() => FieldConditionApiCases.SetsThatEmptiesTheField(false);
    [Fact] public Task Handler_that_empties_the_field() => FieldConditionApiCases.HandlerThatEmptiesTheField(false);
    [Fact] public Task Explicit_update_handler_that_empties_the_field() => FieldConditionApiCases.ExplicitUpdateHandler(false);
    [Fact] public Task Active_product_price_refused() => FieldConditionApiCases.ActiveProductPriceRefused(false);
    [Fact] public Task Price_left_out_keeps_its_value() => FieldConditionApiCases.PriceLeftOutKeepsItsValue(false);
    [Fact] public Task Draft_product_price_changes() => FieldConditionApiCases.DraftProductPriceChanges(false);
    [Fact] public Task Refusal_409_wins_over_422() => FieldConditionApiCases.Refusal409WinsOver422(false);
    [Fact] public Task Value_field_read_only_by_part() => FieldConditionApiCases.ValueFieldReadOnlyByPart(false);
    [Fact] public Task Commands_create_and_delete_ignore_the_field_condition() => FieldConditionApiCases.CommandsCreateAndDeleteAreUnaffected(false);
    [Fact] public Task Read_only_names_on_the_record() => FieldConditionApiCases.ReadOnlyNamesOnTheRecord(false);
}
