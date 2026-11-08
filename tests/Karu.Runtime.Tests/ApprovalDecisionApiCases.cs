using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Dapper;
using Karu.Data.Approvals;
using static Karu.Runtime.Tests.ApprovalDecisionApiFixture;
using static Karu.Runtime.Tests.ApprovalPendingApiFixture;

namespace Karu.Runtime.Tests;

/// <summary>add-approvals-engine group 14 over the independent approval fixture (never the shared sample). Every case
/// runs on SQLite and, through <see cref="PostgresApprovalDecisionApiTests"/>, on PostgreSQL. Each refusal compares the
/// exact assignment/step/request/business/audit snapshot before and after the response.</summary>
internal static class ApprovalDecisionApiCases
{
    private const string Busy = "Approval work is busy; try again.";

    private static async Task Error(HttpResponseMessage response, HttpStatusCode status, string code, string? field, string message)
    {
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(status == response.StatusCode, $"{(int)response.StatusCode}: {text}");
        var body = JsonDocument.Parse(text).RootElement;
        Assert.Equal(["errors"], body.EnumerateObject().Select(p => p.Name));
        var error = Assert.Single(body.GetProperty("errors").EnumerateArray());
        Assert.Equal(["field", "code", "message"], error.EnumerateObject().Select(p => p.Name));
        Assert.Equal(field, error.GetProperty("field").GetString());
        Assert.Equal(code, error.GetProperty("code").GetString());
        Assert.Equal(message, error.GetProperty("message").GetString());
    }

    private static async Task<JsonElement> Ok(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{(int)response.StatusCode}: {text}");
        var body = JsonDocument.Parse(text).RootElement.Clone();
        Assert.Equal(["assignmentId", "requestId", "status"], body.EnumerateObject().Select(p => p.Name));
        return body;
    }

    private static string[] Actions(ApprovalDecisionApiFixture h, long request) =>
        h.Audit(request).Select(a => a.Entry.Action + (a.Entry.CommandName is { } c ? ":" + c : "")).ToArray();

    // 14.1: approve/reject success, exact comment preservation, the automatic empty default and string request status.
    public static async Task Success(bool postgres)
    {
        using var h = new ApprovalDecisionApiFixture(postgres); await using var app = h.Build(); await app.StartAsync();
        using var client = h.Client(app); await SignIn(client);

        var approved = await Start(client, "approve me");
        const string kept = "  O'Brien\n保留  ";
        var body = await Ok(await Post(client, approved.Assignment, "Approved", kept));
        Assert.Equal(approved.Assignment, body.GetProperty("assignmentId").GetInt64());
        Assert.Equal(approved.Request, body.GetProperty("requestId").GetInt64());
        Assert.Equal("Approved", body.GetProperty("status").GetString());
        var record = await client.GetFromJsonAsync<JsonElement>($"/api/data/catalogue/Brand/{approved.Record}");
        Assert.Equal("Active", record.GetProperty("status").GetString()); Assert.Equal(kept, record.GetProperty("note").GetString());
        var audit = h.Audit(approved.Request);
        Assert.Equal(["Requested", "StepActivated", "Decided", "CommandExecuted:Catalogue.CompleteBrand", "Completed"], Actions(h, approved.Request));
        Assert.Equal(kept, audit.Single(a => a.Entry.Action == "Decided").Entry.Comment);
        Assert.Equal(h.Pending.UserId(), audit.Single(a => a.Entry.Action == "Decided").Entry.ActorId);
        Assert.Equal("System", audit.Single(a => a.Entry.Action == "CommandExecuted").Entry.ActorKind);
        Assert.Equal(h.Pending.UserId(), audit.Single(a => a.Entry.Action == "CommandExecuted").Entry.ActorId);

        var rejected = await Start(client, "reject me");
        body = await Ok(await Post(client, rejected.Assignment, "Rejected", "Not ready"));
        Assert.Equal("Rejected", body.GetProperty("status").GetString());
        record = await client.GetFromJsonAsync<JsonElement>($"/api/data/catalogue/Brand/{rejected.Record}");
        Assert.Equal("Draft", record.GetProperty("status").GetString()); Assert.Equal("Not ready", record.GetProperty("note").GetString());
        Assert.Equal("Not ready", h.Audit(rejected.Request).Single(a => a.Entry.Action == "Decided").Entry.Comment);
        Assert.Equal(["Requested", "StepActivated", "Decided", "CommandExecuted:Catalogue.RejectBrand", "Completed"], Actions(h, rejected.Request));

        var silent = await Start(client, "no comment");
        using (var response = await Raw(client, silent.Assignment.ToString(), """{"decision":"Approved"}"""))
            Assert.Equal("Approved", (await Ok(response)).GetProperty("status").GetString());
        Assert.Equal("", h.Audit(silent.Request).Single(a => a.Entry.Action == "Decided").Entry.Comment);

        // Comment bound is 2000 UTF-16 code units: 1000 surrogate pairs is exactly the maximum.
        var bound = await Start(client, "bounded");
        var longest = string.Concat(Enumerable.Repeat("😀", 1000));
        await Ok(await Post(client, bound.Assignment, "Approved", longest));
        Assert.Equal(longest, h.Audit(bound.Request).Single(a => a.Entry.Action == "Decided").Entry.Comment);
        Assert.Empty((await List(client)).GetProperty("items").EnumerateArray());
    }

