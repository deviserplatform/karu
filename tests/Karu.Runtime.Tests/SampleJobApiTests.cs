using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dapper;
using Karu.Data.Dialect;
using Karu.Data.Jobs;
using Karu.Data.PostgreSql;
using Karu.Data.Sqlite;
using Karu.Runtime.Jobs;
using Karu.Tests;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Karu.Runtime.Tests;

/// <summary>add-jobs-and-escalation group 15.2 on the real sample (a temp copy with its built extension project), on SQLite and
/// PostgreSQL, with a test clock: scheduled-jobs "Sample job" and audit-trail "Job command".</summary>
public sealed class SampleJobApiTests
{
    [Fact] public Task Nightly_premium_refresh_corrects_a_wrong_premium_and_audits_its_commands_on_sqlite() => SampleJobCases.RefreshCorrects(false);
    [PostgresFact] public Task Nightly_premium_refresh_corrects_a_wrong_premium_and_audits_its_commands_on_postgresql() => SampleJobCases.RefreshCorrects(true);
}

/// <summary>A migrated temp copy of samples/backoffice on SQLite or a fresh PostgreSQL schema, run by a runtime on a <see cref="TestClock"/>.
/// Deletes its folder, schema and runtime on dispose.</summary>
internal sealed class SampleJobHost : IDisposable
{
    public const string Escalation = "karu.ApprovalEscalation";
    public const string Nightly = "NightlyPremiumRefresh";
    private readonly PgSchema? _schema;
    public string Model { get; }
    public IDialectProvider Provider { get; }
    public bool Postgres => _schema is not null;
    public TestClock Clock { get; } = new(new DateTime(2026, 11, 13, 9, 0, 0, DateTimeKind.Utc));
    public WebApplication? App { get; private set; }

    public SampleJobHost(bool postgres)
    {
        if (postgres) _schema = new PgSchema();
        Model = TestSupport.CopyBackoffice();
        ExtensionFixture.SourcesBeforeBuild(Model);
        Provider = postgres ? new PostgreSqlProvider(_schema!.ConnectionString) : new SqliteProvider(TestSupport.DatabaseOf(Model));
        Provider.RegisterTypeHandlers();
        if (postgres) TestSupport.MigratePostgres(Model, _schema!.ConnectionString); else TestSupport.Migrate(Model);
    }

    public async Task Start()
    {
        var pg = _schema?.ConnectionString;
        App = RuntimeHost.Build(new RuntimeOptions(Model, DataSource: Postgres ? "postgres" : null),
            TestSupport.Development("--urls", "http://127.0.0.1:0"), b => b.ClearProviders(),
            n => n switch { "KARU_MODEL_COMMIT" => RuntimeFactory.Commit, "KARU_POSTGRES_CONNECTION" => pg, _ => null }, Clock);
        await App.StartAsync();
    }

    public JobHost Jobs => App!.Services.GetRequiredService<JobHost>();
    public JobRunStore Store => App!.Services.GetRequiredService<JobRunStore>();
    public Task<JobRunOutcome> Trigger(string job) => Jobs.TriggerNow(job, TimeSpan.FromSeconds(10));

    public async Task<HttpClient> SignedIn(string user)
    {
        var client = new HttpClient(new HttpClientHandler { UseCookies = true }) { BaseAddress = new(App!.Urls.Single()) };
        await TestSupport.SignIn(client, user);
        return client;
    }

    public long Count(string sql)
    {
        using var c = Provider.Connections.Open();
        return Convert.ToInt64(c.ExecuteScalar(sql));
    }

    public void Execute(string sql)
    {
        using var c = Provider.Connections.Open();
        c.Execute(sql);
    }

    public static async Task<JsonElement> Get(HttpClient client, string url)
    {
        using var response = await client.GetAsync(url);
        Assert.True(response.StatusCode == HttpStatusCode.OK, url + ": " + await response.Content.ReadAsStringAsync());
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    public void Dispose()
    {
        try { App?.StopAsync().GetAwaiter().GetResult(); } finally { App?.DisposeAsync().AsTask().GetAwaiter().GetResult(); }
        (Provider as IDisposable)?.Dispose();
        _schema?.Dispose();
        try { Directory.Delete(Path.GetDirectoryName(Model)!, true); } catch (IOException) { }
    }
}

internal static class SampleJobCases
{
    private const string Audit = "FROM karu_audit_entry e WHERE e.command_name = 'Catalogue.RefreshPremium'";

    public static async Task RefreshCorrects(bool postgres)
    {
        using var h = new SampleJobHost(postgres);
        await h.Start();
        using var manager = await h.SignedIn("manager.dev");
        var refs = await SampleApi.Refs(manager);

        // Active products: A (price 10) and B (1500, premium right); C stays Draft (the job reads Active products only).
        var a = await SampleApi.CreateProduct(manager, refs, "NJ-A", "Lamp A", "10.00", active: true);
        var b = await SampleApi.CreateProduct(manager, refs, "NJ-B", "Lamp B", "1500.00", active: true);
        var c = await SampleApi.CreateProduct(manager, refs, "NJ-C", "Lamp C", "10.00");
        var yes = h.Postgres ? "true" : "1";
        h.Execute($"UPDATE catalogue_product SET premium = {yes} WHERE id IN ({a}, {c})"); // A and C are wrong
        Assert.True((await SampleJobHost.Get(manager, $"/api/data/catalogue/Product/{a}")).GetProperty("premium").GetBoolean());
        Assert.True((await SampleJobHost.Get(manager, $"/api/data/catalogue/Product/{b}")).GetProperty("premium").GetBoolean());
        var entriesBefore = h.Count($"SELECT count(*) {Audit}");
        Assert.Equal(0, entriesBefore);

        var outcome = await h.Trigger(SampleJobHost.Nightly);

        Assert.True(outcome.State == JobRunState.Succeeded, outcome.Summary);
        Assert.True(outcome.Recorded);
        var row = Assert.Single(h.Store.Runs(SampleJobHost.Nightly));
        Assert.Equal(outcome.RunId, row.Id);
        Assert.Equal(JobRunStore.Succeeded, row.Status);
        Assert.Null(row.ErrorSummary);
        Assert.NotNull(row.FinishedAt);

        // The wrong stored value is corrected to IsPremium's result (price >= 1000); the Draft product is not read.
        Assert.False((await SampleJobHost.Get(manager, $"/api/data/catalogue/Product/{a}")).GetProperty("premium").GetBoolean());
        Assert.True((await SampleJobHost.Get(manager, $"/api/data/catalogue/Product/{b}")).GetProperty("premium").GetBoolean());
        Assert.True((await SampleJobHost.Get(manager, $"/api/data/catalogue/Product/{c}")).GetProperty("premium").GetBoolean());

        // "Job command": one entry per Active product, action Command, actor kind System, no user.
        Assert.Equal(2, h.Count($"SELECT count(*) {Audit}"));
        Assert.Equal(2, h.Count($"SELECT count(*) {Audit} AND e.action = 'Command' AND e.actor_kind = 'System' AND e.actor_id IS NULL"));
        Assert.Equal(2, h.Count($"SELECT count(DISTINCT e.record_key) {Audit} AND e.record_key IN ('{a}', '{b}')"));
        Assert.Equal(0, h.Count($"SELECT count(*) {Audit} AND e.record_key = '{c}'"));
    }
}
