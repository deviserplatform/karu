using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Karu.Data.Approvals;
using Karu.Data.Dialect;
using Karu.Data.PostgreSql;
using Karu.Data.Sqlite;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Karu.Runtime.Tests;

/// <summary>add-approvals-engine group 15 over a copy of the real sample: approvals "Approval-gated publication
/// sample" (Publish only after approval, Reject without publication) and Admin soft-delete cancellation of a stuck run,
/// on SQLite and PostgreSQL. API-only; no renderer approval feature exists.</summary>
public sealed class SampleApprovalApiTests
{
    private const string Data = "/api/data/catalogue";

    [Fact] public Task Approval_gated_publication_on_sqlite() => Run(null);

    [PostgresFact]
    public async Task Approval_gated_publication_on_postgresql()
    {
        using var schema = new PgSchema();
        await Run(schema.ConnectionString);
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
            await using var app = RuntimeHost.Build(new RuntimeOptions(model, DataSource: pg is null ? null : "postgres"),
                TestSupport.Development("--urls", "http://127.0.0.1:0"), b => b.ClearProviders(),
                n => n switch { "KARU_MODEL_COMMIT" => RuntimeFactory.Commit, "KARU_POSTGRES_CONNECTION" => pg, _ => null });
            await app.StartAsync();
            var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
            using var manager = new HttpClient { BaseAddress = new Uri(address) };
            using var admin = new HttpClient { BaseAddress = new Uri(address) };
            await TestSupport.SignIn(manager);
            await Scenario(manager, admin, provider);
            await app.StopAsync();
            (provider as IDisposable)?.Dispose();
        }
        finally
        {
            try { Directory.Delete(Path.GetDirectoryName(model)!, true); } catch (IOException) { }
        }
    }

    private static async Task<JsonElement> Json(HttpResponseMessage r, HttpStatusCode expected)
    {
        var text = await r.Content.ReadAsStringAsync();
        Assert.True(r.StatusCode == expected, $"{r.RequestMessage?.Method} {r.RequestMessage?.RequestUri}: {(int)r.StatusCode} {text}");
        return text.Length == 0 ? default : JsonDocument.Parse(text).RootElement.Clone();
    }

    private static string[] Actions(JsonElement record) => [.. record.GetProperty("_actions").EnumerateArray().Select(a => a.GetString()!)];

    private static async Task Scenario(HttpClient manager, HttpClient admin, IDialectProvider provider)
    {
        var brand = (await Json(await manager.PostAsJsonAsync($"{Data}/Brand", new { name = "Lumina" }), HttpStatusCode.Created)).GetProperty("id").GetInt64();
        var category = (await Json(await manager.PostAsJsonAsync($"{Data}/Category", new { name = "Televisions" }), HttpStatusCode.Created)).GetProperty("id").GetInt64();
        async Task<JsonElement> Create(string sku) => await Json(await manager.PostAsJsonAsync($"{Data}/Product",
            new { sku, name = "Product " + sku, brand, category, price = "100.00", warrantyMonths = 12 }), HttpStatusCode.Created);

        // Publish only after approval: created Draft with a pending Manager assignment; PublishProduct is not offered
        // and direct publication is 403 even for the assignee.
        var created = await Create("AP-1");
        var published = created.GetProperty("id").GetInt64();
        Assert.Equal("Draft", created.GetProperty("status").GetString());
        Assert.DoesNotContain("PublishProduct", Actions(created)); Assert.DoesNotContain("RejectPublication", Actions(created));
        var pending = await Json(await manager.GetAsync("/api/approvals/pending"), HttpStatusCode.OK);
        var item = Assert.Single(pending.GetProperty("items").EnumerateArray());
        Assert.Equal("Catalogue.ProductApproval", item.GetProperty("definition").GetString());
        Assert.Equal("Catalogue.Product", item.GetProperty("entity").GetString());
        Assert.Equal(published, item.GetProperty("recordId").GetInt64());
        Assert.Equal("ManagerReview", item.GetProperty("stepName").GetString());
        foreach (var command in new[] { "PublishProduct", "RejectPublication" })
            await Json(await manager.PostAsJsonAsync($"/api/command/catalogue/{command}/{published}", new { }), HttpStatusCode.Forbidden);
        Assert.Equal("Draft", (await Json(await manager.GetAsync($"{Data}/Product/{published}"), HttpStatusCode.OK)).GetProperty("status").GetString());
        var approved = (await SampleApprovalSupport.Publish(manager, published, "Looks good")).RequestId;
        var after = await Json(await manager.GetAsync($"{Data}/Product/{published}"), HttpStatusCode.OK);
        Assert.Equal("Active", after.GetProperty("status").GetString());
        Assert.Contains("DiscontinueProduct", Actions(after));

        // Reject without publication: stays Draft, request Rejected, the comment is in the approval audit.
        var rejected = (await Create("AP-2")).GetProperty("id").GetInt64();
        var request = await TestSupport.Decide(manager, rejected, "Rejected", "Not ready for launch");
        var draft = await Json(await manager.GetAsync($"{Data}/Product/{rejected}"), HttpStatusCode.OK);
        Assert.Equal("Draft", draft.GetProperty("status").GetString());
        Assert.DoesNotContain("PublishProduct", Actions(draft));
        using (var c = provider.Connections.Open())
        using (var t = provider.BeginReadTransaction(c))
        {
            var repo = new ApprovalRepository(provider);
            Assert.Equal("Approved", repo.GetRequest(c, t, approved)!.Status);
            Assert.Equal("Rejected", repo.GetRequest(c, t, request)!.Status);
            var audit = new ApprovalAuditWriter(provider).ReadForRequest(c, t, request).Select(a => a.Entry).ToArray();
            Assert.Equal("Not ready for launch", audit.Single(a => a.Action == "Decided").Comment);
            Assert.Equal("Catalogue.RejectPublication", audit.Single(a => a.Action == "CommandExecuted").CommandName);
            Assert.Equal("System", audit.Single(a => a.Action == "CommandExecuted").ActorKind);
        }
        Assert.Empty((await Json(await manager.GetAsync("/api/approvals/pending"), HttpStatusCode.OK)).GetProperty("items").EnumerateArray());

        // A stuck run (no decision) is cancelled by an Admin soft delete; neither terminal command runs.
        await TestSupport.SignIn(admin, "admin.dev");
        var stuck = (await Create("AP-3")).GetProperty("id").GetInt64();
        var assigned = (await Json(await admin.GetAsync("/api/approvals/pending"), HttpStatusCode.OK)).GetProperty("items").EnumerateArray()
            .Single(i => i.GetProperty("recordId").GetInt64() == stuck);
        var stuckRequest = assigned.GetProperty("requestId").GetInt64();
        await Json(await admin.DeleteAsync($"{Data}/Product/{stuck}"), HttpStatusCode.NoContent);
        Assert.Empty((await Json(await manager.GetAsync("/api/approvals/pending"), HttpStatusCode.OK)).GetProperty("items").EnumerateArray());
        Assert.Empty((await Json(await admin.GetAsync("/api/approvals/pending"), HttpStatusCode.OK)).GetProperty("items").EnumerateArray());
        await Json(await admin.PostAsJsonAsync($"/api/approvals/{assigned.GetProperty("assignmentId").GetInt64()}/decision",
            new { decision = "Approved" }), HttpStatusCode.Conflict);
        using (var c = provider.Connections.Open())
        using (var t = provider.BeginReadTransaction(c))
        {
            var repo = new ApprovalRepository(provider);
            Assert.Equal("Cancelled", repo.GetRequest(c, t, stuckRequest)!.Status);
            Assert.All(repo.Steps(c, t, stuckRequest).SelectMany(s => repo.Assignments(c, t, s.Id)), a => Assert.Equal("Cancelled", a.Status));
            var actions = new ApprovalAuditWriter(provider).ReadForRequest(c, t, stuckRequest).Select(a => a.Entry.Action).ToArray();
            Assert.Contains("Cancelled", actions); Assert.DoesNotContain("CommandExecuted", actions); Assert.DoesNotContain("Completed", actions);
        }
    }
}