    // 14.1: body schema. Each refusal is a pinned error with no writes, and the assignment is still decidable afterwards.
    public static async Task InputValidation(bool postgres)
    {
        using var h = new ApprovalDecisionApiFixture(postgres); await using var app = h.Build(); await app.StartAsync();
        using var client = h.Client(app); await SignIn(client);
        var (record, request, assignment) = await Start(client);
        var before = h.Snapshot(request, record);
        const string malformed = "The request body is not valid JSON.";
        const string decision = "Decision must be 'Approved' or 'Rejected'.";
        const string comment = "Comment must be a string of at most 2000 characters.";
        var cases = new (string Body, HttpStatusCode Status, string Code, string? Field, string Message)[]
        {
            ("", HttpStatusCode.BadRequest, "malformedJson", null, malformed),
            ("{", HttpStatusCode.BadRequest, "malformedJson", null, malformed),
            ("""{"decision":"Approved",}""", HttpStatusCode.BadRequest, "malformedJson", null, malformed),
            ("""{"decision":"Approved","extra":1}""", HttpStatusCode.UnprocessableEntity, "unknownField", "extra", "Unknown approval decision field 'extra'."),
            ("""{"Decision":"Approved"}""", HttpStatusCode.UnprocessableEntity, "unknownField", "Decision", "Unknown approval decision field 'Decision'."),
            ("""{"extra":1,"decision":"nope"}""", HttpStatusCode.UnprocessableEntity, "unknownField", "extra", "Unknown approval decision field 'extra'."),
            ("{}", HttpStatusCode.UnprocessableEntity, "invalidDecision", "decision", decision),
            ("""{"comment":"x"}""", HttpStatusCode.UnprocessableEntity, "invalidDecision", "decision", decision),
            ("""{"decision":"approved"}""", HttpStatusCode.UnprocessableEntity, "invalidDecision", "decision", decision),
            ("""{"decision":null}""", HttpStatusCode.UnprocessableEntity, "invalidDecision", "decision", decision),
            ("""{"decision":1}""", HttpStatusCode.UnprocessableEntity, "invalidDecision", "decision", decision),
            ("[]", HttpStatusCode.UnprocessableEntity, "invalidDecision", "decision", decision),
            ("""{"decision":"Approved","comment":null}""", HttpStatusCode.UnprocessableEntity, "invalidComment", "comment", comment),
            ("""{"decision":"Approved","comment":5}""", HttpStatusCode.UnprocessableEntity, "invalidComment", "comment", comment),
            ("""{"decision":"Approved","comment":"\uD800"}""", HttpStatusCode.UnprocessableEntity, "invalidComment", "comment", comment),
            (JsonSerializer.Serialize(new { decision = "Approved", comment = new string('a', 2001) }), HttpStatusCode.UnprocessableEntity, "invalidComment", "comment", comment),
            (JsonSerializer.Serialize(new { decision = "Rejected", comment = string.Concat(Enumerable.Repeat("😀", 1001)) }), HttpStatusCode.UnprocessableEntity, "invalidComment", "comment", comment),
        };
        foreach (var c in cases)
        {
            using var response = await Raw(client, assignment.ToString(), c.Body);
            await Error(response, c.Status, c.Code, c.Field, c.Message);
            Assert.Equal(before, h.Snapshot(request, record));
        }
        await Ok(await Post(client, assignment, "Approved", "after refusals"));
    }

