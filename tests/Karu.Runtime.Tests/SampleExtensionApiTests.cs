using System.Net;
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
/// add-extension-sdk task 10.3: the runtime over a copy of the real sample with its built extension project
/// (samples/backoffice/extensions/Catalogue.Extensions, built through this project's ProjectReference), on SQLite and on
/// PostgreSQL. Business-rules "Entity rule on create", computed-fields "Create sets the stored value", and the ui-metadata
/// scenarios "Product list columns" (the pilot without its UI file) and "Premium read-only on the detail page".
/// </summary>
public sealed class SampleExtensionApiTests
{
    private const string PgVariable = "KARU_POSTGRES_CONNECTION";
    private const string RuleMessage = "Premium products need at least 12 warranty months.";

    private sealed record Exchange(string Request, int Status, string Body);

    /// <summary>A copy of the sample whose extension sources are older than the copied build output (File.Copy does not
    /// keep file times, so the copy would otherwise report KARU913).</summary>
    private static string CopySample(Action<string>? prepare = null)
    {
        var model = TestSupport.CopyBackoffice();
        ExtensionFixture.SourcesBeforeBuild(model);
        prepare?.Invoke(model);
        return model;
    }

    private static Func<string, string?> Env(string? pg) => n => n switch
    {
        "KARU_MODEL_COMMIT" => RuntimeFactory.Commit,
        PgVariable => pg,
        _ => null,
    };

    /// <summary>Starts the runtime on <paramref name="model"/> (PostgreSQL when <paramref name="pg"/> is set), signs in
    /// as manager.dev, runs <paramref name="body"/> and stops. Returns the startup log.</summary>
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

    private static void AssertExtensionLoaded(string model, IReadOnlyList<string> logs)
    {
        var line = Assert.Single(logs, m => m.StartsWith("Extension project Catalogue.Extensions loaded from "));
        Assert.StartsWith("Extension project Catalogue.Extensions loaded from " + Path.Combine(model, "extensions", "Catalogue.Extensions"), line);
        Assert.EndsWith("Catalogue.Extensions.dll", line);
        Assert.DoesNotContain(logs, m => m.Contains("KARU9"));
    }

    /// <summary>The rule failure (nothing stored), then a premium product that passes, and a product below 1000.</summary>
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
        var brand = (await Send("POST", "/api/data/catalogue/Brand", new { name = "Lumina" })).GetProperty("id").GetInt64();
        var category = (await Send("POST", "/api/data/catalogue/Category", new { name = "Televisions" })).GetProperty("id").GetInt64();
        object Product(string sku, string price, int warrantyMonths) =>
            new { sku, name = "Product " + sku, brand, category, price, warrantyMonths };

