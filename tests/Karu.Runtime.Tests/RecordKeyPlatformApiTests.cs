using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Karu.Runtime.Tests;

/// <summary>Task 15 on SQLite: approvals, notifications and idempotent commands on a string-keyed and a uuid-keyed record
/// (design D11; approvals "Record keys in My pending approvals", notifications "Link to a string-keyed record",
/// idempotent-commands "Idempotent command on a string-keyed record"), over fixtures/record-keys with roles.</summary>
public sealed class RecordKeyPlatformApiTests
{
    [Fact]
    public async Task Approval_on_a_string_keyed_depot_is_listed_notified_and_decided()
    {
        using var factory = new RecordKeyRolesRuntimeFactory();
        await RecordKeyPlatformCases.StringKeyedApproval(factory.SignedInClient());
    }

    [Fact]
    public async Task Approval_on_a_uuid_keyed_crate_starts_and_is_listed()
    {
        using var factory = new RecordKeyRolesRuntimeFactory();
        await RecordKeyPlatformCases.UuidKeyedApproval(factory.SignedInClient());
    }

    [Fact]
    public async Task Idempotent_command_on_a_string_keyed_depot()
    {
        using var factory = new RecordKeyRolesRuntimeFactory();
        await RecordKeyPlatformCases.IdempotentCommand(factory.SignedInClient());
    }
}

/// <summary>The same cases on a fresh PostgreSQL schema.</summary>
public sealed class PostgresRecordKeyPlatformApiTests
{
    [PostgresFact]
    public async Task Approval_on_a_string_keyed_depot_is_listed_notified_and_decided()
    {
        using var factory = new PgRecordKeyRuntimeFactory();
        await RecordKeyPlatformCases.StringKeyedApproval(factory.SignedInClient());
    }

    [PostgresFact]
    public async Task Approval_on_a_uuid_keyed_crate_starts_and_is_listed()
    {
        using var factory = new PgRecordKeyRuntimeFactory();
        await RecordKeyPlatformCases.UuidKeyedApproval(factory.SignedInClient());
    }

    [PostgresFact]
    public async Task Idempotent_command_on_a_string_keyed_depot()
    {
        using var factory = new PgRecordKeyRuntimeFactory();
        await RecordKeyPlatformCases.IdempotentCommand(factory.SignedInClient());
    }
}

