using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dapper;
using Karu.Data.Approvals;
using Karu.Data.Platform;
using static Karu.Runtime.Tests.ApprovalPendingApiFixture;

namespace Karu.Runtime.Tests;

/// <summary>GET /api/approvals/record/{feature}/{entity}/{id} (approvals \"Record approvals API\", design D4) on the
/// fixture's ReviewBrand approval (one Manager step, rule any). Shared by the SQLite and PostgreSQL test classes.</summary>
internal static class ApprovalRecordApiCases
{
    private static readonly DateTime At = new(2026, 1, 2, 3, 4, 5, 123, DateTimeKind.Utc);
    private static readonly string[] RequestKeys = ["requestId", "definition", "status", "requestedAt", "completedAt", "requestedBy", "modelCommit", "steps"];
    private static readonly string[] StepKeys = ["stepNo", "stepName", "status", "rule", "activatedAt", "completedAt", "assignments"];
    private static readonly string[] AssignmentKeys = ["assignmentId", "approver", "status", "comment", "decidedAt", "canDecide"];
    private static readonly string[] Tables = ["karu_user", "karu_entity_type", "karu_approval_definition", "karu_approval_request",
        "karu_approval_step", "karu_approval_assignment", "karu_approval_audit", "catalogue_brand", "catalogue_category"];

