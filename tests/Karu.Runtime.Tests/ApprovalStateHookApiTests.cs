using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dapper;
using Karu.Data.Approvals;

namespace Karu.Runtime.Tests;

public sealed class ApprovalStateHookApiTests
{
    private const string Brands = "/api/data/catalogue/Brand";
    [Fact] public Task Sqlite_no_eligible_approvers_refuses_create_and_entry_after_rollback() => NoEligible(false);
    [PostgresFact] public Task Postgres_no_eligible_approvers_refuses_create_and_entry_after_rollback() => NoEligible(true);

    private static async Task NoEligible(bool postgres)
    {
        using var h = new ApprovalHookRuntimeFixture(postgres, role: "Finance");
        await using var app = h.Build(); await app.StartAsync();
        using var client = new HttpClient { BaseAddress = new(app.Urls.Single()) }; await SignIn(client);
        using var created = await client.PostAsJsonAsync(Brands, new { name = "refused" });
        await Error(created, HttpStatusCode.UnprocessableEntity, "approvalUnavailable", "Approval 'Catalogue.ReviewBrand' step 'Review' has too few eligible signed-in approvers.");
        using var c = h.Provider.Connections.Open();
        Assert.Equal(0, c.ExecuteScalar<int>("SELECT count(*) FROM catalogue_brand"));
        var id = c.ExecuteScalar<long>("INSERT INTO catalogue_brand(name,status) VALUES('legacy','Active') RETURNING id");
        using var entry = await client.PostAsJsonAsync($"/api/command/catalogue/ReenterBrand/{id}", new { });
        await Error(entry, HttpStatusCode.UnprocessableEntity, "approvalUnavailable", "Approval 'Catalogue.ReviewBrand' step 'Review' has too few eligible signed-in approvers.");
        Assert.Equal("Active", c.QuerySingle<string>("SELECT status FROM catalogue_brand"));
        Assert.Equal(0, c.ExecuteScalar<int>("SELECT count(*) FROM karu_approval_request"));
        Assert.Equal(0, c.ExecuteScalar<int>("SELECT count(*) FROM karu_approval_audit"));
    }

    [Fact] public Task Sqlite_old_cookie_does_not_create_or_provision_an_initiator() => MissingInitiator(false);
    [PostgresFact] public Task Postgres_old_cookie_does_not_create_or_provision_an_initiator() => MissingInitiator(true);
    private static async Task MissingInitiator(bool postgres)
    {
        using var h = new ApprovalHookRuntimeFixture(postgres); await using var app = h.Build(); await app.StartAsync();
        using var client = new HttpClient(new HttpClientHandler { UseCookies = false }) { BaseAddress = new(app.Urls.Single()) };
        client.DefaultRequestHeaders.Add("Cookie", "karu_dev_user=manager.dev");
        using var response = await client.PostAsJsonAsync(Brands, new { name = "missing actor" });
        await Error(response, HttpStatusCode.UnprocessableEntity, "approvalUnavailable", "Starting an approval requires a signed-in platform user.");
        using var c = h.Provider.Connections.Open();
        Assert.Equal(0, c.ExecuteScalar<int>("SELECT count(*) FROM karu_user"));
        Assert.Equal(0, c.ExecuteScalar<int>("SELECT count(*) FROM catalogue_brand"));
        Assert.Equal(0, c.ExecuteScalar<int>("SELECT count(*) FROM karu_approval_request"));
    }

