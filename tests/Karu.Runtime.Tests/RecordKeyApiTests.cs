using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Karu.Runtime.Tests;

/// <summary>Runtime over a temp copy of fixtures/record-keys (Shipper with a generated uuid key, Territory with an
/// assigned string key and a reference to Shipper, Region with an assigned integer key), SQLite, no roles.</summary>
public sealed class RecordKeyRuntimeFactory() : RuntimeFactory(null, "record-keys");

/// <summary>fixtures/record-keys with one role, a dev identity and permissions, so a caller can sign in (SQLite, Development).</summary>
public sealed class RecordKeyRolesRuntimeFactory() : LoggingRuntimeFactory("record-keys", RecordKeyFixture.AddRoles);

/// <summary>fixtures/record-keys with roles on a fresh PostgreSQL schema, started with <c>--datasource postgres</c>.</summary>
public sealed class PgRecordKeyRuntimeFactory : WebApplicationFactory<Program>
{
    private readonly PgSchema _schema;

    public string ModelFolder { get; }

    public PgRecordKeyRuntimeFactory()
    {
        var variable = TestSupport.NewConnectionVariable();
        ModelFolder = TestSupport.CopyFixture("record-keys", m =>
        {
            var file = Path.Combine(m, "infra", "datasources.yaml");
            var text = File.ReadAllText(file);
            Assert.Contains("KARU_POSTGRES_CONNECTION", text);
            File.WriteAllText(file, text.Replace("KARU_POSTGRES_CONNECTION", variable));
            RecordKeyFixture.AddRoles(m);
        });
        _schema = new PgSchema();
        try
        {
            TestSupport.MigratePostgres(ModelFolder, _schema.ConnectionString);
            using (TestSupport.SetEnv(
                ("KARU_MODEL", ModelFolder), ("KARU_DATABASE", null), ("KARU_WEB_ROOT", null), ("KARU_DATASOURCE", null),
                ("KARU_MODEL_COMMIT", RuntimeFactory.Commit), (variable, _schema.ConnectionString)))
            {
                _ = Server; // build now, while the environment is set
            }
        }
        catch
        {
            _schema.Dispose();
            throw;
        }
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development"); // the fixture's dev identity
        builder.UseSetting("datasource", "postgres");
    }

    public HttpClient SignedInClient(string user = TestSupport.Manager) =>
        TestSupport.SignIn(CreateClient(), user).GetAwaiter().GetResult();

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (!disposing) return;
        _schema.Dispose();
        try { Directory.Delete(Path.GetDirectoryName(ModelFolder)!, true); } catch (IOException) { }
    }
}

internal static class RecordKeyFixture
{
    /// <summary>Adds the role Manager, its dev user manager.dev and the permissions of the fixture's entities and command.</summary>
    public static void AddRoles(string folder)
    {
        var app = Path.Combine(folder, "app.yaml");
        File.WriteAllText(app, File.ReadAllText(app).TrimEnd() + "\nroles: [Manager]\n");
        var feature = Path.Combine(folder, "features", "sales", "sales.app.yaml");
        File.AppendAllText(feature, """

            permissions:
              Shipper:   { read: [Manager], create: [Manager], update: [Manager], delete: [Manager] }
              Territory: { read: [Manager], create: [Manager], update: [Manager], delete: [Manager] }
              Region:    { read: [Manager], create: [Manager], update: [Manager], delete: [Manager] }
              Depot:     { read: [Manager], create: [Manager], update: [Manager], delete: [Manager] }
              Crate:     { read: [Manager], create: [Manager], update: [Manager], delete: [Manager] }
              NoteRegion: [Manager]
              AnnotateDepot: [Manager]
              ActivateDepot: [System]
              RejectDepot: [System]
              ActivateCrate: [System]
              RejectCrate: [System]

            approvals:
              DepotApproval:
                on: Depot
                trigger: { enters: Draft }
                steps:
                  - name: Review
                    approvers: { role: Manager }
                    rule: any
                onApproved: ActivateDepot
                onRejected: { command: RejectDepot, input: { reason: $comment } }
              CrateApproval:
                on: Crate
                trigger: { enters: Draft }
                steps:
                  - name: Review
                    approvers: { role: Manager }
                    rule: any
                onApproved: ActivateCrate
                onRejected: { command: RejectCrate, input: { reason: $comment } }

            notifications:
              DepotAwaitsApproval:
                trigger: { approval: DepotApproval, event: requested, step: Review }
                to: { approvers: true }
                message: { key: sales.notifications.depotAwaitsApproval, text: 'Depot {name} awaits your approval' }
            """.Replace("\r\n", "\n") + "\n");
        File.WriteAllText(Path.Combine(folder, "infra", "identity.yaml"), "devIdentity:\n  users:\n    - { name: manager.dev, roles: [Manager] }\n");
    }
}

