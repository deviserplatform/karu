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

public sealed class EscalationApiTests
{
    [Fact] public Task Overdue_product_escalates_and_the_escalation_approver_decides_it() => EscalationApiCases.EscalatesAndDecides(false);
    [Fact] public Task Quiet_escalation_runs_leave_no_row() => EscalationApiCases.QuietRuns(false);
    [Fact] public Task Failing_escalation_records_Failed_with_the_step_id_then_succeeds() => EscalationApiCases.FailingThenSucceeding(false);
}

/// <summary>A migrated copy of fixtures/escalation on SQLite or a fresh PostgreSQL schema, built with a <see cref="TestClock"/> (add-jobs-and-escalation
/// group 13). Owns its temp folder, schema and connection variable.</summary>
internal sealed class EscalationApiFixture : IDisposable
{
    public const string Job = "karu.ApprovalEscalation";
    private readonly PgSchema? _schema;
    private readonly string _variable = TestSupport.NewConnectionVariable();
    public string Root { get; }
    public IDialectProvider Provider { get; }
    public bool Postgres => _schema is not null;
    public TestClock Clock { get; } = new(new DateTime(2026, 11, 13, 9, 0, 0, DateTimeKind.Utc));
    public WebApplication? App { get; private set; }

    public EscalationApiFixture(bool postgres)
    {
        if (postgres) _schema = new PgSchema();
        Root = TestSupport.CopyFixture("escalation", root =>
        {
            if (!postgres) return;
            var sources = Path.Combine(root, "infra/datasources.yaml");
            File.WriteAllText(sources, File.ReadAllText(sources).Replace("KARU_POSTGRES_CONNECTION", _variable));
        });
        Provider = postgres ? new PostgreSqlProvider(_schema!.ConnectionString) : new SqliteProvider(TestSupport.DatabaseOf(Root));
        Provider.RegisterTypeHandlers();
        if (postgres) TestSupport.MigratePostgres(Root, _schema!.ConnectionString); else TestSupport.Migrate(Root);
    }

    public async Task<WebApplication> Start()
    {
        App = RuntimeHost.Build(new(Root, DataSource: Postgres ? "postgres" : null), TestSupport.Development("--urls", "http://127.0.0.1:0"),
            b => b.ClearProviders(),
            name => name == _variable ? _schema?.ConnectionString : name == "KARU_MODEL_COMMIT" ? RuntimeFactory.Commit : null, Clock);
        await App.StartAsync();
        return App;
    }

    public JobHost Jobs => App!.Services.GetRequiredService<JobHost>();
    public JobRunStore Store => App!.Services.GetRequiredService<JobRunStore>();
    public IReadOnlyList<JobRun> Rows => Store.Runs(Job);
    public Task<JobRunOutcome> Trigger() => Jobs.TriggerNow(Job, TimeSpan.FromSeconds(10));

    public HttpClient Client() => new(new HttpClientHandler { UseCookies = true }) { BaseAddress = new(App!.Urls.Single()) };

    public async Task<HttpClient> SignedIn(string user)
    {
        var client = Client();
        using var response = await client.PostAsJsonAsync("/api/session", new { user });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return client;
    }

    public static async Task<long> CreateProduct(HttpClient sales, string sku)
    {
        using var response = await sales.PostAsJsonAsync("/api/data/catalogue/Product", new { sku, name = "Lamp " + sku, price = 10 });
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
    }

    public static async Task<JsonElement> Get(HttpClient client, string url)
    {
        using var response = await client.GetAsync(url);
        Assert.True(response.StatusCode == HttpStatusCode.OK, url + ": " + await response.Content.ReadAsStringAsync());
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    public static async Task<JsonElement[]> Pending(HttpClient client) => (await Get(client, "/api/approvals/pending")).GetProperty("items").EnumerateArray().ToArray();
    public static async Task<JsonElement[]> Notifications(HttpClient client) => (await Get(client, "/api/notifications")).GetProperty("items").EnumerateArray().ToArray();

    /// <summary>The assignments of the only step of the only request of the product, as the record approvals API shows them to the caller.</summary>
    public static async Task<JsonElement[]> Assignments(HttpClient client, long product)
    {
        var request = Assert.Single((await Get(client, $"/api/approvals/record/catalogue/Product/{product}")).GetProperty("items").EnumerateArray());
        var step = Assert.Single(request.GetProperty("steps").EnumerateArray());
        return step.GetProperty("assignments").EnumerateArray().ToArray();
    }

    public long Count(string sql)
    {
        using var c = Provider.Connections.Open();
        return Convert.ToInt64(c.ExecuteScalar(sql));
    }

    public string? ProductStatus(long id)
    {
        using var c = Provider.Connections.Open();
        return c.ExecuteScalar<string>("SELECT status FROM catalogue_product WHERE id = @id", new { id });
    }

    /// <summary>Installs or removes a trigger that makes the audit insert of an escalation fail (the escalation transaction rolls back).</summary>
    public void FailEscalationAudit(bool install)
    {
        using var c = Provider.Connections.Open();
        c.Execute(install
            ? Postgres
                ? "CREATE FUNCTION fail_escalation_audit() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN IF NEW.action='Escalated' THEN RAISE EXCEPTION 'escalation audit unavailable'; END IF; RETURN NEW; END $$; " +
                  "CREATE TRIGGER fail_escalation_audit BEFORE INSERT ON karu_approval_audit FOR EACH ROW EXECUTE FUNCTION fail_escalation_audit()"
                : "CREATE TRIGGER fail_escalation_audit BEFORE INSERT ON karu_approval_audit WHEN NEW.action='Escalated' BEGIN SELECT RAISE(ABORT,'escalation audit unavailable'); END"
            : Postgres ? "DROP TRIGGER fail_escalation_audit ON karu_approval_audit; DROP FUNCTION fail_escalation_audit()" : "DROP TRIGGER fail_escalation_audit");
    }

    public void Dispose()
    {
        try { App?.StopAsync().GetAwaiter().GetResult(); } finally { App?.DisposeAsync().AsTask().GetAwaiter().GetResult(); }
        (Provider as IDisposable)?.Dispose();
        _schema?.Dispose();
        try { Directory.Delete(Path.GetDirectoryName(Root)!, true); } catch (IOException) { }
    }
}

internal static class EscalationApiCases
{
    private static readonly TimeSpan Overdue = TimeSpan.FromDays(2) + TimeSpan.FromMinutes(1);

