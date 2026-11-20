using System.Net.Http.Json;
using System.Text.Json;
using Dapper;
using Karu.Data.PostgreSql;
using Karu.Data.Sqlite;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Karu.Runtime.Tests;

/// <summary>
/// add-handlers-and-events task 9.4: the runtime over a copy of the real sample with its built extension project
/// (ApplyPriceChange and RecordPriceChange, design D10), signed in as manager.dev, on SQLite and on PostgreSQL.
/// command-handlers "Reprice an active product", "Changed record breaks an entity rule" and "Reprice on PostgreSQL";
/// event-subscribers "Price change recorded with the reprice"; domain-events "Refused command fires nothing".
/// </summary>
public sealed class SampleEventApiTests
{
    private const string PgVariable = "KARU_POSTGRES_CONNECTION";
    private const string Data = "/api/data/catalogue";
    private const string Reprice = "/api/command/catalogue/RepriceProduct";
    private const string RuleMessage = "Premium products need at least 12 warranty months.";

    private sealed record Exchange(string Request, int Status, string Body)
    {
        public JsonElement Json => JsonDocument.Parse(Body).RootElement;
    }

    /// <summary>A copy of the sample whose extension sources are older than the copied build output (no KARU913).</summary>
    private static string CopySample()
    {
        var model = TestSupport.CopyBackoffice();
        ExtensionFixture.SourcesBeforeBuild(model);
        return model;
    }

    private static Func<string, string?> Env(string? pg) => n => n switch
    {
        "KARU_MODEL_COMMIT" => RuntimeFactory.Commit,
        PgVariable => pg,
        _ => null,
    };

    /// <summary>Starts the runtime on <paramref name="model"/> (PostgreSQL when <paramref name="pg"/> is set), signs in
    /// as manager.dev, runs <paramref name="body"/> and stops. Returns the log.</summary>
    private static async Task<IReadOnlyList<string>> Serve(string model, string? pg, Func<HttpClient, Task> body)
    {
        var logs = new CapturingLoggerProvider();
        await using var app = RuntimeHost.Build(new RuntimeOptions(model, DataSource: pg is null ? null : "postgres"),
            TestSupport.Development("--urls", "http://127.0.0.1:0"), b => b.AddProvider(logs), Env(pg));
        await app.StartAsync();
        try
        {
            var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
            using var client = new HttpClient { BaseAddress = new Uri(address) };
            await TestSupport.SignIn(client);
            await body(client);
        }
        finally
        {
            await app.StopAsync();
        }
        return logs.Messages;
    }

    /// <summary>The scenario's requests, in order. Indexes used by <see cref="AssertScenario"/>:
    /// 0 brand, 1 category, 2-3 product A (100.00) created and approved (published), 4 reprice by 10, 5 read A, 6 price changes;
    /// 7-8 product B (950.00, warrantyMonths 6) created and published, 9 reprice by 10, 10 read B;
    /// 11 product C (Draft), 12 reprice it; 13-14 product D (1299.99) created and published, 15 reprice by -12.5;
    /// 16 price changes at the end.</summary>
    private static async Task<List<Exchange>> Scenario(HttpClient client)
    {
        var log = new List<Exchange>();
        async Task<JsonElement> Send(string method, string path, object? body = null)
        {
            using var r = method == "POST" ? await client.PostAsJsonAsync(path, body) : await client.GetAsync(path);
            var text = await r.Content.ReadAsStringAsync();
            log.Add(new($"{method} {path}", (int)r.StatusCode, text));
            return JsonDocument.Parse(text).RootElement.Clone();
        }
        var brand = (await Send("POST", $"{Data}/Brand", new { name = "Lumina" })).GetProperty("id").GetInt64();
        var category = (await Send("POST", $"{Data}/Category", new { name = "Televisions" })).GetProperty("id").GetInt64();
        async Task<long> Product(string sku, string price, int warrantyMonths, bool publish = true)
        {
            var id = (await Send("POST", $"{Data}/Product",
                new { sku, name = "Product " + sku, brand, category, price, warrantyMonths })).GetProperty("id").GetInt64();
            // PublishProduct is [System]: publication setup completes the declared reviews with their own actors.
            if (publish)
            {
                var publication = await SampleApprovalSupport.Publish(client, id);
                // Keep the scenario's publication slot as the genuine final decision response.
                log.Add(new($"POST {publication.DecisionPath}", 200, publication.Reply.GetRawText()));
            }
            return id;
        }

        var a = await Product("RP-A", "100.00", 0);
        await Send("POST", $"{Reprice}/{a}", new { percent = 10 });
        await Send("GET", $"{Data}/Product/{a}");
        await Send("GET", $"{Data}/PriceChange?size=100");

        var b = await Product("RP-B", "950.00", 6);
        await Send("POST", $"{Reprice}/{b}", new { percent = 10 });
        await Send("GET", $"{Data}/Product/{b}");

        var c = await Product("RP-C", "100.00", 0, publish: false);
        await Send("POST", $"{Reprice}/{c}", new { percent = 10 });

        var d = await Product("RP-D", "1299.99", 24);
        await Send("POST", $"{Reprice}/{d}", new { percent = -12.5 });
        await Send("GET", $"{Data}/PriceChange?size=100");
        return log;
    }