    // 14.1: authentication and the indistinguishable 404 for invalid, missing and someone else's assignment, before the
    // body is parsed. Unauthorized probes learn nothing and write nothing.
    public static async Task Probing(bool postgres)
    {
        using var h = new ApprovalDecisionApiFixture(postgres); await using var app = h.Build(); await app.StartAsync();
        using var manager = h.Client(app); using var admin = h.Client(app); using var finance = h.Client(app);
        using var anonymous = h.Client(app); using var unprovisioned = h.Client(app, false); using var unknown = h.Client(app, false);
        unprovisioned.DefaultRequestHeaders.Add("Cookie", "karu_dev_user=sales.dev"); // Configured, never signed in.
        unknown.DefaultRequestHeaders.Add("Cookie", "karu_dev_user=System");
        await SignIn(manager); await SignIn(admin, "admin.dev"); await SignIn(finance, "finance.dev");
        var (record, request, assignment) = await Start(manager);
        var before = h.Snapshot(request, record);
        const string notFound = "Approval assignment was not found.";
        string[] bodies = ["""{"decision":"Approved","comment":"probe"}""", "{", """{"unknown":true}"""];
        foreach (var client in new[] { anonymous, unprovisioned, unknown })
            foreach (var body in bodies)
                await Error(await Raw(client, assignment.ToString(), body), HttpStatusCode.Unauthorized, "unauthenticated", null, "Sign in to use this application.");
        foreach (var id in new[] { "abc", "0", "-1", "1.5", "+1", "%201", "1e3", "99999999999999999999", "9223372036854775807", (assignment + 1000).ToString() })
            foreach (var body in bodies)
            {
                using var response = await Raw(manager, id, body);
                Assert.True(response.StatusCode == HttpStatusCode.NotFound, $"id {id} body {body}: {(int)response.StatusCode}");
                await Error(response, HttpStatusCode.NotFound, "notFound", null, notFound);
            }
        foreach (var client in new[] { admin, finance }) // admin holds Manager too but owns a different assignment.
            foreach (var body in bodies)
                await Error(await Raw(client, assignment.ToString(), body), HttpStatusCode.NotFound, "notFound", null, notFound);
        Assert.Equal(before, h.Snapshot(request, record));
        await Ok(await Post(manager, assignment));
    }

    // 14.1: an owned assignment whose owner lost the role, or can no longer read the target, is 403 before body parsing.
    public static async Task EligibilityAndRead(bool postgres)
    {
        foreach (var change in new[] { "role", "read" })
        {
            using var h = new ApprovalDecisionApiFixture(postgres); (long Record, long Request, long Assignment) run;
            await using (var app = h.Build())
            {
                await app.StartAsync(); using var client = h.Client(app); await SignIn(client); run = await Start(client, change);
            }
            if (change == "role") h.Pending.RevokeManager();
            else h.Pending.Change("Brand:    { read: [Sales, Manager]", "Brand:    { read: [Finance]");
            var before = h.Snapshot(run.Request, run.Record);
            await using (var app = h.Build())
            {
                await app.StartAsync(); using var client = h.Client(app); await SignIn(client);
                foreach (var body in new[] { """{"decision":"Approved"}""", """{"decision":"Rejected","comment":"x"}""", "{", """{"x":1}""" })
                    await Error(await Raw(client, run.Assignment.ToString(), body), HttpStatusCode.Forbidden, "forbidden", null, "You may not decide this approval.");
                Assert.Empty((await List(client)).GetProperty("items").EnumerateArray());
            }
            Assert.Equal(before, h.Snapshot(run.Request, run.Record));
        }
    }