    /// <summary>Everyone signs in first (escalation only adds signed-in users); returns sales, manager, admin clients.</summary>
    private static async Task<(HttpClient Sales, HttpClient Manager, HttpClient Admin)> SignInAll(EscalationApiFixture h) =>
        (await h.SignedIn("sales.dev"), await h.SignedIn("manager.dev"), await h.SignedIn("admin.dev"));

    /// <summary>13.1: overdue by the test clock, TriggerNow escalates; the Admin sees the step pending, canDecide, decides, and has the notification.</summary>
    public static async Task EscalatesAndDecides(bool postgres)
    {
        using var h = new EscalationApiFixture(postgres);
        await h.Start();
        var (sales, manager, admin) = await SignInAll(h);
        using var _s = sales; using var _m = manager; using var _a = admin;
        var product = await EscalationApiFixture.CreateProduct(sales, "ES-1");

        // Before the due time: the Manager waits on it, the Admin sees nothing and cannot decide.
        Assert.Single(await EscalationApiFixture.Pending(manager));
        Assert.Empty(await EscalationApiFixture.Pending(admin));
        Assert.DoesNotContain(true, (await EscalationApiFixture.Assignments(admin, product)).Select(a => a.GetProperty("canDecide").GetBoolean()));

        h.Clock.Advance(Overdue);
        var outcome = await h.Trigger();

        Assert.True(outcome.State == JobRunState.Succeeded, outcome.Summary);
        Assert.True(outcome.Recorded);
        var row = Assert.Single(h.Rows);
        Assert.Equal(outcome.RunId, row.Id);
        Assert.Equal(JobRunStore.Succeeded, row.Status);
        Assert.Null(row.ErrorSummary);
        Assert.Equal(h.Clock.UtcNow, row.StartedAt);
        Assert.Equal(1, h.Count("SELECT COUNT(*) FROM karu_approval_audit WHERE action = 'Escalated'"));

        // The record approvals API: the Admin's escalation assignment is flagged, the Manager's original is not (for the Admin).
        var assignments = await EscalationApiFixture.Assignments(admin, product);
        Assert.Equal(2, assignments.Length);
        Assert.Single(assignments, a => a.GetProperty("canDecide").GetBoolean());
        Assert.All(assignments, a => Assert.Equal("Pending", a.GetProperty("status").GetString()));

        // The pending list.
        var pending = Assert.Single(await EscalationApiFixture.Pending(admin));
        Assert.Equal(product, pending.GetProperty("recordId").GetInt64());
        Assert.Equal("ManagerReview", pending.GetProperty("stepName").GetString());
        Assert.Equal("Catalogue.ProductApproval", pending.GetProperty("definition").GetString());
        Assert.Single(await EscalationApiFixture.Pending(manager)); // the original approver still has it
        Assert.Empty(await EscalationApiFixture.Pending(sales));

        // The in-app notifications: the Admin (approvers: true of an escalated rule) and the requester get theirs, the Manager none new.
        var adminNotes = await EscalationApiFixture.Notifications(admin);
        var overdue = Assert.Single(adminNotes);
        Assert.Equal("Catalogue.ProductOverdue", overdue.GetProperty("definition").GetString());
        Assert.Equal("Product ES-1 (Lamp ES-1) is overdue for approval", overdue.GetProperty("message").GetProperty("text").GetString());
        Assert.Equal("catalogue.notifications.productOverdue", overdue.GetProperty("message").GetProperty("key").GetString());
        var salesNotes = await EscalationApiFixture.Notifications(sales);
        Assert.Single(salesNotes, n => n.GetProperty("message").GetProperty("text").GetString() == "Lamp ES-1 is overdue");
        Assert.DoesNotContain("overdue", string.Join("|", (await EscalationApiFixture.Notifications(manager)).Select(n => n.GetProperty("message").GetProperty("text").GetString())));

        // The Admin decides it.
        using (var decision = await admin.PostAsJsonAsync($"/api/approvals/{pending.GetProperty("assignmentId").GetInt64()}/decision", new { decision = "Approved", comment = "overdue, approved" }))
            Assert.True(decision.StatusCode == HttpStatusCode.OK, await decision.Content.ReadAsStringAsync());
        Assert.Equal("Active", h.ProductStatus(product));
        Assert.Empty(await EscalationApiFixture.Pending(admin));
        Assert.Empty(await EscalationApiFixture.Pending(manager)); // the Manager's assignment was cancelled by the decision
        Assert.Equal(1, h.Count("SELECT COUNT(*) FROM karu_approval_audit WHERE action = 'Escalated'"));

        // The job has nothing left to do: no new row.
        var again = await h.Trigger();
        Assert.Equal(JobRunState.Succeeded, again.State);
        Assert.False(again.Recorded);
        Assert.Single(h.Rows);
    }