/// <summary>One response of the record-key cases.</summary>
internal sealed record RecordKeyReply(HttpStatusCode Status, string Text)
{
    public JsonElement Body => JsonDocument.Parse(Text).RootElement;

    public string[] Keys => [.. Body.EnumerateObject().Select(p => p.Name)];

    public JsonElement Error => Assert.Single(Body.GetProperty("errors").EnumerateArray());

    public void AssertError(HttpStatusCode status, string? field, string code, string message)
    {
        Assert.True(Status == status, Text);
        Assert.Equal(field, Error.GetProperty("field").GetString());
        Assert.Equal(code, Error.GetProperty("code").GetString());
        Assert.Equal(message, Error.GetProperty("message").GetString());
    }
}

internal sealed class RecordKeyApi(HttpClient client)
{
    public async Task<RecordKeyReply> Send(HttpMethod method, string path, object? body = null)
    {
        using var request = new HttpRequestMessage(method, new Uri(path, UriKind.Relative));
        if (body is not null) request.Content = JsonContent.Create(body);
        using var response = await client.SendAsync(request);
        Assert.Equal(RuntimeFactory.Commit, response.Headers.GetValues("X-Karu-Model-Commit").Single());
        return new(response.StatusCode, await response.Content.ReadAsStringAsync());
    }

    public Task<RecordKeyReply> Get(string path) => Send(HttpMethod.Get, path);
    public Task<RecordKeyReply> Post(string path, object body) => Send(HttpMethod.Post, path, body);
    public Task<RecordKeyReply> Put(string path, object body) => Send(HttpMethod.Put, path, body);
    public Task<RecordKeyReply> Delete(string path) => Send(HttpMethod.Delete, path);

    public static string NotFound(string entity, string id) =>
        $$"""{"errors":[{"field":null,"code":"notFound","message":"sales/{{entity}} {{id}} was not found."}]}""";
}

/// <summary>Task 14.2 on SQLite: create, read, list, update and delete of the fixture's uuid, string and integer
/// keys with their JSON id forms (data-api "Create a territory", "Update cannot change the key"), and the record approvals
/// route with a string key. The same cases run on PostgreSQL in <see cref="PostgresRecordKeyApiTests"/>.</summary>
public sealed class RecordKeyApiTests
{
    [Fact]
    public async Task Create_read_list_update_and_delete_by_key()
    {
        using var factory = new RecordKeyRolesRuntimeFactory();
        await RecordKeyApiCases.Crud(factory.SignedInClient());
    }

    [Fact]
    public async Task Assigned_key_refusals()
    {
        using var factory = new RecordKeyRolesRuntimeFactory();
        await RecordKeyApiCases.Refusals(factory.SignedInClient());
    }

    [Fact]
    public async Task Record_approvals_with_a_string_key()
    {
        using var factory = new RecordKeyRolesRuntimeFactory();
        await RecordKeyApiCases.Approvals(factory.SignedInClient());
    }
}

internal static class RecordKeyApiCases
{
    private const string Shippers = "/api/data/sales/Shipper";
    private const string Territories = "/api/data/sales/Territory";
    private const string Regions = "/api/data/sales/Region";

    private static bool IsLowercaseUuid(string? text) =>
        text is { Length: 36 } && Guid.TryParse(text, out var g) && g.ToString("D") == text;