    private static JsonElement[] Items(JsonElement body) => body.GetProperty("items").EnumerateArray().ToArray();
    private static JsonElement[] Steps(JsonElement request) => request.GetProperty("steps").EnumerateArray().ToArray();
    private static JsonElement[] Assignments(JsonElement step) => step.GetProperty("assignments").EnumerateArray().ToArray();
    private static void Keys(JsonElement value, params string[] keys) =>
        Assert.Equal(keys.Order(StringComparer.Ordinal), value.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
    private static JsonElement ByApprover(JsonElement step, string approver) =>
        Assert.Single(Assignments(step), a => a.GetProperty("approver").GetString() == approver);

    public static async Task<JsonElement> Record(HttpClient client, string entity, long id)
    {
        using var response = await client.GetAsync($"/api/approvals/record/catalogue/{entity}/{id}");
        Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Keys(body, "items");
        foreach (var request in Items(body))
        {
            Keys(request, RequestKeys);
            foreach (var step in Steps(request))
            {
                Keys(step, StepKeys);
                foreach (var assignment in Assignments(step)) Keys(assignment, AssignmentKeys);
            }
        }
        return body;
    }

    private static async Task<(HttpStatusCode Status, string Body)> Get(HttpClient client, string path)
    {
        using var response = await client.GetAsync(path);
        return (response.StatusCode, await response.Content.ReadAsStringAsync());
    }

    private static async Task Error(HttpClient client, string path, HttpStatusCode status, string code, string? field, string message)
    {
        var (actual, text) = await Get(client, path);
        Assert.True(actual == status, $"{path}: {actual} {text}");
        var body = JsonDocument.Parse(text).RootElement;
        Keys(body, "errors"); var error = Assert.Single(body.GetProperty("errors").EnumerateArray());
        Keys(error, "field", "code", "message"); Assert.Equal(field, error.GetProperty("field").GetString());
        Assert.Equal(code, error.GetProperty("code").GetString()); Assert.Equal(message, error.GetProperty("message").GetString());
    }

    private static async Task Decide(HttpClient client, long assignment, string decision, string comment)
    {
        using var response = await client.PostAsJsonAsync($"/api/approvals/{assignment}/decision", new { decision, comment });
        Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
    }

    private static async Task Command(HttpClient client, string command, long id)
    {
        using var response = await client.PostAsJsonAsync($"/api/command/catalogue/{command}/{id}", new { });
        Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
    }

    private static async Task<long> CreateCategory(HttpClient client, string name)
    {
        using var response = await client.PostAsJsonAsync("/api/data/catalogue/Category", new { name });
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
    }

    private static Dictionary<string, long> Counts(ApprovalPendingApiFixture h)
    {
        using var c = h.Storage.Provider.Connections.Open();
        return Tables.ToDictionary(t => t, t => c.ExecuteScalar<long>($"SELECT count(*) FROM {t}"));
    }

    /// <summary>A Pending three-step run written directly: step 1 Active with manager.dev's assignment, step 2 Skipped and
    /// step 3 still Waiting, both without assignments.</summary>
    private static (long Record, long Request, long Assignment) ThreeSteps(ApprovalPendingApiFixture h, string name)
    {
        var provider = h.Storage.Provider;
        using var c = provider.Connections.Open(); using var t = provider.BeginWriteTransaction(c, ApprovalRuntimeContext.GateTimeout);
        var record = c.ExecuteScalar<long>("INSERT INTO catalogue_brand(name,status) VALUES(@name,'Draft') RETURNING id", new { name }, t);
        var repo = new ApprovalRepository(provider);
        var def = repo.FindDefinition(c, t, "Catalogue.ReviewBrand")!;
        var actor = new PlatformUserStore(provider).Find("dev:manager.dev", c, t)!;
        var request = repo.CreateRequest(c, t, new(def.Id, record, "Pending", RuntimeFactory.Commit, actor.Id, At, "status", "Draft"),
            [new(1, "Review", "any", "Role", "Manager"), new(2, "Optional", "any", "Role", "Manager"), new(3, "Final", "all", "Role", "Manager")]);
        var steps = repo.Steps(c, t, request);
        Assert.True(repo.TransitionStep(c, t, steps[0].Id, "Waiting", "Active", At));
        Assert.True(repo.TransitionStep(c, t, steps[1].Id, "Waiting", "Skipped", At));
        var assignment = repo.AddAssignment(c, t, steps[0].Id, actor.Id); t.Commit();
        return (record, request, assignment);
    }

    /// <summary>"Two runs on one product" and "Own pending assignment": a Rejected run, then a Pending run with
    /// assignments for both Managers; only the caller's own Pending assignment has canDecide.</summary>
    public static async Task TwoRuns(bool postgres)
    {
        using var h = new ApprovalPendingApiFixture(postgres); await using var app = h.Build(); await app.StartAsync();
        using var manager = h.Client(app); using var admin = h.Client(app);
        await SignIn(manager); await SignIn(admin, "admin.dev");
        var brand = await Create(manager, "two runs");
        var first = Items(await Record(manager, "Brand", brand)).Single();
        var mine = ByApprover(Steps(first).Single(), "manager.dev").GetProperty("assignmentId").GetInt64();
        await Decide(manager, mine, "Rejected", "Not ready");
        await Command(manager, "ExitBrand", brand); await Command(manager, "ReenterBrand", brand);

        foreach (var (client, self, other) in new[] { (manager, "manager.dev", "admin.dev"), (admin, "admin.dev", "manager.dev") })
        {
            var items = Items(await Record(client, "Brand", brand));
            Assert.Equal(2, items.Length);
            var (pending, rejected) = (items[0], items[1]);
            Assert.True(pending.GetProperty("requestId").GetInt64() > rejected.GetProperty("requestId").GetInt64());
            Assert.Equal(("Pending", "Rejected"), (pending.GetProperty("status").GetString(), rejected.GetProperty("status").GetString()));
            foreach (var request in items)
            {
                Assert.Equal("Catalogue.ReviewBrand", request.GetProperty("definition").GetString());
                Assert.Equal("manager.dev", request.GetProperty("requestedBy").GetString());
                Assert.Equal(RuntimeFactory.Commit, request.GetProperty("modelCommit").GetString());
                Assert.Equal(DateTimeKind.Utc, request.GetProperty("requestedAt").GetDateTime().Kind);
            }
            Assert.True(pending.GetProperty("requestedAt").GetDateTime() >= rejected.GetProperty("requestedAt").GetDateTime());
            Assert.Equal(JsonValueKind.Null, pending.GetProperty("completedAt").ValueKind);
            Assert.Equal(DateTimeKind.Utc, rejected.GetProperty("completedAt").GetDateTime().Kind);

            var step = Steps(pending).Single();
            Assert.Equal((1, "Review", "Active", "any"), (step.GetProperty("stepNo").GetInt32(), step.GetProperty("stepName").GetString(),
                step.GetProperty("status").GetString(), step.GetProperty("rule").GetString()));
            Assert.Equal(JsonValueKind.Null, step.GetProperty("completedAt").ValueKind);
            Assert.Equal(["admin.dev", "manager.dev"], Assignments(step).Select(a => a.GetProperty("approver").GetString()).Order(StringComparer.Ordinal));
            var ids = Assignments(step).Select(a => a.GetProperty("assignmentId").GetInt64()).ToArray();
            Assert.Equal(ids.Order(), ids); // assignments by id
            foreach (var assignment in Assignments(step))
            {
                Assert.Equal("Pending", assignment.GetProperty("status").GetString());
                Assert.Equal(JsonValueKind.Null, assignment.GetProperty("comment").ValueKind);
                Assert.Equal(JsonValueKind.Null, assignment.GetProperty("decidedAt").ValueKind);
            }
            Assert.True(ByApprover(step, self).GetProperty("canDecide").GetBoolean());
            Assert.False(ByApprover(step, other).GetProperty("canDecide").GetBoolean());

            var old = Steps(rejected).Single();
            var decided = ByApprover(old, "manager.dev");
            Assert.Equal(("Rejected", "Not ready"), (decided.GetProperty("status").GetString(), decided.GetProperty("comment").GetString()));
            Assert.Equal(DateTimeKind.Utc, decided.GetProperty("decidedAt").GetDateTime().Kind);
            Assert.All(Assignments(old), a => Assert.False(a.GetProperty("canDecide").GetBoolean()));
            Assert.NotEqual("Pending", ByApprover(old, "admin.dev").GetProperty("status").GetString());
        }
    }

    /// <summary>"Record without approvals", a Skipped and a Waiting step with <c>assignments: []</c>, and a run whose
    /// definition was removed from the model, still listed by its registry name.</summary>
    public static async Task EmptyStepsAndRemovedDefinition(bool postgres)
    {
        using var h = new ApprovalPendingApiFixture(postgres); long brand, category, multi;
        await using (var app = h.Build())
        {
            await app.StartAsync(); using var manager = h.Client(app); await SignIn(manager);
            category = await CreateCategory(manager, "no approvals here");
            Assert.Empty(Items(await Record(manager, "Category", category)));
            brand = await Create(manager, "removed later");
            multi = ThreeSteps(h, "three steps").Record;
            var steps = Steps(Items(await Record(manager, "Brand", multi)).Single());
            Assert.Equal([1, 2, 3], steps.Select(s => s.GetProperty("stepNo").GetInt32()));
            Assert.Equal(["Active", "Skipped", "Waiting"], steps.Select(s => s.GetProperty("status").GetString()));
            Assert.Single(Assignments(steps[0]));
            foreach (var empty in steps[1..])
            {
                Assert.Equal(JsonValueKind.Array, empty.GetProperty("assignments").ValueKind);
                Assert.Empty(Assignments(empty));
            }
            Assert.Equal(DateTimeKind.Utc, steps[1].GetProperty("completedAt").GetDateTime().Kind); // Skipped settles the step
            Assert.Equal(JsonValueKind.Null, steps[2].GetProperty("completedAt").ValueKind);
            Assert.Equal(JsonValueKind.Null, steps[2].GetProperty("activatedAt").ValueKind);
            Assert.Equal("all", steps[2].GetProperty("rule").GetString());
        }
        h.RemoveDefinitions();
        await using (var app = h.Build("different-commit"))
        {
            await app.StartAsync(); using var manager = h.Client(app); await SignIn(manager);
            var request = Items(await Record(manager, "Brand", brand)).Single();
            Assert.Equal(("Catalogue.ReviewBrand", RuntimeFactory.Commit), (request.GetProperty("definition").GetString(), request.GetProperty("modelCommit").GetString()));
            var assignment = Assignments(Steps(request).Single()).Single();
            // A model-commit mismatch does not clear canDecide: the pending list shows the item too (design D4).
            Assert.True(assignment.GetProperty("canDecide").GetBoolean());
            Assert.Contains(Items(await List(manager)), i => i.GetProperty("assignmentId").GetInt64() == assignment.GetProperty("assignmentId").GetInt64());
            Assert.Empty(Items(await Record(manager, "Category", category)));
        }
    }

    /// <summary>"Role revoked": the assignment stays listed as Pending with canDecide false.</summary>
    public static async Task RoleRevoked(bool postgres)
    {
        using var h = new ApprovalPendingApiFixture(postgres); long brand;
        await using (var app = h.Build())
        {
            await app.StartAsync(); using var manager = h.Client(app); await SignIn(manager);
            brand = await Create(manager, "revoked");
            Assert.True(Assignments(Steps(Items(await Record(manager, "Brand", brand)).Single()).Single()).Single().GetProperty("canDecide").GetBoolean());
        }
        h.RevokeManager();
        await using (var app = h.Build())
        {
            await app.StartAsync(); using var manager = h.Client(app); await SignIn(manager); // now Sales only, still reads brands
            var assignment = Assignments(Steps(Items(await Record(manager, "Brand", brand)).Single()).Single()).Single();
            Assert.Equal(("manager.dev", "Pending"), (assignment.GetProperty("approver").GetString(), assignment.GetProperty("status").GetString()));
            Assert.False(assignment.GetProperty("canDecide").GetBoolean());
            Assert.Empty(Items(await List(manager)));
        }
    }

    /// <summary>Design D4 error order and the no-write rule: unknown entity 404, 401, 403 read, 400 unknownParameter,
    /// then the record 404, each shaped as GET /api/data answers.</summary>
    public static async Task Errors(bool postgres)
    {
        using var h = new ApprovalPendingApiFixture(postgres); long brand, deleted;
        await using (var app = h.Build())
        {
            await app.StartAsync();
            using var manager = h.Client(app); using var warehouse = h.Client(app); using var anonymous = h.Client(app);
            await SignIn(manager); await SignIn(warehouse, "warehouse.dev");
            brand = await Create(manager, "visible"); deleted = await Create(manager, "deleted");
            using (var delete = await manager.DeleteAsync($"/api/data/catalogue/Brand/{deleted}")) Assert.True(delete.IsSuccessStatusCode);
            var before = Counts(h);

            // "No read permission": the data API's 403 body, also ahead of an unknown parameter.
            var data = await Get(warehouse, "/api/data/catalogue/Brand/1");
            Assert.Equal(HttpStatusCode.Forbidden, data.Status);
            foreach (var query in new[] { "", "?x=1" })
            {
                var approvals = await Get(warehouse, "/api/approvals/record/catalogue/Brand/1" + query);
                Assert.Equal((HttpStatusCode.Forbidden, data.Body), approvals);
            }
            // "Deleted record" and invalid ids: the data API's record-not-found body.
            foreach (var id in new[] { deleted.ToString(), "999999", "0", "-1", "abc", "1.5" })
            {
                var expected = await Get(manager, $"/api/data/catalogue/Brand/{id}");
                Assert.Equal(HttpStatusCode.NotFound, expected.Status);
                Assert.Equal(expected, await Get(manager, $"/api/approvals/record/catalogue/Brand/{id}"));
            }
            // Unknown feature or entity: the data API's 404, before anything else.
            foreach (var path in new[] { "catalogue/Nope", "nope/Brand", "catalogue/brand" })
            {
                var expected = await Get(manager, $"/api/data/{path}/{brand}");
                Assert.Equal(HttpStatusCode.NotFound, expected.Status);
                Assert.Equal(expected, await Get(manager, $"/api/approvals/record/{path}/{brand}"));
                Assert.Equal(expected, await Get(warehouse, $"/api/approvals/record/{path}/{brand}?x=1"));
            }
            foreach (var key in new[] { "x", "page", "size" })
                await Error(manager, $"/api/approvals/record/catalogue/Brand/{brand}?{key}=1", HttpStatusCode.BadRequest,
                    "unknownParameter", key, $"Unknown approval query parameter '{key}'.");
            await Error(manager, $"/api/approvals/record/catalogue/Brand/{deleted}?x=1", HttpStatusCode.BadRequest,
                "unknownParameter", "x", "Unknown approval query parameter 'x'.");
            // With access checks on, the access gate answers 401 first.
            using var stranger = h.Client(app);
            await Error(stranger, $"/api/approvals/record/catalogue/Brand/{brand}?x=1", HttpStatusCode.Unauthorized,
                "unauthenticated", null, "Sign in to use this application.");
            Assert.Single(Items(await Record(manager, "Brand", brand)));
            Assert.Equal(before, Counts(h));
        }

        // "Not signed in" with access checks off: the endpoint itself answers 401, after the unknown-entity 404 only.
        h.NoRoles();
        await using (var app = h.Build("no-roles-commit"))
        {
            await app.StartAsync(); using var anonymous = h.Client(app); using var unsigned = h.Client(app, false);
            unsigned.DefaultRequestHeaders.Add("Cookie", "karu_dev_user=manager.dev");
            var before = Counts(h);
            foreach (var client in new[] { anonymous, unsigned })
            {
                foreach (var path in new[] { $"Brand/{brand}", $"Brand/{brand}?x=1", "Brand/abc", $"Brand/{deleted}" })
                    await Error(client, $"/api/approvals/record/catalogue/{path}", HttpStatusCode.Unauthorized,
                        "unauthenticated", null, "Sign in to use this application.");
                var expected = await Get(client, $"/api/data/catalogue/Nope/{brand}");
                Assert.Equal(HttpStatusCode.NotFound, expected.Status);
                Assert.Equal(expected, await Get(client, $"/api/approvals/record/catalogue/Nope/{brand}"));
            }
            Assert.Equal(before, Counts(h));
        }
    }

    /// <summary>Design D4 parity: for one state with several users, runs and steps, the assignments with canDecide on
    /// each record are exactly that user's pending-list items for the record.</summary>
    public static async Task Parity(bool postgres)
    {
        using var h = new ApprovalPendingApiFixture(postgres); await using var app = h.Build(); await app.StartAsync();
        var users = new[] { "manager.dev", "admin.dev", "sales.dev" };
        var clients = users.ToDictionary(u => u, _ => h.Client(app));
        try
        {
            await SignIn(clients["manager.dev"]); await SignIn(clients["admin.dev"], "admin.dev"); await SignIn(clients["sales.dev"], "sales.dev");
            var manager = clients["manager.dev"];
            var shared = await Create(manager, "shared");
            var rejected = await Create(manager, "rejected");
            var mine = ByApprover(Steps(Items(await Record(manager, "Brand", rejected)).Single()).Single(), "manager.dev");
            await Decide(manager, mine.GetProperty("assignmentId").GetInt64(), "Rejected", "No");
            var rerun = await Create(manager, "rerun");
            var adminFirst = ByApprover(Steps(Items(await Record(manager, "Brand", rerun)).Single()).Single(), "admin.dev");
            await Decide(clients["admin.dev"], adminFirst.GetProperty("assignmentId").GetInt64(), "Rejected", "Again");
            await Command(manager, "ExitBrand", rerun); await Command(manager, "ReenterBrand", rerun);
            var multi = ThreeSteps(h, "multi").Record;
            var resolver = h.History("resolver for admin", owner: "admin.dev").Record;
            var stale = h.History("inactive step", owner: "manager.dev");
            using (var c = h.Storage.Provider.Connections.Open()) using (var t = c.BeginTransaction())
            {
                Assert.True(new ApprovalRepository(h.Storage.Provider).TransitionStep(c, t, stale.Step, "Active", "Cancelled", At)); t.Commit();
            }
            var records = new[] { shared, rejected, rerun, multi, resolver, stale.Record };

            var decidable = 0;
            foreach (var user in users)
            {
                var pending = Items(await List(clients[user], "?size=100"));
                foreach (var record in records)
                {
                    var listed = pending.Where(i => i.GetProperty("recordId").GetInt64() == record)
                        .Select(i => i.GetProperty("assignmentId").GetInt64()).Order().ToArray();
                    var body = await Record(clients[user], "Brand", record);
                    var flagged = Items(body).SelectMany(Steps).SelectMany(Assignments)
                        .Where(a => a.GetProperty("canDecide").GetBoolean())
                        .Select(a => a.GetProperty("assignmentId").GetInt64()).Order().ToArray();
                    Assert.True(listed.SequenceEqual(flagged), $"{user} on {record}: pending [{string.Join(",", listed)}] vs canDecide [{string.Join(",", flagged)}]");
                    decidable += flagged.Length;
                }
            }
            Assert.Equal(6, decidable); // manager: shared, rerun, multi; admin: shared, rerun, resolver; sales: none
        }
        finally { foreach (var client in clients.Values) client.Dispose(); }
    }
}