        await Send("POST", "/api/data/catalogue/Product", Product("EXT-1", "1500.00", 6));
        await Send("GET", "/api/data/catalogue/Product");
        var premium = await Send("POST", "/api/data/catalogue/Product", Product("EXT-2", "1299.00", 12));
        await Send("GET", $"/api/data/catalogue/Product/{premium.GetProperty("id").GetInt64()}");
        await Send("POST", "/api/data/catalogue/Product", Product("EXT-3", "999.99", 0));
        return log;
    }

    private static void AssertScenario(List<Exchange> log)
    {
        // business-rules "Entity rule on create": 422 with the one rule error, and no product stored
        Assert.Equal((422, "POST /api/data/catalogue/Product"), (log[2].Status, log[2].Request));
        Assert.Equal($$"""{"errors":[{"field":"warrantyMonths","code":"rule","message":"{{RuleMessage}}"}]}""", log[2].Body);
        Assert.Equal(200, log[3].Status);
        Assert.Equal(0, JsonDocument.Parse(log[3].Body).RootElement.GetProperty("total").GetInt32());

        // computed-fields "Create sets the stored value": 201 with premium true, read back the same
        Assert.Equal(201, log[4].Status);
        var created = JsonDocument.Parse(log[4].Body).RootElement;
        Assert.True(created.GetProperty("premium").GetBoolean());
        Assert.Equal("1299.00", created.GetProperty("price").GetString());
        Assert.Equal(200, log[5].Status);
        Assert.True(JsonDocument.Parse(log[5].Body).RootElement.GetProperty("premium").GetBoolean());

        // below the threshold: no warranty needed and not premium
        Assert.Equal(201, log[6].Status);
        Assert.False(JsonDocument.Parse(log[6].Body).RootElement.GetProperty("premium").GetBoolean());
    }

    private const string StoredPremium = "SELECT sku, premium FROM catalogue_product ORDER BY sku";

    [Fact]
    public async Task Premium_rule_and_stored_value_on_sqlite()
    {
        var model = CopySample();
        try
        {
            TestSupport.Migrate(model);
            List<Exchange> log = [];
            var logs = await Serve(model, null, async c => log = await Scenario(c));
            AssertExtensionLoaded(model, logs);
            AssertScenario(log);

            using var c = new SqliteProvider(TestSupport.DatabaseOf(model)).Connections.Open();
            var rows = c.Query<(string Sku, long Premium)>(StoredPremium).ToList();
            Assert.Equal([("EXT-2", 1L), ("EXT-3", 0L)], rows); // the stored row holds true; EXT-1 was never written
        }
        finally
        {
            try { Directory.Delete(Path.GetDirectoryName(model)!, true); } catch (IOException) { }
        }
    }

    [PostgresFact]
    public async Task Premium_rule_and_stored_value_on_postgresql_give_the_same_responses_as_sqlite()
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
            AssertExtensionLoaded(pgModel, logs);
            AssertScenario(pg);
            Assert.Equal(sqlite, pg);
            Assert.False(File.Exists(TestSupport.DatabaseOf(pgModel)));

            using var provider = new PostgreSqlProvider(schema.ConnectionString);
            using var c = provider.Connections.Open();
            var rows = c.Query<(string Sku, bool Premium)>(StoredPremium).ToList();
            Assert.Equal([("EXT-2", true), ("EXT-3", false)], rows);
        }
        finally
        {
            foreach (var model in new[] { sqliteModel, pgModel })
                try { Directory.Delete(Path.GetDirectoryName(model)!, true); } catch (IOException) { }
        }
    }

    private static Dictionary<string, JsonElement> Pages(JsonElement metadata) =>
        metadata.GetProperty("pages").EnumerateArray().ToDictionary(p => p.GetProperty("name").GetString()!);

    // ui-metadata "Product list columns": the pilot model without its UI file
    [Fact]
    public async Task Pilot_without_its_ui_file_lists_premium_as_a_sortable_column()
    {
        var model = CopySample(m => File.Delete(Path.Combine(m, "features", "catalogue", "catalogue.ui.yaml")));
        try
        {
            TestSupport.Migrate(model);
            JsonElement metadata = default;
            await Serve(model, null, async c => metadata = await c.GetFromJsonAsync<JsonElement>("/api/metadata"));
            var pages = Pages(metadata);
            var list = pages["ProductList"];
            Assert.True(list.GetProperty("isDefault").GetBoolean());
            var columns = list.GetProperty("columns").EnumerateArray().ToList();
            Assert.Equal(["sku", "name", "brand", "category", "price", "warrantyMonths", "status", "premium"],
                columns.Select(c => c.GetProperty("field").GetString()));
            Assert.Equal("ref", columns.Single(c => c.GetProperty("field").GetString() == "brand").GetProperty("type").GetString());
            var premium = columns.Single(c => c.GetProperty("field").GetString() == "premium");
            Assert.Equal("bool", premium.GetProperty("type").GetString());
            Assert.True(premium.GetProperty("sortable").GetBoolean()); // stored, so it has a column to sort on
            var action = Assert.Single(list.GetProperty("actions").EnumerateArray());
            Assert.Equal(("create", "ProductCreate"), (action.GetProperty("name").GetString(), action.GetProperty("page").GetString()));
            Assert.Equal("ProductDetail", list.GetProperty("detailPage").GetString());

            // the default create form leaves the computed field out, the detail page shows it read-only
            Assert.DoesNotContain(pages["ProductCreate"].GetProperty("fields").EnumerateArray(), f => f.GetProperty("field").GetString() == "premium");
            var detail = pages["ProductDetail"].GetProperty("fields").EnumerateArray().Single(f => f.GetProperty("field").GetString() == "premium");
            Assert.True(detail.GetProperty("readOnly").GetBoolean());
        }
        finally
        {
            try { Directory.Delete(Path.GetDirectoryName(model)!, true); } catch (IOException) { }
        }
    }
}