    public static async Task Crud(HttpClient client)
    {
        var api = new RecordKeyApi(client);

        // A generated uuid key: the response carries a lowercase hyphenated uuid string; `_actions` stays last.
        var created = await api.Post(Shippers, new { name = "Speedy Express" });
        Assert.True(created.Status == HttpStatusCode.Created, created.Text);
        Assert.Equal(["id", "name", "_actions"], created.Keys);
        var shipper = created.Body.GetProperty("id").GetString()!;
        Assert.True(IsLowercaseUuid(shipper), shipper);
        Assert.Equal($$"""{"id":"{{shipper}}","name":"Speedy Express","_actions":["update","delete"]}""", created.Text);
        var shipperRead = await api.Get($"{Shippers}/{shipper}");
        Assert.Equal((HttpStatusCode.OK, created.Text), (shipperRead.Status, shipperRead.Text));

        // An assigned string key with a slash, referencing the uuid-keyed shipper.
        var territory = await api.Post(Territories, new { id = "EU/WEST", name = "Western Europe", shipper });
        Assert.True(territory.Status == HttpStatusCode.Created, territory.Text);
        Assert.Equal(
            $$"""{"id":"EU/WEST","name":"Western Europe","shipper":{"id":"{{shipper}}","display":"Speedy Express"},"_actions":["update","delete"]}""",
            territory.Text);
        var territoryRead = await api.Get($"{Territories}/EU%2FWEST");
        Assert.Equal((HttpStatusCode.OK, territory.Text), (territoryRead.Status, territoryRead.Text));

        // An assigned integer key: the id is a JSON number.
        var region = await api.Post(Regions, new { id = 4, name = "North" });
        Assert.True(region.Status == HttpStatusCode.Created, region.Text);
        Assert.Equal("""{"id":4,"name":"North","note":null,"_actions":["update","delete","NoteRegion"]}""", region.Text);
        Assert.Equal(JsonValueKind.Number, region.Body.GetProperty("id").ValueKind);
        Assert.Equal(region.Text, (await api.Get($"{Regions}/4")).Text);

        // Lists: ids in key order (ordinal for text keys), in the JSON form of their type.
        foreach (var id in new[] { "EU/EAST", "AB", "eu/west", "A-1" })
            Assert.Equal(HttpStatusCode.Created, (await api.Post(Territories, new { id, name = id })).Status);
        var territoryList = await api.Get(Territories);
        Assert.Equal(HttpStatusCode.OK, territoryList.Status);
        Assert.Equal(5, territoryList.Body.GetProperty("total").GetInt32());
        Assert.Equal(["A-1", "AB", "EU/EAST", "EU/WEST", "eu/west"],
            territoryList.Body.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("id").GetString()));
        Assert.Equal([shipper], territoryList.Body.GetProperty("items").EnumerateArray()
            .Where(i => i.GetProperty("shipper").ValueKind == JsonValueKind.Object).Select(i => i.GetProperty("shipper").GetProperty("id").GetString()));
        Assert.All(territoryList.Body.GetProperty("items").EnumerateArray(), i => Assert.Equal("_actions", i.EnumerateObject().Last().Name));

