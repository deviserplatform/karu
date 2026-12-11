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

/// <summary>Task 15.1 pins on a string-keyed record (a key with '/' and ','): an approval is cancelled when the record leaves the
/// trigger state (command and delete) and an overdue step escalates and is decided by the escalation approver. Both run over a
/// temp copy of fixtures/record-keys extended with an Admin role, an escalation block and a Manager-run command.</summary>
public sealed class RecordKeyApprovalLifecycleTests
{
    [Fact] public Task Pending_approval_on_a_string_key_is_cancelled_when_the_record_leaves_the_state_or_is_deleted() => RecordKeyApprovalLifecycleCases.CancelsOnStateExit(false);
    [Fact] public Task Overdue_step_on_a_string_key_escalates_and_the_escalation_approver_decides_it() => RecordKeyApprovalLifecycleCases.Escalates(false);
}

public sealed class PostgresRecordKeyApprovalLifecycleTests
{
    [PostgresFact] public Task Pending_approval_on_a_string_key_is_cancelled_when_the_record_leaves_the_state_or_is_deleted() => RecordKeyApprovalLifecycleCases.CancelsOnStateExit(true);
    [PostgresFact] public Task Overdue_step_on_a_string_key_escalates_and_the_escalation_approver_decides_it() => RecordKeyApprovalLifecycleCases.Escalates(true);
}

internal static class RecordKeyApprovalLifecycleCases
{
    private const string Key = "EU/WEST,2";
    private const string Escaped = "EU%2FWEST%2C2";

    private sealed class Host : IDisposable
    {
        private readonly PgSchema? _schema;
        private readonly string _variable = TestSupport.NewConnectionVariable();
        public string Root { get; }
        public IDialectProvider Provider { get; }
        public TestClock Clock { get; } = new(new DateTime(2026, 11, 13, 9, 0, 0, DateTimeKind.Utc));
        public WebApplication? App { get; private set; }

        public Host(bool postgres)
        {
            if (postgres) _schema = new PgSchema();
            Root = TestSupport.CopyFixture("record-keys", root =>
            {
                if (postgres)
                {
                    var sources = Path.Combine(root, "infra/datasources.yaml");
                    File.WriteAllText(sources, File.ReadAllText(sources).Replace("KARU_POSTGRES_CONNECTION", _variable));
                }
                RecordKeyFixture.AddRoles(root);
                var app = Path.Combine(root, "app.yaml");
                File.WriteAllText(app, File.ReadAllText(app).Replace("roles: [Manager]", "roles: [Manager, Admin]"));
                File.WriteAllText(Path.Combine(root, "infra", "identity.yaml"),
                    "devIdentity:\n  users:\n    - { name: manager.dev, roles: [Manager] }\n    - { name: admin.dev, roles: [Admin] }\n");
                var feature = Path.Combine(root, "features", "sales", "sales.app.yaml");
                var text = File.ReadAllText(feature)
                    .Replace("Depot:     { read: [Manager],", "Depot:     { read: [Manager, Admin],")
                    .Replace("        rule: any\n    onApproved: ActivateDepot", "        rule: any\n        escalate: { after: P2D, to: { role: Admin } }\n    onApproved: ActivateDepot")
                    .Replace("  ActivateDepot: [System]", "  ActivateDepot: [System]\n  LeaveDraft: [Manager]");
                Assert.Contains("escalate:", text);
                Assert.Contains("LeaveDraft", text);
                text = text.Replace("\ncommands:\n", "\ncommands:\n  LeaveDraft: { on: Depot, transition: { from: Draft, to: Active } }\n");
                File.WriteAllText(feature, text);
            });
            Provider = postgres ? new PostgreSqlProvider(_schema!.ConnectionString) : new SqliteProvider(TestSupport.DatabaseOf(Root));
            Provider.RegisterTypeHandlers();
            if (postgres) TestSupport.MigratePostgres(Root, _schema!.ConnectionString); else TestSupport.Migrate(Root);
            App = RuntimeHost.Build(new(Root, DataSource: postgres ? "postgres" : null), TestSupport.Development("--urls", "http://127.0.0.1:0"),
                b => b.ClearProviders(),
                name => name == _variable ? _schema?.ConnectionString : name == "KARU_MODEL_COMMIT" ? RuntimeFactory.Commit : null, Clock);
        }

        public async Task<HttpClient> Start(string user)
        {
            if (!App!.Urls.Any()) await App.StartAsync();
            var client = new HttpClient(new HttpClientHandler { UseCookies = true }) { BaseAddress = new(App.Urls.Single()) };
            using var response = await client.PostAsJsonAsync("/api/session", new { user });
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            return client;
        }

        public T Scalar<T>(string sql)
        {
            using var c = Provider.Connections.Open();
            return c.ExecuteScalar<T>(sql)!;
        }

        public void Dispose()
        {
            try { App?.StopAsync().GetAwaiter().GetResult(); } finally { App?.DisposeAsync().AsTask().GetAwaiter().GetResult(); }
            (Provider as IDisposable)?.Dispose();
            _schema?.Dispose();
            try { Directory.Delete(Path.GetDirectoryName(Root)!, true); } catch (IOException) { }
        }
    }

