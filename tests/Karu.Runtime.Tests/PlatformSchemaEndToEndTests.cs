using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dapper;
using Karu.Data.Migrations;
using Karu.Data.Platform;
using Karu.Data.PostgreSql;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Karu.Runtime.Tests;

/// <summary>
/// add-platform-schema group 5 (specs "Fresh database" and "Features work end to end"): a model with an approval, audit, a
/// notification, a job and an idempotent command is served on PostgreSQL with <c>platformSchema</c> set. Every feature runs
/// through the runtime API, so a platform statement that stayed unqualified would fail; afterwards <c>pg_class</c> shows no
/// <c>karu_%</c> relation in the connection's schema and all 18 in the platform schema.
/// </summary>
public sealed class PlatformSchemaEndToEndTests : IDisposable
{
    private const string Never = "0 0 0 1 1 ? 2099";
    private readonly PgSchema _schema = new();
    private readonly string _variable = TestSupport.NewConnectionVariable();
    private readonly string _platform;
    private readonly string _root;

    public PlatformSchemaEndToEndTests()
    {
        _platform = _schema.Name + "_karu";
        _root = TestSupport.CopyFixture("jobs", Prepare);
        using var provider = new PostgreSqlProvider(_schema.ConnectionString, _platform);
        var result = new MigrationRunner(provider).Migrate(Path.Combine(_root, "migrations", PostgreSqlProvider.DialectName));
        Assert.True(result.Succeeded, result.Failure?.Message);
    }

    public void Dispose()
    {
        using (var admin = new PostgreSqlProvider(PgSchema.ServerConnectionString))
        using (var c = admin.Connections.Open())
            c.Execute($"DROP SCHEMA IF EXISTS \"{_platform}\" CASCADE");
        _schema.Dispose();
        Directory.Delete(Path.GetDirectoryName(_root)!, true);
    }

    /// <summary>The jobs fixture (a job over the active products) plus an approval, a notification, an idempotent command and a second user.</summary>
    private void Prepare(string root)
    {
        ExtensionFixture.SourcesBeforeBuild(root);
        Edit(root, "app.yaml", "roles: [Manager]", "roles: [Manager, Approver]");
        Edit(root, "infra/identity.yaml", "users: [{ name: manager.dev, roles: [Manager] }]",
            "users: [{ name: manager.dev, roles: [Manager] }, { name: approver.dev, roles: [Approver] }]");
        Edit(root, "infra/jobs.yaml", "'* * * * * ?'", $"'{Never}'");
        File.AppendAllText(Path.Combine(root, "infra", "datasources.yaml"),
            $"postgres: {{ dialect: postgresql, connectionEnv: {_variable}, platformSchema: {_platform} }}\n");
        var feature = "features/catalogue/catalogue.app.yaml";
        Edit(root, feature, "default: Active", "default: Draft");
        Edit(root, feature, "commands:\n", """
            stateMachines:
              Product.status: { Draft: [Active] }
            commands:
              Publish: { on: Product, transition: { from: Draft, to: Active } }
              Reject: { on: Product, sets: { name: $input.reason }, input: { reason: { type: string, required: true, max: 200 } } }
              Reprice:
                on: Product
                idempotent: requestKey
                sets: { price: $input.price }
                input:
                  requestKey: { type: string, required: true, max: 64 }
                  price: { type: decimal, required: true, min: 0, precision: 12, scale: 2 }

            """.Replace("\r\n", "\n"));
        Edit(root, feature, "Product:        { read: [Manager], create: [Manager], update: [Manager] }",
            "Product:        { read: [Manager, Approver], create: [Manager], update: [Manager] }\n  Publish: [System]\n  Reject: [System]\n  Reprice: [Manager]");
        File.AppendAllText(Path.Combine(root, feature), """

            approvals:
              ProductApproval:
                on: Product
                trigger: { enters: Draft }
                steps:
                  - name: Review
                    approvers: { role: Approver }
                    rule: any
                onApproved: Publish
                onRejected: { command: Reject, input: { reason: $comment } }
            notifications:
              ProductAwaitsApproval:
                trigger: { approval: ProductApproval, event: requested }
                to: { approvers: true }
                message: { key: catalogue.notifications.productAwaitsApproval, text: 'Product {sku} awaits your approval' }
            """.Replace("\r\n", "\n"));
    }

    private static void Edit(string root, string relative, string from, string to)
    {
        var file = Path.Combine(root, relative);
        var text = File.ReadAllText(file);
        Assert.Contains(from, text);
        File.WriteAllText(file, text.Replace(from, to, StringComparison.Ordinal));
    }

    private WebApplication Build() => RuntimeHost.Build(new(_root, DataSource: "postgres"),
        TestSupport.Development("--urls", "http://127.0.0.1:0"), b => b.ClearProviders(),
        name => name == _variable ? _schema.ConnectionString : name == "KARU_MODEL_COMMIT" ? RuntimeFactory.Commit : null);