    /// <summary>13.2 "Quiet escalation runs": three runs with a step that is not yet due (and then none) leave no karu_job_run row.</summary>
    public static async Task QuietRuns(bool postgres)
    {
        using var h = new EscalationApiFixture(postgres);
        await h.Start();
        var (sales, manager, admin) = await SignInAll(h);
        using var _s = sales; using var _m = manager; using var _a = admin;

        for (var i = 0; i < 3; i++) Assert.False((await h.Trigger()).Recorded); // nothing at all
        await EscalationApiFixture.CreateProduct(sales, "QU-1");
        h.Clock.Advance(TimeSpan.FromDays(1)); // not due yet
        for (var i = 0; i < 3; i++)
        {
            var outcome = await h.Trigger();
            Assert.Equal(JobRunState.Succeeded, outcome.State);
            Assert.False(outcome.Recorded);
            Assert.Equal(0, outcome.RunId);
        }
        Assert.Empty(h.Rows);
        Assert.Equal(0, h.Count("SELECT COUNT(*) FROM karu_job_run"));
        Assert.Empty(await EscalationApiFixture.Pending(admin));
        Assert.Empty(await EscalationApiFixture.Notifications(admin));
    }

    /// <summary>13.2: a failing escalation records Failed naming the step, nothing is half-done, and the next trigger succeeds.</summary>
    public static async Task FailingThenSucceeding(bool postgres)
    {
        using var h = new EscalationApiFixture(postgres);
        await h.Start();
        var (sales, manager, admin) = await SignInAll(h);
        using var _s = sales; using var _m = manager; using var _a = admin;
        var product = await EscalationApiFixture.CreateProduct(sales, "FA-1");
        var step = h.Count("SELECT id FROM karu_approval_step");
        h.Clock.Advance(Overdue);

        h.FailEscalationAudit(true);
        var failed = await h.Trigger();

        Assert.Equal(JobRunState.Failed, failed.State);
        Assert.True(failed.Recorded);
        var failedRow = Assert.Single(h.Rows);
        Assert.Equal(JobRunStore.Failed, failedRow.Status);
        Assert.NotNull(failedRow.FinishedAt);
        Assert.StartsWith($"EscalationFailedException: Escalation failed for 1 step: {step}. First error: ", failedRow.ErrorSummary);
        Assert.Contains("escalation audit unavailable", failedRow.ErrorSummary);
        // The step's transaction rolled back: no assignment, no audit, no notification.
        Assert.Empty(await EscalationApiFixture.Pending(admin));
        Assert.Empty(await EscalationApiFixture.Notifications(admin));
        Assert.Equal(0, h.Count("SELECT COUNT(*) FROM karu_approval_audit WHERE action = 'Escalated'"));
        Assert.Equal(1, h.Count("SELECT COUNT(*) FROM karu_approval_assignment"));

        h.FailEscalationAudit(false);
        var ok = await h.Trigger();

        Assert.True(ok.State == JobRunState.Succeeded, ok.Summary);
        Assert.True(ok.Recorded);
        Assert.Equal([JobRunStore.Failed, JobRunStore.Succeeded], h.Rows.OrderBy(r => r.Id).Select(r => r.Status));
        Assert.Equal(product, Assert.Single(await EscalationApiFixture.Pending(admin)).GetProperty("recordId").GetInt64());
        Assert.Single(await EscalationApiFixture.Notifications(admin));
        Assert.Equal(1, h.Count("SELECT COUNT(*) FROM karu_approval_audit WHERE action = 'Escalated'"));
    }
}