    [Fact] public Task Sqlite_all_skipped_refusals_preserve_ordinary_input_and_availability_errors() => CompletionRefusals(false);
    [PostgresFact] public Task Postgres_all_skipped_refusals_preserve_ordinary_input_and_availability_errors() => CompletionRefusals(true);
    private static async Task CompletionRefusals(bool postgres)
    {
        foreach (var required in new[] { true, false })
        {
            using var h = new ApprovalHookRuntimeFixture(postgres, skipped: true, required: required, unavailable: !required);
            await using var app = h.Build(); await app.StartAsync(); using var client = new HttpClient { BaseAddress = new(app.Urls.Single()) };
            await SignIn(client); using var response = await client.PostAsJsonAsync(Brands, new { name = "created" });
            Assert.Equal(required ? HttpStatusCode.UnprocessableEntity : HttpStatusCode.Conflict, response.StatusCode);
            var json = await response.Content.ReadFromJsonAsync<JsonElement>(); var error = Assert.Single(json.GetProperty("errors").EnumerateArray());
            Assert.Equal(required ? "required" : "notAvailable", error.GetProperty("code").GetString());
            Assert.Equal(required ? "reason" : null, error.GetProperty("field").GetString());
            using var c = h.Provider.Connections.Open(); Assert.Equal(0, c.ExecuteScalar<int>("SELECT count(*) FROM catalogue_brand"));
            Assert.Equal(0, c.ExecuteScalar<int>("SELECT count(*) FROM karu_approval_request"));
            Assert.Equal(0, c.ExecuteScalar<int>("SELECT count(*) FROM karu_approval_audit"));
        }
    }

    [Fact] public Task Sqlite_all_root_routes_sanitize_storage_and_audit_failures_after_rollback() => StorageFailures(false);
    [PostgresFact] public Task Postgres_all_root_routes_sanitize_storage_and_audit_failures_after_rollback() => StorageFailures(true);
    private static async Task StorageFailures(bool postgres)
    {
        using var h = new ApprovalHookRuntimeFixture(postgres); await using var app = h.Build(); await app.StartAsync();
        using var client = new HttpClient { BaseAddress = new(app.Urls.Single()) }; await SignIn(client);
        using var created = await client.PostAsJsonAsync(Brands, new { name = "valid" }); Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var json = await created.Content.ReadFromJsonAsync<JsonElement>(); var id = json.GetProperty("id").GetInt64();
        Assert.DoesNotContain("CompleteBrand", json.GetProperty("_actions").GetRawText());
        using var c = h.Provider.Connections.Open();
        var request = c.ExecuteScalar<long>("SELECT id FROM karu_approval_request"); var before = c.ExecuteScalar<int>("SELECT count(*) FROM karu_approval_audit");
        foreach (var operation in new[] { "create", "update", "command", "delete" })
        {
            var table = operation == "update" ? "catalogue_brand" : "karu_approval_audit";
            var action = operation == "create" ? "Requested" : "Cancelled";
            var predicate = operation == "update" ? "" : postgres ? $"IF NEW.action <> '{action}' THEN RETURN NEW; END IF; " : $"WHEN NEW.action='{action}' ";
            c.Execute(postgres
                ? $"CREATE FUNCTION fail_hook() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN {predicate}RAISE EXCEPTION 'private SQL connection detail'; END $$; CREATE TRIGGER fail_hook BEFORE {(operation == "update" ? "UPDATE" : "INSERT")} ON {table} FOR EACH ROW EXECUTE FUNCTION fail_hook()"
                : $"CREATE TRIGGER fail_hook BEFORE {(operation == "update" ? "UPDATE" : "INSERT")} ON {table} {predicate}BEGIN SELECT RAISE(ABORT,'private SQL connection detail'); END");
            using var response = operation switch
            {
                "create" => await client.PostAsJsonAsync(Brands, new { name = "refused" }),
                "update" => await client.PutAsJsonAsync($"{Brands}/{id}", new { name = "changed" }),
                "command" => await client.PostAsJsonAsync($"/api/command/catalogue/ExitBrand/{id}", new { }),
                _ => await client.DeleteAsync($"{Brands}/{id}")
            };
            await Error(response, HttpStatusCode.InternalServerError, "approvalFailed", "Approval work failed; nothing was committed.");
            Assert.Equal(1, c.ExecuteScalar<int>("SELECT count(*) FROM catalogue_brand"));
            Assert.Equal("valid", c.QuerySingle<string>("SELECT name FROM catalogue_brand"));
            Assert.Equal("Draft", c.QuerySingle<string>("SELECT status FROM catalogue_brand"));
            Assert.Equal(1, c.ExecuteScalar<int>("SELECT count(*) FROM catalogue_brand WHERE deleted_at IS NULL"));
            Assert.Equal("Pending", c.QuerySingle<string>("SELECT status FROM karu_approval_request WHERE id=@request", new { request }));
            Assert.Equal(before, c.ExecuteScalar<int>("SELECT count(*) FROM karu_approval_audit"));
            c.Execute(postgres ? $"DROP TRIGGER fail_hook ON {table}; DROP FUNCTION fail_hook()" : "DROP TRIGGER fail_hook");
        }
        using var retry = await client.DeleteAsync($"{Brands}/{id}"); Assert.Equal(HttpStatusCode.NoContent, retry.StatusCode);
        Assert.Equal("Cancelled", c.QuerySingle<string>("SELECT status FROM karu_approval_request"));
    }