    private static HttpClient Client(WebApplication app) => new(new HttpClientHandler { UseCookies = true }) { BaseAddress = new(app.Urls.Single()) };

    private T Scalar<T>(string sql)
    {
        using var provider = new PostgreSqlProvider(PgSchema.ServerConnectionString);
        using var c = provider.Connections.Open();
        return c.QuerySingle<T>(sql);
    }

    private long Relations(string schema) => Scalar<long>(
        $"SELECT count(*) FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace WHERE n.nspname = '{schema}' AND c.relkind IN ('r','p') AND c.relname LIKE 'karu\\_%'");

    private static async Task<JsonElement> Json(HttpResponseMessage response, HttpStatusCode expected = HttpStatusCode.OK)
    {
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == expected, $"{(int)response.StatusCode}: {text}");
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    [PostgresFact]
    public async Task Features_work_end_to_end_and_every_platform_relation_lives_in_the_platform_schema()
    {
        await using var app = Build();
        await app.StartAsync();
        try
        {
            using var approver = await TestSupport.SignIn(Client(app), "approver.dev");
            using var manager = await TestSupport.SignIn(Client(app), "manager.dev");

            // Create: audit entry, approval request, notification for the approver.
            var created = await Json(await manager.PostAsJsonAsync("/api/data/catalogue/Product", new { sku = "PS-1", name = "Lamp", price = 10 }), HttpStatusCode.Created);
            var id = created.GetProperty("id").GetInt64();
            Assert.Equal("Draft", created.GetProperty("status").GetString());
            Assert.True(Scalar<long>($"SELECT count(*) FROM \"{_platform}\".\"karu_audit_entry\" WHERE record_key = '{id}'") > 0);
            var inbox = await Json(await approver.GetAsync("/api/notifications"));
            var note = Assert.Single(inbox.GetProperty("items").EnumerateArray());
            Assert.Equal("Product PS-1 awaits your approval", note.GetProperty("message").GetProperty("text").GetString());

            // Approval: the approver decides, the System command publishes.
            await TestSupport.Decide(approver, id);
            var product = await Json(await manager.GetAsync($"/api/data/catalogue/Product/{id}"));
            Assert.Equal("Active", product.GetProperty("status").GetString());
            Assert.Equal("Completed", Scalar<string>($"SELECT action FROM \"{_platform}\".\"karu_approval_audit\" ORDER BY id DESC LIMIT 1"));

            // Idempotent command: the second request with the same key is a replay and writes nothing.
            var auditBefore = Scalar<long>($"SELECT count(*) FROM \"{_platform}\".\"karu_audit_entry\"");
            var first = await Json(await manager.PostAsJsonAsync($"/api/command/catalogue/Reprice/{id}", new { requestKey = "k-1", price = 12.5 }));
            Assert.Equal(12.5m, decimal.Parse(first.GetProperty("price").GetString()!, System.Globalization.CultureInfo.InvariantCulture));
            var auditAfter = Scalar<long>($"SELECT count(*) FROM \"{_platform}\".\"karu_audit_entry\"");
            Assert.Equal(auditBefore + 1, auditAfter);
            var replay = await Json(await manager.PostAsJsonAsync($"/api/command/catalogue/Reprice/{id}", new { requestKey = "k-1", price = 12.5 }));
            Assert.Equal(12.5m, decimal.Parse(replay.GetProperty("price").GetString()!, System.Globalization.CultureInfo.InvariantCulture));
            Assert.Equal(auditAfter, Scalar<long>($"SELECT count(*) FROM \"{_platform}\".\"karu_audit_entry\""));

            // Job: runs as System on the published product and is recorded in the platform schema.
            var jobs = app.Services.GetRequiredService<Karu.Runtime.Jobs.JobHost>();
            var outcome = await jobs.TriggerNow("Ticker", TimeSpan.FromSeconds(20));
            Assert.True(outcome.State == Karu.Data.Jobs.JobRunState.Succeeded, outcome.Summary);
            Assert.True(Scalar<long>($"SELECT count(*) FROM \"{_platform}\".\"karu_job_run\"") > 0);
            Assert.Equal(1L, Scalar<long>($"SELECT count(*) FROM \"{_schema.Name}\".\"catalogue_product\" WHERE id = {id} AND refreshed_at IS NOT NULL"));
        }
        finally
        {
            await app.StopAsync();
        }

        Assert.Equal(0L, Relations(_schema.Name));
        Assert.Equal(18, PlatformNames.All.Count);
        Assert.Equal(PlatformNames.All.Count, (int)Relations(_platform));
        Assert.Equal(PlatformNames.All.Count, (int)Scalar<long>(
            $"SELECT count(*) FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace WHERE n.nspname = '{_platform}' AND c.relkind IN ('r','p') AND c.relname = ANY(ARRAY[{string.Join(",", PlatformNames.All.Select(n => $"'{n}'"))}])"));
    }
}