    private static long Id(Exchange e) => e.Json.GetProperty("id").GetInt64();

    private static async Task<long> Assignment(HttpClient client, long product) =>
        (await client.GetFromJsonAsync<JsonElement>("/api/approvals/pending?size=100")).GetProperty("items").EnumerateArray()
            .Single(i => i.GetProperty("recordId").GetInt64() == product).GetProperty("assignmentId").GetInt64();

    private static List<JsonElement> Items(Exchange e) => [.. e.Json.GetProperty("items").EnumerateArray()];

    private static void AssertScenario(List<Exchange> log)
    {
        Assert.Equal(17, log.Count);
        Assert.All(log.Take(4), e => Assert.True(e.Status is 200 or 201, $"{e.Request}: {e.Status} {e.Body}"));
        var a = Id(log[2]);

        // command-handlers "Reprice an active product": 200 with price "110.00", and a following read returns 110.00
        Assert.True(log[4].Status == 200, log[4].Body);
        Assert.Equal($"POST {Reprice}/{a}", log[4].Request);
        Assert.Equal("110.00", log[4].Json.GetProperty("price").GetString());
        Assert.Equal("Active", log[4].Json.GetProperty("status").GetString());
        Assert.Equal(200, log[5].Status);
        Assert.Equal("110.00", log[5].Json.GetProperty("price").GetString());
        Assert.Equal(log[5].Body, log[4].Body);

        // event-subscribers "Price change recorded with the reprice": one live PriceChange for the product, with price
        // 110.00 and percent 10.00, committed with the reprice
        Assert.Equal(200, log[6].Status);
        var change = Assert.Single(Items(log[6]));
        Assert.Equal(a, change.GetProperty("product").GetProperty("id").GetInt64());
        Assert.Equal("110.00", change.GetProperty("price").GetString());
        Assert.Equal("10.00", change.GetProperty("percent").GetString());

        // command-handlers "Changed record breaks an entity rule": 950.00 by 10 percent is 1045.00, a premium price, and
        // warrantyMonths 6 breaks PremiumNeedsWarranty: 422 with the rule error, the price stays 950.00, nothing recorded
        Assert.True(log[7].Status == 201 && log[8].Status == 200, log[8].Body);
        var b = Id(log[7]);
        Assert.Equal($"POST {Reprice}/{b}", log[9].Request);
        Assert.Equal(422, log[9].Status);
        Assert.Equal($$"""{"errors":[{"field":"warrantyMonths","code":"rule","message":"{{RuleMessage}}"}]}""", log[9].Body);
        Assert.Equal("950.00", log[10].Json.GetProperty("price").GetString());
        Assert.False(log[10].Json.GetProperty("premium").GetBoolean());

        // domain-events "Refused command fires nothing": a Draft product is 409 notAvailable, and no event fires (no
        // PriceChange for it)
        Assert.Equal(201, log[11].Status);
        var c = Id(log[11]);
        Assert.Equal($"POST {Reprice}/{c}", log[12].Request);
        Assert.Equal(409, log[12].Status);
        Assert.Equal($$"""{"errors":[{"field":null,"code":"notAvailable","message":"Reprice product is not available for Product {{c}} in state Draft."}]}""",
            log[12].Body);

        // command-handlers "Reprice on PostgreSQL" (asserted on both providers): 1299.99 by -12.5 percent is 1137.49
        Assert.True(log[13].Status == 201 && log[14].Status == 200, log[14].Body);
        var d = Id(log[13]);
        Assert.True(log[15].Status == 200, log[15].Body);
        Assert.Equal("1137.49", log[15].Json.GetProperty("price").GetString());

        // Only the two successful reprices left a PriceChange, in order
        var changes = Items(log[16]);
        Assert.Equal([(a, "110.00", "10.00"), (d, "1137.49", "-12.50")], changes.Select(i =>
            (i.GetProperty("product").GetProperty("id").GetInt64(), i.GetProperty("price").GetString(), i.GetProperty("percent").GetString())));
    }