        var more = new List<string> { shipper };
        foreach (var name in new[] { "Atlas", "Borealis", "Cargo" })
            more.Add((await api.Post(Shippers, new { name })).Body.GetProperty("id").GetString()!);
        var shipperList = await api.Get(Shippers);
        Assert.Equal(more.Order(StringComparer.Ordinal),
            shipperList.Body.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("id").GetString()));

        foreach (var id in new[] { 2, 11, 7 }) await api.Post(Regions, new { id, name = $"Region {id}" });
        Assert.Equal([2L, 4L, 7L, 11L],
            (await api.Get(Regions)).Body.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("id").GetInt64()));

        // Update: the same key is accepted; the key is part of the URL and does not change.
        var update = await api.Put($"{Territories}/EU%2FWEST", new { id = "EU/WEST", name = "West", shipper = (string?)null });
        Assert.True(update.Status == HttpStatusCode.OK, update.Text);
        Assert.Equal("""{"id":"EU/WEST","name":"West","shipper":null,"_actions":["update","delete"]}""", update.Text);
        Assert.Equal(update.Text, (await api.Get($"{Territories}/EU%2FWEST")).Text);
        var shipperUpdate = await api.Put($"{Shippers}/{shipper}", new { name = "Speedy" });
        Assert.True(shipperUpdate.Status == HttpStatusCode.OK, shipperUpdate.Text);
        Assert.Equal($$"""{"id":"{{shipper}}","name":"Speedy","_actions":["update","delete"]}""", shipperUpdate.Text);
        var regionUpdate = await api.Put($"{Regions}/4", new { id = 4, name = "North 2" });
        Assert.Equal("""{"id":4,"name":"North 2","note":null,"_actions":["update","delete","NoteRegion"]}""", regionUpdate.Text);

        // The command route reads an integer key from the raw segment.
        var command = await api.Post("/api/command/sales/NoteRegion/4", new { text = "checked" });
        Assert.True(command.Status == HttpStatusCode.OK, command.Text);
        Assert.Equal("""{"id":4,"name":"North 2","note":"checked","_actions":["update","delete","NoteRegion"]}""", command.Text);

        // Delete: 204, then the record is unknown under the same URL form.
        Assert.Equal(HttpStatusCode.NoContent, (await api.Delete($"{Territories}/EU%2FEAST")).Status);
        Assert.Equal((HttpStatusCode.NotFound, RecordKeyApi.NotFound("Territory", "EU%2FEAST")), Pair(await api.Get($"{Territories}/EU%2FEAST")));
        Assert.Equal(HttpStatusCode.NoContent, (await api.Delete($"{Shippers}/{more[3]}")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await api.Get($"{Shippers}/{more[3]}")).Status);
        Assert.Equal(HttpStatusCode.NoContent, (await api.Delete($"{Regions}/11")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await api.Delete($"{Regions}/11")).Status);
        Assert.Equal(4, (await api.Get(Territories)).Body.GetProperty("total").GetInt32());
    }

    public static async Task Refusals(HttpClient client)
    {
        var api = new RecordKeyApi(client);
        Assert.Equal(HttpStatusCode.Created, (await api.Post(Territories, new { id = "EU/WEST", name = "Western Europe" })).Status);

        // Create: duplicate, missing, too long, wrong JSON type.
        (await api.Post(Territories, new { id = "EU/WEST", name = "Again" }))
            .AssertError((HttpStatusCode)422, "id", "unique", "Territory EU/WEST already exists.");
        (await api.Post(Territories, new { name = "No key" })).AssertError((HttpStatusCode)422, "id", "required", "Id is required.");
        (await api.Post(Territories, new { id = new string('x', 21), name = "Long" }))
            .AssertError((HttpStatusCode)422, "id", "maxLength", "Id must be at most 20 characters.");
        (await api.Post(Territories, new { id = 5, name = "Number" })).AssertError((HttpStatusCode)422, "id", "type", "Id must be text.");
        (await api.Post(Regions, new { id = "4", name = "Text" })).AssertError((HttpStatusCode)422, "id", "type", "Id must be a whole number.");
        Assert.Equal("outOfRange", (await api.Post(Regions, new { id = 0, name = "Zero" })).Error.GetProperty("code").GetString());
        Assert.Equal(1, (await api.Get(Territories)).Body.GetProperty("total").GetInt32());

        // Create with a generated uuid in the body, and a reference of the wrong form.
        var shipper = (await api.Post(Shippers, new { name = "Speedy" })).Body.GetProperty("id").GetString()!;
        (await api.Post(Shippers, new { id = Guid.NewGuid().ToString("D"), name = "Own id" }))
            .AssertError((HttpStatusCode)422, "id", "readOnly", "Id is generated and cannot be set.");
        (await api.Post(Territories, new { id = "X", name = "Ref", shipper = 5 }))
            .AssertError((HttpStatusCode)422, "shipper", "type", "Shipper must be the id of a record (a lowercase uuid as text).");
        var unknown = Guid.NewGuid().ToString("D");
        (await api.Post(Territories, new { id = "X", name = "Ref", shipper = unknown }))
            .AssertError((HttpStatusCode)422, "shipper", "reference", $"Shipper {unknown} does not exist.");

        // Update cannot change the key: refused first, accepted with the same key.
        var other = await api.Put($"{Territories}/EU%2FWEST", new { id = "EU/EAST", name = "West" });
        other.AssertError((HttpStatusCode)422, "id", "readOnly", "Id cannot be changed.");
        Assert.Equal("Western Europe", (await api.Get($"{Territories}/EU%2FWEST")).Body.GetProperty("name").GetString());
        var same = await api.Put($"{Territories}/EU%2FWEST", new { id = "EU/WEST", name = "West" });
        Assert.True(same.Status == HttpStatusCode.OK, same.Text);
        Assert.Equal("EU/WEST", same.Body.GetProperty("id").GetString());
        Assert.Equal("West", same.Body.GetProperty("name").GetString());
        (await api.Put($"{Shippers}/{shipper}", new { id = Guid.NewGuid().ToString("D"), name = "Moved" }))
            .AssertError((HttpStatusCode)422, "id", "readOnly", "Id is generated and cannot be set.");
        Assert.Equal(HttpStatusCode.Created, (await api.Post(Regions, new { id = 4, name = "North" })).Status);
        (await api.Put($"{Regions}/4", new { id = 5, name = "Moved" })).AssertError((HttpStatusCode)422, "id", "readOnly", "Id cannot be changed.");

        // Unknown keys of each type are 404 in the error shape.
        Assert.Equal((HttpStatusCode.NotFound, RecordKeyApi.NotFound("Territory", "NOPE")), Pair(await api.Get($"{Territories}/NOPE")));
        Assert.Equal((HttpStatusCode.NotFound, RecordKeyApi.NotFound("Shipper", unknown)), Pair(await api.Get($"{Shippers}/{unknown}")));
        Assert.Equal((HttpStatusCode.NotFound, RecordKeyApi.NotFound("Shipper", "not-a-uuid")), Pair(await api.Get($"{Shippers}/not-a-uuid")));
        Assert.Equal((HttpStatusCode.NotFound, RecordKeyApi.NotFound("Shipper", shipper.ToUpperInvariant())), Pair(await api.Get($"{Shippers}/{shipper.ToUpperInvariant()}")));
        Assert.Equal((HttpStatusCode.NotFound, RecordKeyApi.NotFound("Region", "9")), Pair(await api.Get($"{Regions}/9")));
    }

    public static async Task Approvals(HttpClient client)
    {
        var api = new RecordKeyApi(client);
        Assert.Equal(HttpStatusCode.Created, (await api.Post(Territories, new { id = "EU/WEST", name = "Western Europe" })).Status);
        Assert.Equal(HttpStatusCode.Created, (await api.Post(Territories, new { id = "Zürich 50%", name = "Text and percent" })).Status);

        // No approval is declared: the history is empty, whatever the key's text.
        foreach (var segment in new[] { "EU%2FWEST", "Z%C3%BCrich%2050%25" })
        {
            var reply = await api.Get($"/api/approvals/record/sales/Territory/{segment}");
            Assert.True(reply.Status == HttpStatusCode.OK, reply.Text);
            Assert.Equal("""{"items":[]}""", reply.Text);
        }
        var shipper = (await api.Post(Shippers, new { name = "Speedy" })).Body.GetProperty("id").GetString();
        Assert.Equal("""{"items":[]}""", (await api.Get($"/api/approvals/record/sales/Shipper/{shipper}")).Text);

        // Unknown and unparseable keys are the data API's record-not-found body.
        foreach (var (entity, segment) in new[] { ("Territory", "NOPE"), ("Territory", "EU/WEST"), ("Shipper", "not-a-uuid"), ("Region", "007") })
        {
            var data = await api.Get($"/api/data/sales/{entity}/{segment.Replace("/", "%2F")}");
            var approvals = await api.Get($"/api/approvals/record/sales/{entity}/{segment.Replace("/", "%2F")}");
            if (segment == "EU/WEST") Assert.Equal(HttpStatusCode.OK, approvals.Status);
            else Assert.Equal((HttpStatusCode.NotFound, data.Text), (approvals.Status, approvals.Text));
        }
    }

    internal static (HttpStatusCode, string) Pair(RecordKeyReply reply) => (reply.Status, reply.Text);
}
