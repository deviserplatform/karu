using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dapper;
using Karu.Data.Approvals;
using static Karu.Runtime.Tests.ApprovalPendingApiFixture;

namespace Karu.Runtime.Tests;

internal static class ApprovalPendingApiCases
{
    private static readonly DateTime At = new(2026, 1, 2, 3, 4, 5, 123, DateTimeKind.Utc);
    private static JsonElement[] Items(JsonElement page) => page.GetProperty("items").EnumerateArray().ToArray();
    private static void Keys(JsonElement value, params string[] keys) => Assert.Equal(keys.Order(StringComparer.Ordinal), value.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
    private static async Task Error(HttpClient client, string query, HttpStatusCode status, string code, string? field, string message)
    {
        using var response = await client.GetAsync("/api/approvals/pending" + query);
        Assert.Equal(status, response.StatusCode); var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Keys(body, "errors"); var error = Assert.Single(body.GetProperty("errors").EnumerateArray());
        Keys(error, "field", "code", "message"); Assert.Equal(field, error.GetProperty("field").GetString());
        Assert.Equal(code, error.GetProperty("code").GetString()); Assert.Equal(message, error.GetProperty("message").GetString());
    }

    public static async Task Privacy(bool postgres)
    {
        using var h = new ApprovalPendingApiFixture(postgres); await using var app = h.Build(); await app.StartAsync();
        using var manager = h.Client(app); using var admin = h.Client(app);
        await SignIn(manager); var first = await Create(manager, "private business name");
        await SignIn(admin, "admin.dev"); Assert.Empty(Items(await List(admin))); // No retroactive assignment on sign-in.
        var shared = await Create(manager, "shared target");
        var own = await List(manager); var theirs = await List(admin);
        Keys(own, "items", "total", "page", "size"); Assert.Equal(2, own.GetProperty("total").GetInt64());
        Assert.Equal(1, own.GetProperty("page").GetInt32()); Assert.Equal(25, own.GetProperty("size").GetInt32());
        var other = Assert.Single(Items(theirs)); Assert.Equal(shared, other.GetProperty("recordId").GetInt64());
        using var c = h.Storage.Provider.Connections.Open(); using var t = h.Storage.Provider.BeginReadTransaction(c);
        var repo = new ApprovalRepository(h.Storage.Provider); var ids = repo.AssignmentsForUser(c, t, h.UserId(), "Pending").Select(a => a.Id).Order().ToArray();
        Assert.Equal(ids, Items(own).Select(i => i.GetProperty("assignmentId").GetInt64()).Order());
        Assert.DoesNotContain(other.GetProperty("assignmentId").GetInt64(), ids);
        Assert.Equal(new[] { first, shared }, Items(own).Select(i => i.GetProperty("recordId").GetInt64()));
        foreach (var item in Items(own))
        {
            Keys(item, "assignmentId", "requestId", "definition", "entity", "recordId", "recordKey", "stepName", "requestedAt", "modelCommit", "display");
            Assert.Equal(item.GetProperty("recordId").GetInt64() == first ? "private business name" : "shared target", item.GetProperty("display").GetString());
            Assert.Equal("Catalogue.ReviewBrand", item.GetProperty("definition").GetString()); Assert.Equal("Catalogue.Brand", item.GetProperty("entity").GetString());
            Assert.Equal("Review", item.GetProperty("stepName").GetString()); Assert.Equal(RuntimeFactory.Commit, item.GetProperty("modelCommit").GetString());
            Assert.Equal(DateTimeKind.Utc, item.GetProperty("requestedAt").GetDateTime().Kind);
        }
        var record = await manager.GetFromJsonAsync<JsonElement>($"/api/data/catalogue/Brand/{first}");
        Assert.DoesNotContain("CompleteBrand", record.GetProperty("_actions").GetRawText());
        Assert.DoesNotContain("RejectBrand", record.GetProperty("_actions").GetRawText());
    }

    public static async Task Paging(bool postgres)
    {
        using var h = new ApprovalPendingApiFixture(postgres); await using var app = h.Build(); await app.StartAsync();
        using var client = h.Client(app); await SignIn(client);
        var history = Enumerable.Range(0, 30).Select(i => h.History("not returned " + i, requestedAt: i % 2 == 0 ? At.AddSeconds(1) : At)).ToArray();
        // Deliberately interleave request times: ordering must be timestamp then ASSIGNMENT ID, not request/id order alone.
        var expected = history.Where((_, i) => i % 2 != 0).Concat(history.Where((_, i) => i % 2 == 0)).Select(x => x.Assignment).ToArray();
        var first = await List(client); Assert.Equal(30, first.GetProperty("total").GetInt64()); Assert.Equal(25, Items(first).Length);
        Assert.Equal(expected.Take(25), Items(first).Select(i => i.GetProperty("assignmentId").GetInt64()));
        Assert.Equal(At, Items(first)[0].GetProperty("requestedAt").GetDateTime());
        var second = await List(client, "?page=2&size=25"); Assert.Equal(30, second.GetProperty("total").GetInt64());
        Assert.Equal(expected.Skip(25), Items(second).Select(i => i.GetProperty("assignmentId").GetInt64()));
        // Display text is read after paging, for exactly the page's items (design D5); totals and order are unchanged.
        var names = history.Select((x, i) => (x.Assignment, Name: "not returned " + i)).ToDictionary(x => x.Assignment, x => x.Name);
        foreach (var item in Items(first).Concat(Items(second)))
            Assert.Equal(names[item.GetProperty("assignmentId").GetInt64()], item.GetProperty("display").GetString());
        Assert.Equal(expected.Take(7), Items(await List(client, "?size=7")).Select(i => i.GetProperty("assignmentId").GetInt64()));
        var distant = await List(client, "?page=2147483647&size=100"); Assert.Equal(30, distant.GetProperty("total").GetInt64()); Assert.Empty(Items(distant));
        Assert.Equal(100, distant.GetProperty("size").GetInt32()); Assert.Equal(int.MaxValue, distant.GetProperty("page").GetInt32());
        foreach (var query in new[] { "?page=0", "?page=-1", "?page=", "?page=1.2", "?page=abc", "?page=1&page=2", "?page=2147483648", "?page=%201" })
            await Error(client, query, HttpStatusCode.BadRequest, "invalidPaging", "page", "Page must be a positive integer.");
        foreach (var query in new[] { "?size=0", "?size=-1", "?size=101", "?size=", "?size=x", "?size=1&size=2" })
            await Error(client, query, HttpStatusCode.BadRequest, "invalidPaging", "size", "Size must be an integer between 1 and 100.");
        foreach (var key in new[] { "sort", "filter", "PAGE" })
            await Error(client, "?" + key + "=x", HttpStatusCode.BadRequest, "unknownParameter", key, $"Unknown approval query parameter '{key}'.");
        using var c = h.Storage.Provider.Connections.Open(); Assert.Equal(30, c.ExecuteScalar<int>("SELECT count(*) FROM karu_approval_request"));
        Assert.Equal(0, c.ExecuteScalar<int>("SELECT count(*) FROM karu_approval_audit")); // Listing/paging never fabricates audit or decisions.
    }

    public static async Task StatusAndLiveness(bool postgres)
    {
        using var h = new ApprovalPendingApiFixture(postgres); await using var app = h.Build(); await app.StartAsync();
        using var client = h.Client(app); using var finance = h.Client(app); await SignIn(client); await SignIn(finance, "finance.dev");
        var valid = h.History("visible", requestedAt: At); var missing = h.History("missing"); var deleted = h.History("deleted");
        var inactive = h.History("inactive"); var terminal = h.History("terminal"); var decided = h.History("decided");
        h.History("case-sensitive role", "Role", "manager"); h.History("unreadable", owner: "finance.dev");
        using (var c = h.Storage.Provider.Connections.Open()) using (var t = c.BeginTransaction())
        {
            c.Execute("DELETE FROM catalogue_brand WHERE id=@id", new { id = missing.Record }, t);
            c.Execute("UPDATE catalogue_brand SET deleted_at=@at WHERE id=@id", new { id = deleted.Record, at = h.Storage.Provider.PlatformSql.Timestamp(At) }, t);
            var repo = new ApprovalRepository(h.Storage.Provider);
            Assert.True(repo.TransitionStep(c, t, inactive.Step, "Active", "Cancelled", At));
            Assert.True(repo.TransitionRequest(c, t, terminal.Request, "Pending", "Rejected", At));
            Assert.True(repo.DecideAssignment(c, t, decided.Assignment, "Approved", "private decided comment", At)); t.Commit();
        }
        var page = await List(client, "?size=1"); Assert.Equal(1, page.GetProperty("total").GetInt64());
        Assert.Equal(valid.Assignment, Assert.Single(Items(page)).GetProperty("assignmentId").GetInt64());
        Assert.Empty(Items(await List(client, "?page=2&size=1"))); Assert.Empty(Items(await List(finance)));
        using var check = h.Storage.Provider.Connections.Open(); Assert.Equal(8, check.ExecuteScalar<int>("SELECT count(*) FROM karu_approval_request"));
    }

    public static async Task CurrentRolesAndReadPermission(bool postgres)
    {
        using var h = new ApprovalPendingApiFixture(postgres); long resolver;
        await using (var app = h.Build())
        {
            await app.StartAsync(); using var client = h.Client(app); await SignIn(client); await Create(client, "Role frozen");
            resolver = h.History("Resolver frozen").Assignment; Assert.Equal(2, (await List(client)).GetProperty("total").GetInt64());
        }
        h.RevokeManager(); h.RemoveDefinitions();
        await using (var app = h.Build("new-commit"))
        {
            await app.StartAsync(); using var client = h.Client(app); await SignIn(client);
            var page = await List(client); Assert.Equal(1, page.GetProperty("total").GetInt64());
            var item = Assert.Single(Items(page)); Assert.Equal(resolver, item.GetProperty("assignmentId").GetInt64());
            Assert.Equal("historical-commit", item.GetProperty("modelCommit").GetString()); // Commit mismatch is not a list filter.
        }
        h.Change("Brand:    { read: [Sales, Manager]", "Brand:    { read: [Finance]");
        await using (var app = h.Build("third-commit"))
        {
            await app.StartAsync(); using var client = h.Client(app); await SignIn(client);
            var page = await List(client); Assert.Equal(0, page.GetProperty("total").GetInt64()); Assert.Empty(Items(page));
        }
    }

    public static async Task HistoricalDefinition(bool postgres)
    {
        foreach (var change in new[] { "removed", "changed", "renamed" })
        {
            using var h = new ApprovalPendingApiFixture(postgres); long assignment;
            await using (var app = h.Build())
            {
                await app.StartAsync(); using var client = h.Client(app); await SignIn(client); await Create(client, change);
                assignment = Assert.Single(Items(await List(client))).GetProperty("assignmentId").GetInt64();
            }
            if (change == "removed") h.RemoveDefinitions();
            else if (change == "changed") h.Change("approvers: { role: Manager }", "approvers: { role: Finance }");
            else h.Change("  ReviewBrand:\n", "  RenamedReview:\n    renamedFrom: ReviewBrand\n");
            await using var next = h.Build("different-commit"); await next.StartAsync(); using var current = h.Client(next); await SignIn(current);
            var page = await List(current); Assert.Equal(1, page.GetProperty("total").GetInt64()); var item = Assert.Single(Items(page));
            Assert.Equal(assignment, item.GetProperty("assignmentId").GetInt64()); Assert.Equal(RuntimeFactory.Commit, item.GetProperty("modelCommit").GetString());
            Assert.Equal(change == "renamed" ? "Catalogue.RenamedReview" : "Catalogue.ReviewBrand", item.GetProperty("definition").GetString());
        }
    }

    public static async Task AuthenticationStorageFailure(bool postgres)
    {
        using var h = new ApprovalPendingApiFixture(postgres); await using var app = h.Build(); await app.StartAsync();
        using var client = h.Client(app); await SignIn(client);
        using var c = h.Storage.Provider.Connections.Open();
        c.Execute("ALTER TABLE karu_user RENAME COLUMN subject TO private_auth_storage_fault");
        try
        {
            await Error(client, "?page=0", HttpStatusCode.InternalServerError, "approvalFailed", null,
                "Approval work failed; nothing was committed.");
        }
        finally { c.Execute("ALTER TABLE karu_user RENAME COLUMN private_auth_storage_fault TO subject"); }
        Assert.Equal(1, c.ExecuteScalar<int>("SELECT count(*) FROM karu_user"));
        Assert.Equal(0, c.ExecuteScalar<int>("SELECT count(*) FROM karu_approval_request"));
        Assert.Empty(Items(await List(client))); // The failed read unwound before a fresh successful read.
    }

    public static async Task UnknownKeyBound(bool postgres)
    {
        using var h = new ApprovalPendingApiFixture(postgres); await using var app = h.Build(); await app.StartAsync();
        using var client = h.Client(app); await SignIn(client);
        var key = new string('q', 1024);
        await Error(client, "?" + key + "=x", HttpStatusCode.BadRequest, "unknownParameter", key,
            $"Unknown approval query parameter '{key}'.");
        using var oversized = await client.GetAsync("/api/approvals/pending?" + new string('q', 10000) + "=x");
        Assert.Equal(HttpStatusCode.RequestUriTooLong, oversized.StatusCode); // Real host rejects oversized input before the route.
    }

    public static async Task Authentication(bool postgres)
    {
        using var h = new ApprovalPendingApiFixture(postgres);
        await using (var app = h.Build())
        {
            await app.StartAsync(); using var anonymous = h.Client(app); using var oldCookie = h.Client(app, false);
            oldCookie.DefaultRequestHeaders.Add("Cookie", "karu_dev_user=manager.dev");
            foreach (var client in new[] { anonymous, oldCookie })
                await Error(client, "?page=0&sort=x", HttpStatusCode.Unauthorized, "unauthenticated", null, "Sign in to use this application.");
            using (var c = h.Storage.Provider.Connections.Open()) Assert.Equal(0, c.ExecuteScalar<int>("SELECT count(*) FROM karu_user"));
            await SignIn(anonymous); h.History("no-role resolver snapshot");
        }
        h.NoRoles();
        await using (var app = h.Build("no-roles-commit"))
        {
            await app.StartAsync(); using var anonymous = h.Client(app); using var unsigned = h.Client(app, false); using var signed = h.Client(app);
            unsigned.DefaultRequestHeaders.Add("Cookie", "karu_dev_user=admin.dev");
            foreach (var client in new[] { anonymous, unsigned })
                await Error(client, "?page=0&sort=x", HttpStatusCode.Unauthorized, "unauthenticated", null, "Sign in to use this application.");
            signed.DefaultRequestHeaders.Add("Cookie", "karu_dev_user=manager.dev"); // Persisted historically, no longer configured.
            await Error(signed, "", HttpStatusCode.Unauthorized, "unauthenticated", null, "Sign in to use this application.");
            using var c = h.Storage.Provider.Connections.Open(); Assert.Equal(1, c.ExecuteScalar<int>("SELECT count(*) FROM karu_user"));
            var metadata = await signed.GetStringAsync("/api/metadata"); Assert.DoesNotContain("CompleteBrand", metadata); Assert.DoesNotContain("RejectBrand", metadata);
        }
    }
}
