using System.Net;
using Karu.Data.Migrations;
using Karu.Data.SqlServer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Karu.Runtime.Tests;

/// <summary>
/// Runtime over a temp copy of fixtures/catalogue-views in Development whose <c>sqlserver</c> data source reads a per-test
/// connection variable, migrated with the fixture's SQL Server script under its own login, user and schema and started
/// with <c>--datasource sqlserver</c>. Disposing it stops the host, then removes the login and everything it owns.
/// </summary>
public sealed class SqlServerViewsRuntimeFactory : WebApplicationFactory<Program>
{
    private readonly SqlServerLogin _login;

    public string ModelFolder { get; }

    public SqlServerViewsRuntimeFactory()
    {
        var variable = TestSupport.NewConnectionVariable();
        ModelFolder = TestSupport.CopyFixture("catalogue-views", m =>
        {
            var file = Path.Combine(m, "infra", "datasources.yaml");
            var text = File.ReadAllText(file);
            Assert.Contains("KARU_SQLSERVER_CONNECTION", text);
            File.WriteAllText(file, text.Replace("KARU_SQLSERVER_CONNECTION", variable));
        });
        _login = new SqlServerLogin();
        try
        {
            using (var provider = new SqlServerProvider(_login.ConnectionString))
            {
                var result = new MigrationRunner(provider).Migrate(Path.Combine(ModelFolder, "migrations", SqlServerProvider.DialectName));
                Assert.True(result.Succeeded, result.Failure?.Message);
            }
            using (TestSupport.SetEnv(
                ("KARU_MODEL", ModelFolder), ("KARU_DATABASE", null), ("KARU_WEB_ROOT", null), ("KARU_DATASOURCE", null),
                ("KARU_MODEL_COMMIT", RuntimeFactory.Commit), (variable, _login.ConnectionString)))
            {
                _ = Server; // build now, while the environment is set
            }
        }
        catch
        {
            base.Dispose(true);
            _login.Dispose();
            throw;
        }
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development"); // the fixture's dev identity
        builder.UseSetting("datasource", "sqlserver");
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (!disposing) return;
        _login.Dispose();
        try { Directory.Delete(Path.GetDirectoryName(ModelFolder)!, true); } catch (IOException) { }
    }
}

/// <summary>
/// add-sqlserver-provider 9.4: the <c>view</c> parameter gives the same statuses and bodies on SQL Server as on SQLite, and
/// the record API creates, edits, filters with <c>contains</c> and deletes over fixtures/catalogue-views. Skipped without
/// <c>KARU_TEST_SQLSERVER</c>.
/// </summary>
public sealed class SqlServerViewApiTests
{
    private const string List = "/api/list/catalogue/ProductList";

    [SqlServerFact]
    public async Task Sqlserver_views_match_sqlite()
    {
        var sqlite = await ViewApiCases.Run(false);
        var sqlserver = await ViewApiCases.RunSqlServer();

        Assert.Equal(sqlite.Count, sqlserver.Count);
        for (var i = 0; i < sqlite.Count; i++) Assert.Equal(sqlite[i], sqlserver[i]);
        ViewApiCases.AssertSpotChecks(sqlserver);
    }

    [SqlServerFact]
    public async Task Records_are_created_edited_filtered_listed_and_deleted()
    {
        using var f = new SqlServerViewsRuntimeFactory();
        var api = CommandsApi.For(f);
        var brand = await api.Create("Brand", new { name = "Lumina" });
        var category = await api.Create("Category", new { name = "Televisions" });
        var oled = await api.Create("Product", CatalogueApi.Product("TV-55-OLED", "OLED 55 [promo] 50%", brand, category, "1299.00", "Active"));
        var other = await api.Create("Product", CatalogueApi.Product("SB-200", "Soundbar 200", brand, category, "299.00", "Draft"));

        // create: the stored values read back
        var read = await api.Product(oled);
        Assert.Equal(HttpStatusCode.OK, read.Status);
        Assert.Equal("TV-55-OLED", read.Body.GetProperty("sku").GetString());
        Assert.Equal("1299.00", read.Body.GetProperty("price").GetString());

        // duplicate unique value: a validation error, not a server error
        var duplicate = await api.Send(HttpMethod.Post, "/api/data/catalogue/Product", CommandsApi.Manager,
            CatalogueApi.Product("TV-55-OLED", "Again", brand, category, "1.00", "Draft"));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, duplicate.Status);

        // edit
        var edit = await api.Send(HttpMethod.Put, $"/api/data/catalogue/Product/{other}", CommandsApi.Manager,
            CatalogueApi.Product("SB-200", "Soundbar 200 Pro", brand, category, "349.00", "Draft"));
        Assert.True(edit.Status == HttpStatusCode.OK, edit.Text);
        Assert.Equal("Soundbar 200 Pro", (await api.Product(other)).Body.GetProperty("name").GetString());

        // contains: case-insensitive for ASCII, brackets and percent are literal
        Assert.Equal(["TV-55-OLED"], await Skus(api, $"{List}?f=name:contains:oled"));
        Assert.Equal(["TV-55-OLED"], await Skus(api, $"{List}?f=name:contains:{Uri.EscapeDataString("[promo]")}"));
        Assert.Equal(["TV-55-OLED"], await Skus(api, $"{List}?f=name:contains:{Uri.EscapeDataString("50%")}"));
        Assert.Empty(await Skus(api, $"{List}?f=name:contains:{Uri.EscapeDataString("5[05]")}"));
        Assert.Equal(["SB-200"], await Skus(api, $"{List}?f=name:contains:{Uri.EscapeDataString("200 PRO")}&sort=sku"));

        // list views
        Assert.Equal(["SB-200"], await Skus(api, $"{List}?view=DraftProducts"));
        Assert.Equal(["TV-55-OLED"], await Skus(api, $"{List}?view=ActiveProducts"));

        // delete: gone from reads and lists
        Assert.Equal(HttpStatusCode.NoContent, (await api.Delete("Product", other, CommandsApi.Admin)).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await api.Product(other)).Status);
        Assert.Equal(["TV-55-OLED"], await Skus(api, List + "?sort=sku"));
    }

    private static async Task<List<string>> Skus(CommandsApi api, string path)
    {
        var r = await api.Get(path, CommandsApi.Manager);
        Assert.True(r.Status == HttpStatusCode.OK, $"{(int)r.Status} {r.Text}");
        return [.. r.Body.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("sku").GetString()!)];
    }
}
