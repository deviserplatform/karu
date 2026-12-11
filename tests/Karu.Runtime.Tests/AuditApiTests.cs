using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dapper;
using Karu.Data.Sqlite;

namespace Karu.Runtime.Tests;

/// <summary>
/// add-conditions-audit-row-filter group 11 over HTTP: the audit trail of fixtures/customers-aggregate (root and children,
/// cascade, command, refused update) on either provider, and of fixtures/events (subscriber writes and their cause chain).
/// The runtime always gives the services its platform context, so the trail is on without any model change.
/// </summary>
internal static class AuditApiCases
{
    private const string Customers = "/api/data/customers/Customer";
    private const string Admin = "admin.dev";

    // Entry ids are shown as their position (1-based) so the lines hold on either provider.
    internal const string EntriesSql =
        "SELECT t.qualified_name || '#' || CAST(e.record_key AS TEXT) || ' ' || e.action || ' ' || COALESCE(e.command_name, '-') || ' ' || e.actor_kind || ' cause=' || " +
        "CASE WHEN e.cause_entry_id IS NULL THEN '-' ELSE CAST((SELECT count(*) FROM karu_audit_entry x WHERE x.id <= e.cause_entry_id) AS TEXT) END " +
        "FROM karu_audit_entry e JOIN karu_entity_type t ON t.id = e.entity_type_id ORDER BY e.id";

    internal const string ChangesSql =
        "SELECT CAST((SELECT count(*) FROM karu_audit_entry x WHERE x.id <= c.entry_id) AS TEXT) || ' ' || c.field_name || ': ' || COALESCE(c.old_value, 'null') || ' -> ' || COALESCE(c.new_value, 'null') " +
        "FROM karu_audit_change c ORDER BY c.id";

    private static Dictionary<string, object?> Body(string number, string name, params object?[] addresses)
    {
        var body = AggregateApiCases.Customer(number, name, addresses);
        body["segment"] = "Consumer";
        return body;
    }

    /// <summary>Create with two addresses; a PUT that renames the customer, changes one address, removes one and adds one;
    /// a command; a refused PUT (409, the addresses are read-only while Blocked); and a delete with its cascade.</summary>
    public static Task CustomerTrail(bool postgres) => AggregateApiCases.Run(postgres, async h =>
    {
        var created = await h.Post("create", Customers, Body("C-4", "Acme", AggregateApiCases.Item("Home"), AggregateApiCases.Item("Office")));
        Assert.Equal(201, created.Status);
        var ids = created.Ids();
        var put = await h.Put("update", $"{Customers}/{created.Id}", Body("C-4", "Acme Ltd",
            AggregateApiCases.Item("Head office", id: ids[0]), AggregateApiCases.Item("Depot", AggregateApiCases.Address("Bremen"))));
        Assert.Equal(200, put.Status);
        var block = await h.Send("block", "POST", $"/api/command/customers/BlockCustomer/{created.Id}", new { reason = "Chargeback" });
        Assert.Equal(200, block.Status);

        var entriesBefore = h.Count("SELECT count(*) FROM karu_audit_entry");
        var refused = await h.Put("refused", $"{Customers}/{created.Id}", Body("C-4", "Acme Ltd", AggregateApiCases.Item("Elsewhere", id: ids[0])));
        Assert.Equal(409, refused.Status);
        Assert.Equal(entriesBefore, h.Count("SELECT count(*) FROM karu_audit_entry")); // "Refused update": nothing new

        Assert.Equal(200, (await h.Send("unblock", "POST", $"/api/command/customers/UnblockCustomer/{created.Id}", new { })).Status);
        Assert.Equal(204, (await h.Send("delete", "DELETE", $"{Customers}/{created.Id}")).Status);

        Assert.Equal(
        [
            "Customers.Customer#1 Created - User cause=-",
            "Customers.CustomerAddress#1 Created - User cause=1",
            "Customers.CustomerAddress#2 Created - User cause=1",
            "Customers.Customer#1 Updated - User cause=-",
            "Customers.CustomerAddress#2 Deleted - User cause=4",
            "Customers.CustomerAddress#1 Updated - User cause=4",
            "Customers.CustomerAddress#3 Created - User cause=4",
            "Customers.Customer#1 Command Customers.BlockCustomer User cause=-",
            "Customers.Customer#1 Command Customers.UnblockCustomer User cause=-",
            "Customers.Customer#1 Deleted - User cause=-",
            "Customers.CustomerAddress#1 Deleted - User cause=10",
            "Customers.CustomerAddress#3 Deleted - User cause=10",
        ], h.Strings(EntriesSql));

        var changes = h.Strings(ChangesSql);
        Assert.Equal(
        [
            "1 number: null -> \"C-4\"", "1 name: null -> \"Acme\"", "1 email: null -> \"c-4@example.test\"", "1 segment: null -> \"Consumer\"",
            "1 billing.line1: null -> \"Main St 1\"", "1 billing.city: null -> \"Berlin\"", "1 billing.postalCode: null -> \"10115\"", "1 billing.country: null -> \"DE\"",
            "1 status: null -> \"Active\"",
        ], changes.Where(c => c.StartsWith("1 ")));
        Assert.Contains("4 name: \"Acme\" -> \"Acme Ltd\"", changes);
        Assert.Equal(1, changes.Count(c => c.StartsWith("4 ")));
        Assert.Contains("6 label: \"Home\" -> \"Head office\"", changes);
        Assert.Equal(1, changes.Count(c => c.StartsWith("6 ")));
        Assert.Contains("7 label: null -> \"Depot\"", changes);
        Assert.Contains("7 address.city: null -> \"Bremen\"", changes);
        Assert.Equal(["8 status: \"Active\" -> \"Blocked\"", "8 blockReason: null -> \"Chargeback\""], changes.Where(c => c.StartsWith("8 ")));
        Assert.DoesNotContain(changes, c => c.Contains(" id: ") || c.Contains("deletedAt") || c.Contains(" customer: ") || c.Contains(" billing: "));
        Assert.DoesNotContain(changes, c => c.StartsWith("5 ") || c.StartsWith("10 ") || c.StartsWith("11 ") || c.StartsWith("12 "));

        // The signed-in admin is the actor of every entry; the trail created no user.
        Assert.Equal(1, h.Count("SELECT count(*) FROM karu_user"));
        Assert.Equal(12, h.Count("SELECT count(*) FROM karu_audit_entry WHERE actor_kind = 'User' AND actor_id = (SELECT id FROM karu_user)"));
    }, Admin);
}

