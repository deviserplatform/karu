using System.Net;
using System.Text.Json;
using Dapper;
using Karu.Data.PostgreSql;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;

namespace Karu.Runtime.Tests;

/// <summary>
/// add-alter-migrations task 8.3 (schema-migrations "Startup check after alter migrations" and the runtime part of
/// "Hint removed after the rename"): a temp copy of samples/backoffice is migrated with its committed
/// <c>0001_create_catalogue.sql</c>, <c>0002_add_premium.sql</c> (add-extension-sdk) and <c>0003_add_price_change.sql</c>
/// (add-handlers-and-events), taken back to that state (the customers feature of add-children-and-value-objects D12 and its
/// 0004 scripts are removed from the copy, so the alter script stays 0004_alter_product.sql), given rows, then edited (ean added, warrantyMonths renamed to warrantyPeriod with
/// <c>renamedFrom</c>, name unique) and taken through `karu migrations add` and `karu migrate`. Only the copy changes.
/// </summary>
public class AlterMigrationStartupTests
{
    private const string Admin = "admin.dev";
    private const string PgVariable = "KARU_POSTGRES_CONNECTION";

    private const string WarrantyMonths = "      warrantyMonths: { type: int, required: true, min: 0, max: 120 }\n";
    private const string WarrantyPeriod = "      warrantyPeriod: { type: int, required: true, min: 0, max: 120, renamedFrom: warrantyMonths }\n";
    private const string Hint = ", renamedFrom: warrantyMonths";

    /// <summary>Two brands, one category, three products (the second soft-deleted); same rows on both dialects.</summary>
    private static string Seed(string deletedAt) =>
        "INSERT INTO catalogue_brand (name) VALUES ('Lumina'), ('Nordwave');\n" +
        "INSERT INTO catalogue_category (name) VALUES ('Audio');\n" +
        "INSERT INTO catalogue_product (deleted_at, sku, name, brand_id, category_id, price, warranty_months, status) VALUES " +
        "(NULL, 'TV-1', 'Vision', 1, 1, 1299.5, 24, 'Draft'), " +
        $"({deletedAt}, 'TV-2', 'Vision', 2, 1, 899, 12, 'Discontinued'), " +
        "(NULL, 'SP-1', 'Sound', 2, 1, 49.99, 6, 'Active');";

    private static void Replace(string file, string from, string to)
    {
        var text = File.ReadAllText(file);
        Assert.Contains(from, text);
        File.WriteAllText(file, text.Replace(from, to));
    }

    private static string AppYaml(string model) => Path.Combine(model, "features", "catalogue", "catalogue.app.yaml");

    /// <summary>Spec "Rows kept on SQLite and PostgreSQL" in the copy's YAML. The UI file's "Pricing and warranty" section
    /// lists the field, so it follows the rename.</summary>
    private static void ChangeProduct(string model)
    {
        var app = AppYaml(model);
        Replace(app, "      name:           { type: string, required: true, max: 200 }",
            "      name:           { type: string, required: true, unique: true, max: 200 }");
        Replace(app, WarrantyMonths, WarrantyPeriod);
        Replace(app, "default: Draft }\n", "default: Draft }\n      ean:            { type: string, max: 13 }\n");
        Replace(Path.Combine(model, "features", "catalogue", "catalogue.ui.yaml"), "warrantyMonths", "warrantyPeriod");
    }

    private static (int Code, string Out, string Err) Cli(params string[] args)
    {
        var o = new StringWriter(); var e = new StringWriter();
        var code = Karu.Cli.Program.Run(args, o, e);
        return (code, o.ToString(), e.ToString());
    }

    private static Func<string, string?> Env(string? pgConnection = null) => n => n switch
    {
        "KARU_MODEL_COMMIT" => RuntimeFactory.Commit,
        PgVariable => pgConnection,
        _ => null,
    };

    private static RuntimeStartupException StartFails(string model, string? dataSource = null, string? pg = null)
    {
        var ex = Assert.Throws<RuntimeStartupException>(() =>
            RuntimeHost.Build(new RuntimeOptions(model, DataSource: dataSource), TestSupport.Development(), null, Env(pg)));
        Assert.NotEqual(0, ex.ExitCode);
        return ex;
    }

    /// <summary>Starts the runtime on <paramref name="model"/>, signs in as admin.dev and returns the product list items.</summary>
    private static async Task<List<JsonElement>> ListProducts(string model, string? dataSource = null, string? pg = null)
    {
        await using var app = RuntimeHost.Build(new RuntimeOptions(model, DataSource: dataSource),
            TestSupport.Development("--urls", "http://127.0.0.1:0"), null, Env(pg));
        await app.StartAsync();
        try
        {
            var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
            using var client = new HttpClient { BaseAddress = new Uri(address) };
            await TestSupport.SignIn(client, Admin);
            var r = await client.GetAsync("/api/data/catalogue/Product?size=100");
            Assert.Equal(HttpStatusCode.OK, r.StatusCode);
            using var doc = JsonDocument.Parse(await r.Content.ReadAsStringAsync());
            return [.. doc.RootElement.GetProperty("items").EnumerateArray().Select(i => i.Clone())];
        }
        finally
        {
            await app.StopAsync();
        }
    }