    // 14.1: settled decisions conflict without replay; a different running commit is 409 modelChanged, keeps the run
    // pending with its starting commit, and a permitted state exit still cancels it under the new model.
    public static async Task SettledAndModelChanged(bool postgres)
    {
        using var h = new ApprovalDecisionApiFixture(postgres); (long Record, long Request, long Assignment) stale;
        await using (var app = h.Build())
        {
            await app.StartAsync(); using var manager = h.Client(app); using var admin = h.Client(app);
            await SignIn(manager); await SignIn(admin, "admin.dev");
            var (record, request, assignment) = await Start(manager, "settled");
            var other = (await List(admin)).GetProperty("items").EnumerateArray().Single(i => i.GetProperty("requestId").GetInt64() == request)
                .GetProperty("assignmentId").GetInt64();
            await Ok(await Post(manager, assignment, "Approved", "first"));
            var settled = h.Snapshot(request, record);
            const string notPending = "This approval is no longer pending.";
            await Error(await Post(manager, assignment, "Approved", "again"), HttpStatusCode.Conflict, "approvalNotPending", null, notPending);
            await Error(await Post(manager, assignment, "Rejected", "change my mind"), HttpStatusCode.Conflict, "approvalNotPending", null, notPending);
            // The other assignee's assignment was cancelled when the any step settled.
            await Error(await Post(admin, other, "Approved"), HttpStatusCode.Conflict, "approvalNotPending", null, notPending);
            Assert.Equal(settled, h.Snapshot(request, record));
            stale = await Start(manager, "stale");
        }
        await using (var app = h.Build("deployed-commit-b"))
        {
            await app.StartAsync(); using var manager = h.Client(app); await SignIn(manager);
            var before = h.Snapshot(stale.Request, stale.Record);
            foreach (var decision in new[] { "Approved", "Rejected" })
                await Error(await Post(manager, stale.Assignment, decision), HttpStatusCode.Conflict, "modelChanged", null,
                    "The model has changed since this approval was requested; cancel this run before starting another.");
            Assert.Equal(before, h.Snapshot(stale.Request, stale.Record));
            var listed = Assert.Single((await List(manager)).GetProperty("items").EnumerateArray());
            Assert.Equal(RuntimeFactory.Commit, listed.GetProperty("modelCommit").GetString());
            using var exit = await manager.PostAsync($"/api/command/catalogue/ExitBrand/{stale.Record}", null);
            Assert.True(exit.StatusCode == HttpStatusCode.OK, await exit.Content.ReadAsStringAsync());
            using var c = h.Storage.Provider.Connections.Open(); using var t = h.Storage.Provider.BeginReadTransaction(c);
            var repo = new ApprovalRepository(h.Storage.Provider); var cancelled = repo.GetRequest(c, t, stale.Request)!;
            Assert.Equal("Cancelled", cancelled.Status); Assert.Equal(RuntimeFactory.Commit, cancelled.ModelCommit);
            Assert.All(repo.Assignments(c, t, repo.Steps(c, t, stale.Request).Single().Id), a => Assert.Equal("Cancelled", a.Status));
            Assert.DoesNotContain(h.Audit(stale.Request), a => a.Entry.Action is "Decided" or "Completed" or "CommandExecuted");
            t.Commit();
            await Error(await Post(manager, stale.Assignment), HttpStatusCode.Conflict, "approvalNotPending", null, "This approval is no longer pending.");
        }
    }

    // 14.2: onApproved/onRejected through rules, handlers, subscribers and audit. Each failure keeps the existing error
    // shape, leaks no extension/storage detail and rolls back assignment/step/request/business/subscriber/audit rows.
    public static async Task CompletionFailures(bool postgres)
    {
        using var h = new ApprovalDecisionApiFixture(postgres, extensions: true); await using var app = h.Build(); await app.StartAsync();
        using var client = h.Client(app); await SignIn(client);
        foreach (var decision in new[] { "Approved", "Rejected" })
        {
            var (record, request, assignment) = await Start(client, decision);
            var before = h.Snapshot(request, record);
            foreach (var kind in new[] { "rule", "handler", "handlerException", "subscriber", "subscriberException", "audit" })
            {
                if (kind == "audit") h.AuditFailure(true);
                try
                {
                    using var response = await Post(client, assignment, decision, kind);
                    var text = await response.Content.ReadAsStringAsync();
                    Assert.DoesNotContain("private", text); Assert.DoesNotContain("SQL", text);
                    switch (kind)
                    {
                        case "rule": await Error(response, HttpStatusCode.UnprocessableEntity, "rule", "note", "rule refused"); break;
                        case "handler": await Error(response, HttpStatusCode.UnprocessableEntity, "handler", "note", "handler refused"); break;
                        case "subscriber": await Error(response, HttpStatusCode.UnprocessableEntity, "subscriber", null, "subscriber refused"); break;
                        case "audit": await Error(response, HttpStatusCode.InternalServerError, "approvalFailed", null, "Approval work failed; nothing was committed."); break;
                        default:
                            Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
                            var error = Assert.Single(JsonDocument.Parse(text).RootElement.GetProperty("errors").EnumerateArray());
                            Assert.Equal("extensionFailed", error.GetProperty("code").GetString()); break;
                    }
                }
                finally { if (kind == "audit") h.AuditFailure(false); }
                Assert.Equal(before, h.Snapshot(request, record)); // Includes the subscriber's Category effect count.
            }
            var effects = Effects(h);
            var body = await Ok(await Post(client, assignment, decision, "ok"));
            Assert.Equal(decision, body.GetProperty("status").GetString());
            using var c = h.Storage.Provider.Connections.Open();
            var row = c.QuerySingle("SELECT status,note FROM catalogue_brand WHERE id=@record", new { record });
            Assert.Equal(decision == "Approved" ? "Active" : "Draft", (string)row.status);
            Assert.Equal("manager.dev", (string)row.note); // StampBrand ran via subscriber with the initiating user.
            Assert.Equal(effects + 1, Effects(h));
            var command = decision == "Approved" ? "Catalogue.CompleteBrand" : "Catalogue.RejectBrand";
            Assert.Equal(["Requested", "StepActivated", "Decided", "CommandExecuted:" + command, "RecordCreated",
                "CommandExecuted:Catalogue.StampBrand", "Completed"], Actions(h, request));
            Assert.All(h.Audit(request).Skip(3), a => Assert.Equal("System", a.Entry.ActorKind));
            Assert.All(h.Audit(request).Skip(2), a => Assert.Equal(h.Pending.UserId(), a.Entry.ActorId));
        }
    }

