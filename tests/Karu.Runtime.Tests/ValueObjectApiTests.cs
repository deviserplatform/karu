using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Logging;

namespace Karu.Runtime.Tests;

/// <summary>Runtime over a temp copy of fixtures/customers-values (SQLite).</summary>
public sealed class ValuesRuntimeFactory() : LoggingRuntimeFactory("customers-values");

/// <summary>Runtime over a temp copy of fixtures/customers-values with a <c>postgres</c> data source in a fresh schema.</summary>
public sealed class PgValuesRuntimeFactory : WebApplicationFactory<Program>
{
    private readonly PgSchema _schema;

    public string ModelFolder { get; }

    public PgValuesRuntimeFactory()
    {
        var variable = TestSupport.NewConnectionVariable();
        ModelFolder = TestSupport.CopyFixture("customers-values", m => TestSupport.AddPostgresDataSource(m, variable));
        _schema = new PgSchema();
        try
        {
            TestSupport.MigratePostgres(ModelFolder, _schema.ConnectionString);
            using (TestSupport.SetEnv(
                ("KARU_MODEL", ModelFolder), ("KARU_DATABASE", null), ("KARU_WEB_ROOT", null), ("KARU_DATASOURCE", null),
                ("KARU_MODEL_COMMIT", RuntimeFactory.Commit), (variable, _schema.ConnectionString)))
            {
                _ = Server;
            }
        }
        catch
        {
            _schema.Dispose();
            throw;
        }
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("datasource", "postgres");
        builder.UseEnvironment("Development");
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (!disposing) return;
        _schema.Dispose();
        try { Directory.Delete(Path.GetDirectoryName(ModelFolder)!, true); } catch (IOException) { }
    }
}

/// <summary>One request of the value-object scenario and what came back.</summary>
public sealed record ValueExchange(string Name, int Status, string Body)
{
    public JsonElement Json => JsonDocument.Parse(Body).RootElement;
}

/// <summary>The shared scenario of the value-object API tests: run on SQLite and on PostgreSQL, same bodies.</summary>
public static class ValueObjectScenario
{
    public static readonly object Billing = new { line1 = "Main St 1", line2 = (string?)null, city = "Berlin", postalCode = "10115", country = "DE" };

    public static async Task<Dictionary<string, ValueExchange>> Run(HttpClient client)
    {
        var log = new Dictionary<string, ValueExchange>();
        async Task<ValueExchange> Send(string name, string method, string path, object? body = null)
        {
            var r = method switch
            {
                "POST" => await client.PostAsJsonAsync(path, body),
                "PUT" => await client.PutAsJsonAsync(path, body),
                _ => await client.GetAsync(path),
            };
            return log[name] = new ValueExchange(name, (int)r.StatusCode, await r.Content.ReadAsStringAsync());
        }
        const string data = "/api/data/customers/Customer";

        // Round trip with every part format: a decimal string, a date and an enum in the optional value field.
        var shipping = new { contact = "Ann", window = "Morning", fee = "12.5", since = "2026-03-01" };
        await Send("create", "POST", data, new { number = "C-1", name = "Acme", billing = Billing, shipping });
        await Send("read", "GET", $"{data}/1");
        // Optional value field left out, then given as null, then as an object of nulls: all read back as null.
        await Send("createNoShipping", "POST", data, new { number = "C-2", name = "Beta", billing = Billing });
        await Send("createNullShipping", "POST", data, new { number = "C-3", name = "Gamma", billing = Billing, shipping = (object?)null });
        await Send("createEmptyShipping", "POST", data, new { number = "C-4", name = "Delta", billing = Billing, shipping = new { contact = (string?)null } });
        await Send("list", "GET", data);

        // Invalid writes store nothing.
        await Send("missingCity", "POST", data, new { number = "C-5", name = "E", billing = new { line1 = "x", postalCode = "1", country = "DE" } });
        await Send("missingBilling", "POST", data, new { number = "C-5", name = "E" });
        await Send("billingNotObject", "POST", data, new { number = "C-5", name = "E", billing = "Main St" });
        await Send("unknownPart", "POST", data, new { number = "C-5", name = "E", billing = new { line1 = "x", city = "c", postalCode = "1", country = "DE", zip = "9" } });
        await Send("longLine", "POST", data, new { number = "C-5", name = "E", billing = new { line1 = new string('x', 121), city = "c", postalCode = "1", country = "DE" } });
        await Send("partTypes", "POST", data, new { number = "C-5", name = "E", billing = Billing, shipping = new { window = "Night", fee = "1.234", since = "01.03.2026" } });
        await Send("afterInvalid", "GET", data);

        // An update that changes one part keeps the others; omitting the optional value field clears it.
        await Send("updateCity", "PUT", $"{data}/1", new { number = "C-1", name = "Acme", billing = new { line1 = "Main St 1", line2 = (string?)null, city = "Hamburg", postalCode = "10115", country = "DE" }, shipping });
        await Send("readUpdated", "GET", $"{data}/1");
        await Send("updateClear", "PUT", $"{data}/1", new { number = "C-1", name = "Acme", billing = Billing });
        await Send("readCleared", "GET", $"{data}/1");
        await Send("updateBadPart", "PUT", $"{data}/2", new { number = "C-2", name = "Beta", billing = new { line1 = "x", city = "", postalCode = "1", country = "D" } });
        return log;
    }

    public static (string Field, string Code) Error(ValueExchange x, int index = 0)
    {
        var e = x.Json.GetProperty("errors")[index];
        return (e.GetProperty("field").GetString()!, e.GetProperty("code").GetString()!);
    }

