using System.Data.Common;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dapper;
using Karu.Data.Dialect;
using Karu.Data.Platform;
using Karu.Data.PostgreSql;
using Karu.Data.Sqlite;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Karu.Runtime.Tests;

/// <summary>platform-records "Signed in before the upgrade" over a copy of the sample: a database at platform migration 4 holding a
/// signed-in manager.dev (a karu_user row, no roles), started with migration 5. BREAKING: no assignment until the next sign-in.</summary>
public sealed class SampleStoredRoleApiTests
{
    private const string Data = "/api/data/catalogue";

    /// <summary>The platform scripts up to <paramref name="upTo"/>: what an older runtime had applied.</summary>
    private sealed class Partial(IPlatformMigrationProvider inner, int upTo) : IPlatformMigrationProvider
    {
        public IReadOnlyList<PlatformScript> Scripts => inner.Scripts.Where(script => script.Version <= upTo).ToArray();
        public string CreateJournal => inner.CreateJournal;
        public string ReadJournal => inner.ReadJournal;
        public string InsertJournal => inner.InsertJournal;
        public DbConnection OpenConnection() => inner.OpenConnection();
        public DbTransaction BeginInitialization(DbConnection connection) => inner.BeginInitialization(connection);
    }

    [Fact] public Task Signed_in_before_the_upgrade_on_sqlite() => Run(null);

    [PostgresFact]
    public async Task Signed_in_before_the_upgrade_on_postgresql()
    {
        using var schema = new PgSchema();
        await Run(schema.ConnectionString);
    }

    private static async Task<JsonElement> Json(HttpResponseMessage r, HttpStatusCode expected)
    {
        var text = await r.Content.ReadAsStringAsync();
        Assert.True(r.StatusCode == expected, $"{r.RequestMessage?.Method} {r.RequestMessage?.RequestUri}: {(int)r.StatusCode} {text}");
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    private static async Task Run(string? pg)
    {
        var model = TestSupport.CopyBackoffice();
        ExtensionFixture.SourcesBeforeBuild(model);
        try
        {
            if (pg is null) TestSupport.Migrate(model); else TestSupport.MigratePostgres(model, pg);
            IDialectProvider provider = pg is null ? new SqliteProvider(TestSupport.DatabaseOf(model)) : new PostgreSqlProvider(pg);
            provider.RegisterTypeHandlers();
            // the database as the previous runtime left it: platform migration 4, manager.dev signed in, no stored roles
            new PlatformMigrationRunner(new Partial(provider.PlatformMigrations, 4)).Initialize();
            new PlatformUserStore(provider).Upsert("dev:manager.dev", "manager.dev", null);
            using (var db = provider.Connections.Open())
            {
                Assert.Equal(4, db.QuerySingle<int>("SELECT count(*) FROM karu_platform_migrations"));
                Assert.Equal(1, db.QuerySingle<int>("SELECT count(*) FROM karu_user WHERE subject = 'dev:manager.dev'"));
            }

            await using var app = RuntimeHost.Build(new RuntimeOptions(model, DataSource: pg is null ? null : "postgres"),
                TestSupport.Development("--urls", "http://127.0.0.1:0"), b => b.ClearProviders(),
                n => n switch { "KARU_MODEL_COMMIT" => RuntimeFactory.Commit, "KARU_POSTGRES_CONNECTION" => pg, _ => null });
            await app.StartAsync();
            var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
            using (var db = provider.Connections.Open())
            {
                Assert.Equal([1, 2, 3, 4, 5, 6, 7], db.Query<int>("SELECT version FROM karu_platform_migrations ORDER BY version").ToArray());
                Assert.Equal(0, db.QuerySingle<int>("SELECT count(*) FROM karu_user_role"));
            }

            using var admin = new HttpClient { BaseAddress = new Uri(address) };
            using var stale = new HttpClient { BaseAddress = new Uri(address) };   // the dev cookie of before the upgrade, no sign-in
            using var manager = new HttpClient { BaseAddress = new Uri(address) };
            stale.DefaultRequestHeaders.Add("Cookie", "karu_dev_user=manager.dev");
            await TestSupport.SignIn(admin, "admin.dev"); // somebody holds Manager now, so approvals can be assigned

            var brand = (await Json(await admin.PostAsJsonAsync($"{Data}/Brand", new { name = "Lumina" }), HttpStatusCode.Created)).GetProperty("id").GetInt64();
            var category = (await Json(await admin.PostAsJsonAsync($"{Data}/Category", new { name = "Televisions" }), HttpStatusCode.Created)).GetProperty("id").GetInt64();
            async Task<long> Create(HttpClient c, string sku) => (await Json(await c.PostAsJsonAsync($"{Data}/Product",
                new { sku, name = "Product " + sku, brand, category, price = "100.00", warrantyMonths = 12 }), HttpStatusCode.Created)).GetProperty("id").GetInt64();
            async Task<long[]> PendingOf(HttpClient c) => [.. (await Json(await c.GetAsync("/api/approvals/pending?size=100"), HttpStatusCode.OK))
                .GetProperty("items").EnumerateArray().Select(i => i.GetProperty("recordId").GetInt64())];

            // after the upgrade, before manager.dev signs in again: no assignment (the old cookie keeps ordinary permissions)
            var before = await Create(stale, "UP-1");
            Assert.DoesNotContain(before, await PendingOf(stale));
            Assert.Contains(before, await PendingOf(admin));

            // its next sign-in stores the roles; a new product assigns it and it may decide
            await TestSupport.SignIn(manager, "manager.dev");
            var after = await Create(manager, "UP-2");
            var pending = await PendingOf(manager);
            Assert.Contains(after, pending);
            Assert.DoesNotContain(before, pending); // the existing assignment stays with admin.dev
            await SampleApprovalSupport.Publish(manager, after);
            Assert.Equal("Active", (await Json(await manager.GetAsync($"{Data}/Product/{after}"), HttpStatusCode.OK)).GetProperty("status").GetString());
            using (var db = provider.Connections.Open())
                Assert.Equal(new[] { "Manager", "Sales" }, db.Query<string>("SELECT r.role FROM karu_user_role r JOIN karu_user u ON u.id = r.user_id WHERE u.subject = 'dev:manager.dev' ORDER BY r.role").ToArray());
            await app.StopAsync();
            (provider as IDisposable)?.Dispose();
        }
        finally
        {
            try { Directory.Delete(Path.GetDirectoryName(model)!, true); } catch (IOException) { }
        }
    }
}