    private static async Task<JsonElement[]> Items(HttpClient client, string path)
    {
        using var response = await client.GetAsync(path);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, path + ": " + text);
        return [.. JsonDocument.Parse(text).RootElement.GetProperty("items").EnumerateArray().Select(i => i.Clone())];
    }

    private static async Task CreateDepot(HttpClient client, string id)
    {
        using var response = await client.PostAsJsonAsync("/api/data/sales/Depot", new { id, name = "Hub" });
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
    }

    public static async Task CancelsOnStateExit(bool postgres)
    {
        using var h = new Host(postgres);
        using var manager = await h.Start("manager.dev");
        await CreateDepot(manager, Key);
        await CreateDepot(manager, "EU/EAST,3");
        Assert.Equal(2, (await Items(manager, "/api/approvals/pending")).Length);

        // The record leaves Draft by a command without a decision: its request is Cancelled, the other record's is not.
        using (var leave = await manager.PostAsJsonAsync($"/api/command/sales/LeaveDraft/{Escaped}", new { }))
            Assert.True(leave.StatusCode == HttpStatusCode.OK, await leave.Content.ReadAsStringAsync());
        var pending = Assert.Single(await Items(manager, "/api/approvals/pending"));
        Assert.Equal("EU/EAST,3", pending.GetProperty("recordKey").GetString());

        var request = Assert.Single(await Items(manager, $"/api/approvals/record/sales/Depot/{Escaped}"));
        Assert.Equal("Cancelled", request.GetProperty("status").GetString());
        var step = Assert.Single(request.GetProperty("steps").EnumerateArray());
        Assert.Equal("Cancelled", step.GetProperty("status").GetString());
        Assert.All(step.GetProperty("assignments").EnumerateArray(), a =>
        {
            Assert.Equal("Cancelled", a.GetProperty("status").GetString());
            Assert.False(a.GetProperty("canDecide").GetBoolean());
        });
        Assert.Equal(1, h.Scalar<long>("SELECT COUNT(*) FROM karu_approval_request WHERE status = 'Cancelled'"));

        // The delete path: removing the other pending record cancels its request too.
        using (var delete = await manager.DeleteAsync("/api/data/sales/Depot/EU%2FEAST%2C3"))
            Assert.True(delete.StatusCode == HttpStatusCode.NoContent, await delete.Content.ReadAsStringAsync());
        Assert.Empty(await Items(manager, "/api/approvals/pending"));
        Assert.Equal(2, h.Scalar<long>("SELECT COUNT(*) FROM karu_approval_request WHERE status = 'Cancelled'"));
        Assert.Equal(0, h.Scalar<long>("SELECT COUNT(*) FROM karu_approval_request WHERE status = 'Pending'"));
    }

    public static async Task Escalates(bool postgres)
    {
        using var h = new Host(postgres);
        using var manager = await h.Start("manager.dev");
        using var admin = await h.Start("admin.dev"); // signed in first: escalation only adds signed-in users
        await CreateDepot(manager, Key);
        Assert.Empty(await Items(admin, "/api/approvals/pending"));

        h.Clock.Advance(TimeSpan.FromDays(2) + TimeSpan.FromMinutes(1));
        var outcome = await h.App!.Services.GetRequiredService<JobHost>().TriggerNow("karu.ApprovalEscalation", TimeSpan.FromSeconds(10));
        Assert.True(outcome.State == JobRunState.Succeeded, outcome.Summary);
        Assert.True(outcome.Recorded);
        Assert.Equal(1, h.Scalar<long>("SELECT COUNT(*) FROM karu_approval_audit WHERE action = 'Escalated'"));

        var pending = Assert.Single(await Items(admin, "/api/approvals/pending"));
        Assert.Equal(JsonValueKind.String, pending.GetProperty("recordId").ValueKind);
        Assert.Equal((Key, Key, "Sales.Depot"), (pending.GetProperty("recordId").GetString(), pending.GetProperty("recordKey").GetString(), pending.GetProperty("entity").GetString()));
        var request = Assert.Single(await Items(admin, $"/api/approvals/record/sales/Depot/{Escaped}"));
        var assignments = Assert.Single(request.GetProperty("steps").EnumerateArray()).GetProperty("assignments").EnumerateArray().ToArray();
        Assert.Equal(2, assignments.Length);
        Assert.Single(assignments, a => a.GetProperty("canDecide").GetBoolean());

        using (var decision = await admin.PostAsJsonAsync($"/api/approvals/{pending.GetProperty("assignmentId").GetInt64()}/decision", new { decision = "Approved", comment = "late" }))
            Assert.True(decision.StatusCode == HttpStatusCode.OK, await decision.Content.ReadAsStringAsync());
        using (var record = await manager.GetAsync($"/api/data/sales/Depot/{Escaped}"))
            Assert.Equal("Active", (await record.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("status").GetString());
        Assert.Empty(await Items(admin, "/api/approvals/pending"));
        Assert.Empty(await Items(manager, "/api/approvals/pending"));
    }
}