    /// <summary>The assertions of the scenario, the same for both providers.</summary>
    public static void Assert422AndShapes(Dictionary<string, ValueExchange> log)
    {
        const string billing = """{"line1":"Main St 1","line2":null,"city":"Berlin","postalCode":"10115","country":"DE"}""";
        const string shipping = """{"contact":"Ann","window":"Morning","fee":"12.50","since":"2026-03-01"}""";

        Assert.Equal(201, log["create"].Status);
        Assert.Equal(billing, log["create"].Json.GetProperty("billing").GetRawText());
        Assert.Equal(shipping, log["create"].Json.GetProperty("shipping").GetRawText());
        Assert.Equal(200, log["read"].Status);
        Assert.Equal(billing, log["read"].Json.GetProperty("billing").GetRawText());
        Assert.Equal(shipping, log["read"].Json.GetProperty("shipping").GetRawText());

        foreach (var name in new[] { "createNoShipping", "createNullShipping", "createEmptyShipping" })
            Assert.Equal(201, log[name].Status);
        var items = log["list"].Json.GetProperty("items");
        Assert.Equal(4, items.GetArrayLength());
        Assert.Equal(billing, items[0].GetProperty("billing").GetRawText());
        Assert.Equal(shipping, items[0].GetProperty("shipping").GetRawText());
        for (var i = 1; i < 4; i++)
        {
            Assert.Equal(billing, items[i].GetProperty("billing").GetRawText());
            Assert.Equal(JsonValueKind.Null, items[i].GetProperty("shipping").ValueKind);
        }

        Assert.Equal(422, log["missingCity"].Status);
        Assert.Equal(("billing.city", "required"), Error(log["missingCity"]));
        Assert.Single(log["missingCity"].Json.GetProperty("errors").EnumerateArray());
        Assert.Equal(422, log["missingBilling"].Status);
        Assert.Equal(("billing", "required"), Error(log["missingBilling"]));
        Assert.Equal(("billing", "type"), Error(log["billingNotObject"]));
        Assert.Equal("Billing must be an object of Address fields.", log["billingNotObject"].Json.GetProperty("errors")[0].GetProperty("message").GetString());
        Assert.Equal(("billing.zip", "unknownField"), Error(log["unknownPart"]));
        Assert.Equal("Address has no field 'zip'.", log["unknownPart"].Json.GetProperty("errors")[0].GetProperty("message").GetString());
        Assert.Equal(("billing.line1", "maxLength"), Error(log["longLine"]));
        Assert.Equal(new[] { ("shipping.window", "enum"), ("shipping.fee", "scale"), ("shipping.since", "type") },
            log["partTypes"].Json.GetProperty("errors").EnumerateArray()
                .Select(e => (e.GetProperty("field").GetString()!, e.GetProperty("code").GetString()!)).ToArray());
        Assert.Equal(4, log["afterInvalid"].Json.GetProperty("total").GetInt32());

        Assert.Equal(200, log["updateCity"].Status);
        Assert.Equal("""{"line1":"Main St 1","line2":null,"city":"Hamburg","postalCode":"10115","country":"DE"}""",
            log["readUpdated"].Json.GetProperty("billing").GetRawText());
        Assert.Equal(shipping, log["readUpdated"].Json.GetProperty("shipping").GetRawText());
        Assert.Equal(200, log["updateClear"].Status);
        Assert.Equal(billing, log["readCleared"].Json.GetProperty("billing").GetRawText());
        Assert.Equal(JsonValueKind.Null, log["readCleared"].Json.GetProperty("shipping").ValueKind);
        Assert.Equal(422, log["updateBadPart"].Status);
        Assert.Equal(new[] { ("billing.city", "required"), ("billing.country", "minLength") },
            log["updateBadPart"].Json.GetProperty("errors").EnumerateArray()
                .Select(e => (e.GetProperty("field").GetString()!, e.GetProperty("code").GetString()!)).ToArray());
    }
}

/// <summary>Value fields over the HTTP API on SQLite (add-children-and-value-objects group 4).</summary>
public sealed class ValueObjectApiTests
{
    [Fact]
    public async Task Value_fields_round_trip_validate_and_update_on_sqlite()
    {
        using var factory = new ValuesRuntimeFactory();
        using var client = factory.SignedInClient();
        ValueObjectScenario.Assert422AndShapes(await ValueObjectScenario.Run(client));
    }

    [Fact]
    public async Task Part_columns_are_flattened_and_an_empty_optional_value_field_is_all_null()
    {
        using var factory = new ValuesRuntimeFactory();
        using var client = factory.SignedInClient();
        await client.PostAsJsonAsync("/api/data/customers/Customer", new { number = "C-1", name = "A", billing = ValueObjectScenario.Billing });
        using var connection = new Karu.Data.Sqlite.SqliteProvider(TestSupport.DatabaseOf(factory.ModelFolder)).Connections.Open();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT billing_line1 || '|' || billing_city || '|' || billing_postal_code, billing_line2, " +
            "shipping_contact, shipping_window, shipping_fee, shipping_since FROM customers_customer";
        using var reader = cmd.ExecuteReader();
        Assert.True(reader.Read());
        Assert.Equal("Main St 1|Berlin|10115", reader.GetString(0));
        for (var i = 1; i <= 5; i++) Assert.True(reader.IsDBNull(i), $"column {i} should be NULL");
    }
}