/// <summary>Group 11 over fixtures/customers-aggregate on SQLite.</summary>
public sealed class AuditApiTests
{
    [Fact] public Task Customer_trail_over_http() => AuditApiCases.CustomerTrail(false);
}

/// <summary>Group 11 over fixtures/customers-aggregate on PostgreSQL: the same lines.</summary>
public sealed class PostgresAuditApiTests
{
    [PostgresFact] public Task Customer_trail_over_http() => AuditApiCases.CustomerTrail(true);
}

/// <summary>Group 11 over fixtures/events: a reprice command, its subscriber's PriceChange (cause = the command's entry),
/// a refusing subscriber (nothing written) and the nested create chain Product → Tag → Note.</summary>
public sealed class AuditEventApiTests(EventRuntimeFactory factory) : IClassFixture<EventRuntimeFactory>
{
    private const string Data = "/api/data/catalogue";

    private List<string> Strings(string sql)
    {
        using var connection = new SqliteProvider(TestSupport.DatabaseOf(factory.ModelFolder)).Connections.Open();
        return [.. connection.Query<string>(sql)];
    }

    private static async Task<long> Create(HttpClient client, string sku, decimal price)
    {
        using var r = await client.PostAsJsonAsync($"{Data}/Product", new { sku, name = "OLED", price });
        Assert.True(r.StatusCode == HttpStatusCode.Created, $"{(int)r.StatusCode} {await r.Content.ReadAsStringAsync()}");
        return JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.GetProperty("id").GetInt64();
    }

    private string[] Trail() => [.. Strings(AuditApiCases.EntriesSql)];

    [Fact]
    public async Task Subscriber_write_is_caused_by_the_command_and_a_refusal_leaves_no_entry()
    {
        var client = factory.CreateClient();
        var id = await Create(client, "AU-1", 100.00m);
        var before = Trail().Length;

        using var ok = await client.PostAsJsonAsync($"/api/command/catalogue/RepriceProduct/{id}", new { percent = 10 });
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        var afterReprice = Trail();
        // A caller without a persisted user: the command and its subscriber's write are both Unidentified (System is
        // reserved for approval completions; audit-trail spec, Actors).
        var entries = afterReprice.Skip(before).ToArray();
        Assert.Equal(2, entries.Length);
        var commandPosition = before + 1;
        Assert.Equal($"Catalogue.Product#{id} Command Catalogue.RepriceProduct Unidentified cause=-", entries[0]);
        Assert.Equal($"Catalogue.PriceChange#1 Created - Unidentified cause={commandPosition}", entries[1]);
        Assert.Equal(0, Strings("SELECT CAST(count(*) AS TEXT) FROM karu_user").Select(int.Parse).Single());
        var changes = Strings(AuditApiCases.ChangesSql).Where(c => c.StartsWith($"{commandPosition} ")).ToArray();
        Assert.Equal([$"{commandPosition} price: \"100.00\" -> \"110.00\""], changes);

        using var refused = await client.PostAsJsonAsync($"/api/command/catalogue/FreezePrice/{id}", new { percent = 10 });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, refused.StatusCode);
        Assert.Equal(afterReprice, Trail());
    }

    [Fact]
    public async Task Nested_subscriber_writes_chain_their_causes()
    {
        var client = factory.CreateClient();
        var before = Trail().Length;
        var id = await Create(client, "AU-2", 100.00m);

        var entries = Trail().Skip(before).ToArray();
        var product = before + 1;
        Assert.Equal(
        [
            $"Catalogue.Product#{id} Created Catalogue.CreateProduct Unidentified cause=-",
            $"Catalogue.Tag#{entries[1].Split('#')[1].Split(' ')[0]} Created Catalogue.CreateTag Unidentified cause={product}",
            $"Catalogue.Note#{entries[2].Split('#')[1].Split(' ')[0]} Created - Unidentified cause={product + 1}",
        ], entries);
    }
}