    /// <summary>Spec "Serving after an alter migration": the two live products with their former values.</summary>
    private static void AssertServed(List<JsonElement> items)
    {
        var bySku = items.ToDictionary(i => i.GetProperty("sku").GetString()!);
        Assert.Equal(["SP-1", "TV-1"], bySku.Keys.Order(StringComparer.Ordinal));
        void Check(string sku, string name, long brand, string price, int warranty, string status)
        {
            var p = bySku[sku];
            Assert.Equal(name, p.GetProperty("name").GetString());
            Assert.Equal(brand, p.GetProperty("brand").GetProperty("id").GetInt64());
            Assert.Equal(price, p.GetProperty("price").GetString());
            Assert.Equal(warranty, p.GetProperty("warrantyPeriod").GetInt32());
            Assert.Equal(status, p.GetProperty("status").GetString());
            Assert.False(p.TryGetProperty("warrantyMonths", out _));
            Assert.True(!p.TryGetProperty("ean", out var ean) || ean.ValueKind == JsonValueKind.Null, $"ean of {sku}: {ean}");
        }
        Check("TV-1", "Vision", 1, "1299.50", 24, "Draft");
        Check("SP-1", "Sound", 2, "49.99", 6, "Active");
    }

    private static string[] Scripts(string model, string dialect) =>
        [.. Directory.GetFiles(Path.Combine(model, "migrations", dialect)).Select(Path.GetFileName).Order(StringComparer.Ordinal)!];

    [Fact]
    public async Task Alter_migration_startup_on_sqlite()
    {
        var model = TestSupport.CopyBackofficeAt0003();
        try
        {
            TestSupport.Migrate(model);
            TestSupport.Sql(model, Seed("'2026-10-29 10:00:00.000'"));
            ChangeProduct(model);

            // "Field renamed without a migration".
            var drift = StartFails(model);
            Assert.Equal(3, drift.ExitCode);
            Assert.Contains(drift.Messages, m => m.Contains("run `karu migrations add`"));

            var add = Cli("migrations", "add", model);
            Assert.True(add.Code == 0, add.Err);
            Assert.Equal(["0001_create_catalogue.sql", "0002_add_premium.sql", "0003_add_price_change.sql", "0004_alter_product.sql"], Scripts(model, "sqlite"));
            Assert.Equal(["0001_create_catalogue.sql", "0002_add_premium.sql", "0003_add_price_change.sql", "0004_alter_product.sql"], Scripts(model, "postgresql"));
            Assert.DoesNotContain("review before", add.Out);

            // "Alter script not applied".
            var pending = StartFails(model);
            Assert.Equal(3, pending.ExitCode);
            Assert.Contains(pending.Messages, m => m.Contains("0004_alter_product.sql") && m.Contains("run `karu migrate`"));

            using (TestSupport.SetEnv(("KARU_DATASOURCE", null)))
            {
                var migrate = Cli("migrate", model);
                Assert.True(migrate.Code == 0, migrate.Err);
                Assert.Equal("applied 0004_alter_product.sql", migrate.Out.Trim());
            }

            // "Serving after an alter migration".
            AssertServed(await ListProducts(model));

            // "Hint removed after the rename": no schema change, no file, and the runtime still starts and serves.
            Replace(AppYaml(model), Hint, "");
            var again = Cli("migrations", "add", model);
            Assert.True(again.Code == 0, again.Err);
            Assert.Equal("no schema changes", again.Out.Trim());
            Assert.Equal(["0001_create_catalogue.sql", "0002_add_premium.sql", "0003_add_price_change.sql", "0004_alter_product.sql"], Scripts(model, "sqlite"));
            AssertServed(await ListProducts(model));
        }
        finally
        {
            try { Directory.Delete(Path.GetDirectoryName(model)!, true); } catch (IOException) { }
        }
    }

    [PostgresFact]
    public async Task Serving_after_an_alter_migration_on_postgresql()
    {
        var model = TestSupport.CopyBackofficeAt0003();
        using var schema = new PgSchema();
        try
        {
            TestSupport.MigratePostgres(model, schema.ConnectionString);
            using (var provider = new PostgreSqlProvider(schema.ConnectionString))
            using (var c = provider.Connections.Open())
                c.Execute(Seed("'2026-10-29 10:00:00+00'"));
            ChangeProduct(model);

            var add = Cli("migrations", "add", model);
            Assert.True(add.Code == 0, add.Err);
            var pending = StartFails(model, "postgres", schema.ConnectionString);
            Assert.Contains(pending.Messages, m => m.Contains("0004_alter_product.sql") && m.Contains("run `karu migrate`"));

            TestSupport.MigratePostgres(model, schema.ConnectionString);
            AssertServed(await ListProducts(model, "postgres", schema.ConnectionString));
            Assert.False(File.Exists(TestSupport.DatabaseOf(model)));
        }
        finally
        {
            try { Directory.Delete(Path.GetDirectoryName(model)!, true); } catch (IOException) { }
        }
    }
}