    private static void AssertExtensionLoaded(IReadOnlyList<string> logs)
    {
        Assert.Single(logs, m => m.StartsWith("Extension project Catalogue.Extensions loaded from "));
        Assert.DoesNotContain(logs, m => m.Contains("KARU9"));
    }

    private const string StoredChanges = "SELECT product_id, price, percent FROM catalogue_price_change WHERE deleted_at IS NULL ORDER BY id";

    [Fact]
    public async Task Reprice_rule_refusal_and_price_changes_on_sqlite()
    {
        var model = CopySample();
        try
        {
            TestSupport.Migrate(model);
            List<Exchange> log = [];
            var logs = await Serve(model, null, async c => log = await Scenario(c));
            AssertExtensionLoaded(logs);
            AssertScenario(log);

            using var c = new SqliteProvider(TestSupport.DatabaseOf(model)).Connections.Open();
            var rows = c.Query<(long Product, decimal Price, decimal Percent)>(StoredChanges).ToList();
            Assert.Equal([(Id(log[2]), 110.00m, 10.00m), (Id(log[13]), 1137.49m, -12.50m)], rows);
        }
        finally
        {
            try { Directory.Delete(Path.GetDirectoryName(model)!, true); } catch (IOException) { }
        }
    }

    // command-handlers "Reprice on PostgreSQL": the same responses as SQLite, with price "1137.49"
    [PostgresFact]
    public async Task Reprice_on_postgresql_gives_the_same_responses_as_sqlite()
    {
        var sqliteModel = CopySample();
        var pgModel = CopySample();
        using var schema = new PgSchema();
        try
        {
            TestSupport.Migrate(sqliteModel);
            List<Exchange> sqlite = [];
            await Serve(sqliteModel, null, async c => sqlite = await Scenario(c));

            TestSupport.MigratePostgres(pgModel, schema.ConnectionString);
            List<Exchange> pg = [];
            var logs = await Serve(pgModel, schema.ConnectionString, async c => pg = await Scenario(c));
            AssertExtensionLoaded(logs);
            AssertScenario(pg);
            Assert.Equal(sqlite, pg);
            Assert.False(File.Exists(TestSupport.DatabaseOf(pgModel)));

            using var provider = new PostgreSqlProvider(schema.ConnectionString);
            using var c = provider.Connections.Open();
            var rows = c.Query<(long Product, decimal Price, decimal Percent)>(StoredChanges).ToList();
            Assert.Equal([(Id(pg[2]), 110.00m, 10.00m), (Id(pg[13]), 1137.49m, -12.50m)], rows);
            Assert.Equal(950.00m, c.ExecuteScalar<decimal>("SELECT price FROM catalogue_product WHERE sku = 'RP-B'"));
        }
        finally
        {
            foreach (var model in new[] { sqliteModel, pgModel })
                try { Directory.Delete(Path.GetDirectoryName(model)!, true); } catch (IOException) { }
        }
    }
}