    [Fact] public Task Sqlite_upgrade_retains_pending_but_allows_old_commit_exit_without_current_definitions() => Upgrade(false);
    [PostgresFact] public Task Postgres_upgrade_retains_pending_but_allows_old_commit_exit_without_current_definitions() => Upgrade(true);
    private static async Task Upgrade(bool postgres)
    {
        using var h = new ApprovalHookRuntimeFixture(postgres); long id;
        await using (var app = h.Build())
        {
            await app.StartAsync(); using var client = new HttpClient { BaseAddress = new(app.Urls.Single()) }; await SignIn(client);
            using var created = await client.PostAsJsonAsync(Brands, new { name = "legacy" }); Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            id = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
        }
        h.RemoveDefinitions(); await using var upgraded = h.Build("new-commit"); await upgraded.StartAsync();
        using var next = new HttpClient { BaseAddress = new(upgraded.Urls.Single()) }; await SignIn(next);
        using var c = h.Provider.Connections.Open();
        Assert.Equal("Pending", c.QuerySingle<string>("SELECT status FROM karu_approval_request"));
        using var update = await next.PutAsJsonAsync($"{Brands}/{id}", new { name = "ordinary" }); Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        Assert.Equal(1, c.ExecuteScalar<int>("SELECT count(*) FROM karu_approval_request"));
        Assert.Equal("Pending", c.QuerySingle<string>("SELECT status FROM karu_approval_request"));
        using var exit = await next.PostAsJsonAsync($"/api/command/catalogue/ExitBrand/{id}", new { }); Assert.Equal(HttpStatusCode.OK, exit.StatusCode);
        Assert.Equal("Cancelled", c.QuerySingle<string>("SELECT status FROM karu_approval_request"));
        var repo = new ApprovalRepository(h.Provider); var audit = new ApprovalAuditWriter(h.Provider);
        using var t = c.BeginTransaction(); var request = Assert.Single(repo.Requests(c, t));
        var fact = Assert.Single(audit.ReadForRequest(c, t, request.Id), a => a.Entry.Action == "Cancelled").Entry;
        Assert.Equal(RuntimeFactory.Commit, fact.RequestModelCommit); Assert.Equal("new-commit", fact.ExecutionModelCommit);
    }

    private static async Task SignIn(HttpClient client)
    {
        using var response = await client.PostAsJsonAsync("/api/session", new { user = "manager.dev" }); Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }
    private static async Task Error(HttpResponseMessage response, HttpStatusCode status, string code, string message)
    {
        var text = await response.Content.ReadAsStringAsync(); Assert.True(status == response.StatusCode, text);
        Assert.Equal($"{{\"errors\":[{{\"field\":null,\"code\":\"{code}\",\"message\":\"{message}\"}}]}}", text);
    }
}
