using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Karu.Runtime.Tests;

/// <summary>
/// Task 8.2 (runtime part of SampleMigrationTests; the golden check lives in Karu.Data.PostgreSql.Tests): the sample
/// backoffice's own <c>postgres</c> data source (<c>connectionEnv: KARU_POSTGRES_CONNECTION</c>) is migrated with
/// `karu migrate --datasource postgres` on a copy, then the runtime starts on it and serves requests.
/// </summary>
public sealed class SampleMigrationTests
{
    private const string Variable = "KARU_POSTGRES_CONNECTION";

    [PostgresFact]
    public async Task Karu_migrate_datasource_postgres_on_a_copy_of_the_sample_then_the_runtime_starts_on_it()
    {
        var model = TestSupport.CopyBackoffice();
        using var schema = new PgSchema();

        // The CLI reads the data source's connection variable from the process environment.
        using (TestSupport.SetEnv((Variable, schema.ConnectionString), ("KARU_DATASOURCE", null)))
        {
            var o = new StringWriter(); var e = new StringWriter();
            var code = Karu.Cli.Program.Run(["migrate", model, "--datasource", "postgres"], o, e);
            Assert.True(code == 0, e.ToString());
            Assert.Equal("applied 0001_create_catalogue.sql\napplied 0002_add_premium.sql\napplied 0003_add_price_change.sql\napplied 0004_add_customers.sql\napplied 0005_add_tax_number.sql", o.ToString().Trim().ReplaceLineEndings("\n"));
            Assert.False(File.Exists(TestSupport.DatabaseOf(model)));
        }

        var logs = new CapturingLoggerProvider();
        Func<string, string?> env = n => n switch
        {
            "KARU_MODEL_COMMIT" => RuntimeFactory.Commit,
            Variable => schema.ConnectionString,
            _ => null,
        };
        await using var app = RuntimeHost.Build(new RuntimeOptions(model, DataSource: "postgres"),
            TestSupport.Development("--urls", "http://127.0.0.1:0"), b => b.AddProvider(logs), env);
        await app.StartAsync();
        try
        {
            var line = Assert.Single(logs.Messages, l => l.StartsWith("Karu runtime starting"));
            Assert.Contains("data source postgres, dialect postgresql", line);
            Assert.DoesNotContain(logs.Messages, l => l.Contains(schema.ConnectionString) || l.Contains("Password="));

            var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
            using var client = new HttpClient { BaseAddress = new Uri(address) };
            await TestSupport.SignIn(client);

            var brand = await client.PostAsJsonAsync("/api/data/catalogue/Brand", new { name = "Lumina" });
            Assert.Equal(HttpStatusCode.Created, brand.StatusCode);
            Assert.Equal(RuntimeFactory.Commit, brand.Headers.GetValues("X-Karu-Model-Commit").Single());

            var lookup = await client.GetAsync("/api/lookup/catalogue/Brand?q=lum");
            Assert.Equal(HttpStatusCode.OK, lookup.StatusCode);
            using var doc = JsonDocument.Parse(await lookup.Content.ReadAsStringAsync());
            Assert.Equal(1, doc.RootElement.GetProperty("total").GetInt32());
            Assert.Equal("Lumina", doc.RootElement.GetProperty("items")[0].GetProperty("display").GetString());

            // The database migrated 0001 to 0005 serves the customers tables too (add-children-and-value-objects D12).
            using var customers = await client.GetAsync("/api/data/customers/Customer");
            Assert.Equal(HttpStatusCode.OK, customers.StatusCode);
            using var customerDoc = JsonDocument.Parse(await customers.Content.ReadAsStringAsync());
            Assert.Equal(0, customerDoc.RootElement.GetProperty("total").GetInt32());
        }
        finally
        {
            await app.StopAsync();
        }
    }
}