internal static class RecordKeyPlatformCases
{
    private static async Task<JsonElement[]> Items(HttpClient client, string path)
    {
        using var response = await client.GetAsync(path);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, text);
        return [.. JsonDocument.Parse(text).RootElement.GetProperty("items").EnumerateArray().Select(i => i.Clone())];
    }

    public static async Task StringKeyedApproval(HttpClient client)
    {
        var api = new RecordKeyApi(client);
        Assert.Equal(HttpStatusCode.Created, (await api.Post("/api/data/sales/Depot", new { id = "EU/WEST", name = "Hub" })).Status);

        // Pending: recordId is the key in its JSON form (a string here) and recordKey follows it.
        var pending = Assert.Single(await Items(client, "/api/approvals/pending"));
        Assert.Equal(["assignmentId", "requestId", "definition", "entity", "recordId", "recordKey", "stepName", "requestedAt", "modelCommit", "display"],
            pending.EnumerateObject().Select(p => p.Name));
        Assert.Equal(JsonValueKind.String, pending.GetProperty("recordId").ValueKind);
        Assert.Equal("EU/WEST", pending.GetProperty("recordId").GetString());
        Assert.Equal("EU/WEST", pending.GetProperty("recordKey").GetString());
        Assert.Equal("Sales.Depot", pending.GetProperty("entity").GetString());

        // The record's approvals by the escaped key.
        var request = Assert.Single(await Items(client, "/api/approvals/record/sales/Depot/EU%2FWEST"));
        Assert.Equal("Sales.DepotApproval", request.GetProperty("definition").GetString());

        // The inbox: the link id is the string key; the page exists.
        var note = Assert.Single(await Items(client, "/api/notifications"));
        Assert.Equal("Depot Hub awaits your approval", note.GetProperty("message").GetProperty("text").GetString());
        var link = note.GetProperty("record");
        Assert.Equal(("Sales.Depot", JsonValueKind.String, "EU/WEST", "DepotDetail"),
            (link.GetProperty("entity").GetString(), link.GetProperty("id").ValueKind, link.GetProperty("id").GetString(), link.GetProperty("detailPage").GetString()));

        // Decide: the on-approved command runs on the string key.
        using (var decision = await client.PostAsJsonAsync($"/api/approvals/{pending.GetProperty("assignmentId").GetInt64()}/decision",
                   new { decision = "Approved", comment = "ok" }))
            Assert.True(decision.StatusCode == HttpStatusCode.OK, await decision.Content.ReadAsStringAsync());
        Assert.Equal("Active", (await api.Get("/api/data/sales/Depot/EU%2FWEST")).Body.GetProperty("status").GetString());
        Assert.Empty(await Items(client, "/api/approvals/pending"));

        // A rejected second depot: the comment lands on the record through the on-rejected command.
        Assert.Equal(HttpStatusCode.Created, (await api.Post("/api/data/sales/Depot", new { id = "Zürich 50%", name = "Other" })).Status);
        var second = Assert.Single(await Items(client, "/api/approvals/pending"));
        Assert.Equal("Zürich 50%", second.GetProperty("recordKey").GetString());
        using (var decision = await client.PostAsJsonAsync($"/api/approvals/{second.GetProperty("assignmentId").GetInt64()}/decision",
                   new { decision = "Rejected", comment = "no" }))
            Assert.True(decision.StatusCode == HttpStatusCode.OK, await decision.Content.ReadAsStringAsync());
        Assert.Equal("no", (await api.Get("/api/data/sales/Depot/Z%C3%BCrich%2050%25")).Body.GetProperty("note").GetString());
    }

    public static async Task UuidKeyedApproval(HttpClient client)
    {
        var api = new RecordKeyApi(client);
        var crate = (await api.Post("/api/data/sales/Crate", new { name = "Crate 1" })).Body.GetProperty("id").GetString()!;

        var pending = Assert.Single(await Items(client, "/api/approvals/pending"));
        Assert.Equal((JsonValueKind.String, crate, crate), (pending.GetProperty("recordId").ValueKind, pending.GetProperty("recordId").GetString(), pending.GetProperty("recordKey").GetString()));
        Assert.Single(await Items(client, $"/api/approvals/record/sales/Crate/{crate}"));

        using (var decision = await client.PostAsJsonAsync($"/api/approvals/{pending.GetProperty("assignmentId").GetInt64()}/decision",
                   new { decision = "Approved", comment = "ok" }))
            Assert.True(decision.StatusCode == HttpStatusCode.OK, await decision.Content.ReadAsStringAsync());
        Assert.Equal("Active", (await api.Get($"/api/data/sales/Crate/{crate}")).Body.GetProperty("status").GetString());
    }

    public static async Task IdempotentCommand(HttpClient client)
    {
        var api = new RecordKeyApi(client);
        Assert.Equal(HttpStatusCode.Created, (await api.Post("/api/data/sales/Depot", new { id = "EU/WEST", name = "Hub" })).Status);
        const string route = "/api/command/sales/AnnotateDepot/EU%2FWEST";

        var first = await api.Post(route, new { requestKey = "k-1", text = "first" });
        Assert.True(first.Status == HttpStatusCode.OK, first.Text);
        Assert.Equal("first", first.Body.GetProperty("note").GetString());
        // The record changes elsewhere; the replay answers with the record as it is now and runs nothing.
        Assert.Equal(HttpStatusCode.OK, (await api.Put("/api/data/sales/Depot/EU%2FWEST", new { name = "Hub", note = "edited" })).Status);
        var replay = await api.Post(route, new { requestKey = "k-1", text = "first" });
        Assert.True(replay.Status == HttpStatusCode.OK, replay.Text);
        Assert.Equal("edited", replay.Body.GetProperty("note").GetString());
        // The same key with other input is refused.
        var reused = await api.Post(route, new { requestKey = "k-1", text = "other" });
        Assert.Equal(HttpStatusCode.Conflict, reused.Status);
        Assert.Equal("requestKeyReused", reused.Error.GetProperty("code").GetString());
        // The same key on another record is a new request.
        Assert.Equal(HttpStatusCode.Created, (await api.Post("/api/data/sales/Depot", new { id = "EU/EAST", name = "East" })).Status);
        Assert.Equal(HttpStatusCode.OK, (await api.Post("/api/command/sales/AnnotateDepot/EU%2FEAST", new { requestKey = "k-1", text = "east" })).Status);
    }
}