    private static int Effects(ApprovalDecisionApiFixture h)
    {
        using var c = h.Storage.Provider.Connections.Open(); return c.ExecuteScalar<int>("SELECT count(*) FROM catalogue_category");
    }

    // 14.2: System completion commands are never directly runnable over HTTP, by the assignee or anyone else.
    public static async Task DirectSystemCommand(bool postgres)
    {
        using var h = new ApprovalDecisionApiFixture(postgres, extensions: true); await using var app = h.Build(); await app.StartAsync();
        using var manager = h.Client(app); using var admin = h.Client(app); await SignIn(manager); await SignIn(admin, "admin.dev");
        var (record, request, _) = await Start(manager);
        var before = h.Snapshot(request, record);
        foreach (var client in new[] { manager, admin })
            foreach (var command in new[] { "CompleteBrand", "RejectBrand", "StampBrand" })
            {
                using var response = await client.PostAsync($"/api/command/catalogue/{command}/{record}",
                    new StringContent("""{"reason":"direct"}""", Encoding.UTF8, "application/json"));
                Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
            }
        Assert.Equal(before, h.Snapshot(request, record));
    }

    // 14.2/11.3 through HTTP: two eligible assignees race on a final any step; exactly one terminal command, subscriber
    // effect and completion audit exist, and the loser gets 409 approvalNotPending.
    public static async Task ConcurrentFinalDecision(bool postgres)
    {
        using var h = new ApprovalDecisionApiFixture(postgres, extensions: true); await using var app = h.Build(); await app.StartAsync();
        using var manager = h.Client(app); using var admin = h.Client(app); await SignIn(manager); await SignIn(admin, "admin.dev");
        var (record, request, mine) = await Start(manager, "race");
        var theirs = (await List(admin)).GetProperty("items").EnumerateArray().Single(i => i.GetProperty("requestId").GetInt64() == request)
            .GetProperty("assignmentId").GetInt64();
        var effects = Effects(h);
        var responses = await Task.WhenAll(Post(manager, mine, "Approved", "m"), Post(admin, theirs, "Approved", "a"));
        try
        {
            Assert.Single(responses, r => r.StatusCode == HttpStatusCode.OK);
            await Error(responses.Single(r => r.StatusCode != HttpStatusCode.OK), HttpStatusCode.Conflict, "approvalNotPending", null,
                "This approval is no longer pending.");
        }
        finally { foreach (var r in responses) r.Dispose(); }
        Assert.Equal(effects + 1, Effects(h));
        var actions = Actions(h, request);
        Assert.Single(actions, a => a == "Completed"); Assert.Single(actions, a => a == "Decided");
        Assert.Single(actions, a => a == "CommandExecuted:Catalogue.CompleteBrand");
        using var c = h.Storage.Provider.Connections.Open();
        Assert.Equal("Active", c.ExecuteScalar<string>("SELECT status FROM catalogue_brand WHERE id=@record", new { record }));
    }

    // 14.2: the writer gate held elsewhere is 503 approvalBusy after the 5-second bound, writes nothing and retries cleanly.
    public static async Task LockContention(bool postgres)
    {
        using var h = new ApprovalDecisionApiFixture(postgres); await using var app = h.Build(); await app.StartAsync();
        using var client = h.Client(app); await SignIn(client);
        var (record, request, assignment) = await Start(client);
        var before = h.Snapshot(request, record);
        using (var connection = h.Storage.Provider.Connections.Open())
        using (var held = h.Storage.Provider.BeginWriteTransaction(connection, TimeSpan.FromSeconds(5)))
        {
            var elapsed = Stopwatch.StartNew();
            using var response = await Post(client, assignment);
            Assert.InRange(elapsed.Elapsed.TotalSeconds, 4.5, 9);
            await Error(response, HttpStatusCode.ServiceUnavailable, "approvalBusy", null, Busy);
            held.Rollback();
        }
        Assert.Equal(before, h.Snapshot(request, record));
        Assert.Equal("Approved", (await Ok(await Post(client, assignment))).GetProperty("status").GetString());
    }
}
