using System.Text.Json;

namespace Karu.Runtime.Tests;

/// <summary>
/// Add-children-and-value-objects group 6.1 (aggregates "Read-only child collections": "Blocked customer", "Unchanged
/// collection still saves", "Flag on the record") over fixtures/customers-aggregate on either provider. The entity-level
/// <c>readonlyWhen</c> winning is checked on a code-built model in Karu.Data.Sqlite.Tests / Karu.Data.PostgreSql.Tests
/// (AggregateCascadeTests), because the fixture's Customer has none.
/// </summary>
internal static class AggregateReadOnlyCases
{
    private const string Customers = "/api/data/customers/Customer";
    private const string Suppliers = "/api/data/procurement/Supplier";

    private static string[] Props(JsonElement element) => [.. element.EnumerateObject().Select(p => p.Name)];

    private static string[] ReadOnly(JsonElement json) =>
        [.. json.GetProperty("_readOnly").EnumerateArray().Select(e => e.GetString()!)];

    private static Task<AggregateReply> Block(AggregateHarness h, long id) =>
        h.Send("block", "POST", $"/api/command/customers/BlockCustomer/{id}", new { reason = "Fraud check" });

    /// <summary>A Blocked customer 'C-4' with Home and Office; returns its id and the address ids.</summary>
    private static async Task<(long Id, long[] Ids)> SeedBlocked(AggregateHarness h)
    {
        var created = await h.Post("create", Customers, AggregateApiCases.Customer("C-4", "Acme",
            AggregateApiCases.Item("Home", preferred: true), AggregateApiCases.Item("Office", AggregateApiCases.Address("Hamburg"))));
        Assert.Equal(201, created.Status);
        var blocked = await Block(h, created.Id);
        Assert.Equal(200, blocked.Status);
        return (created.Id, created.Ids());
    }

    private static object?[] AsRead(AggregateReply read) =>
        [.. read.Addresses.EnumerateArray().Select(a => (object?)JsonSerializer.Deserialize<Dictionary<string, object?>>(a.GetRawText()))];

    private static long Addresses(AggregateHarness h, long id) =>
        h.Count($"SELECT count(*) FROM customers_customer_address WHERE customer_id = {id} AND deleted_at IS NULL");

    /// <summary>"Blocked customer": adding, changing and removing an address are each 409 notAvailable at `addresses`
    /// and nothing changes.</summary>
    public static Task BlockedCustomer(bool postgres) => AggregateApiCases.Run(postgres, async h =>
    {
        var (id, ids) = await SeedBlocked(h);
        var read = await h.Get("read", $"{Customers}/{id}");
        var home = AggregateApiCases.Item("Home", preferred: true, id: ids[0]);
        var office = AggregateApiCases.Item("Office", AggregateApiCases.Address("Hamburg"), id: ids[1]);

        var added = await h.Put("add", $"{Customers}/{id}", AggregateApiCases.Customer("C-4", "Renamed", home, office, AggregateApiCases.Item("Depot")));
        Assert.Equal(409, added.Status);
        Assert.Equal(["addresses:notAvailable"], added.Errors);

        var changed = await h.Put("change", $"{Customers}/{id}", AggregateApiCases.Customer("C-4", "Acme",
            AggregateApiCases.Item("Home (new)", preferred: true, id: ids[0]), office));
        Assert.Equal(409, changed.Status);
        Assert.Equal(["addresses:notAvailable"], changed.Errors);

        var cityChanged = await h.Put("city", $"{Customers}/{id}", AggregateApiCases.Customer("C-4", "Acme",
            home, AggregateApiCases.Item("Office", AggregateApiCases.Address("Kiel"), id: ids[1])));
        Assert.Equal(409, cityChanged.Status);

        var removed = await h.Put("remove", $"{Customers}/{id}", AggregateApiCases.Customer("C-4", "Acme", home));
        Assert.Equal(409, removed.Status);
        var emptied = await h.Put("empty", $"{Customers}/{id}", AggregateApiCases.Customer("C-4", "Acme", []));
        Assert.Equal(409, emptied.Status);
        var badItem = await h.Put("invalid", $"{Customers}/{id}", AggregateApiCases.Customer("C-4", "Acme", home, AggregateApiCases.Item("")));
        Assert.Equal(409, badItem.Status);

        // Nothing changed: not the root, not the children.
        var after = await h.Get("after", $"{Customers}/{id}");
        Assert.Equal("Acme", after.Json.GetProperty("name").GetString());
        Assert.Equal(read.Addresses.GetRawText(), after.Addresses.GetRawText());
        Assert.Equal(2, Addresses(h, id));
        Assert.Equal(0, h.Count("SELECT count(*) FROM customers_customer_address WHERE deleted_at IS NOT NULL"));
    });

    /// <summary>The exact message names the collection label, the root label and its display.</summary>
    public static Task BlockedMessage(bool postgres) => AggregateApiCases.Run(postgres, async h =>
    {
        var (id, ids) = await SeedBlocked(h);
        var reply = await h.Put("add", $"{Customers}/{id}", AggregateApiCases.Customer("C-4", "Acme"));
        Assert.Equal(409, reply.Status);
        Assert.Equal("Addresses of Customer Acme cannot be changed now.", reply.Message());
        Assert.Equal(2, ids.Length);
    });

    /// <summary>"Unchanged collection still saves": the root changes, the collection is sent exactly as read (ids included).</summary>
    public static Task UnchangedCollectionStillSaves(bool postgres) => AggregateApiCases.Run(postgres, async h =>
    {
        var (id, ids) = await SeedBlocked(h);
        var read = await h.Get("read", $"{Customers}/{id}");
        var body = AggregateApiCases.Customer("C-4", "Acme Ltd");
        body["addresses"] = AsRead(read);
        var saved = await h.Put("save", $"{Customers}/{id}", body);
        Assert.Equal(200, saved.Status);
        Assert.Equal("Acme Ltd", saved.Json.GetProperty("name").GetString());
        Assert.Equal(ids, saved.Ids());
        Assert.Equal(read.Addresses.GetRawText(), saved.Addresses.GetRawText());
        Assert.Equal(["addresses"], ReadOnly(saved.Json));
        Assert.Equal(2, Addresses(h, id));
    });

    /// <summary>A PUT without the `addresses` key on a Blocked customer is 200 and leaves the children alone.</summary>
    public static Task PutWithoutTheKeyIsAccepted(bool postgres) => AggregateApiCases.Run(postgres, async h =>
    {
        var (id, ids) = await SeedBlocked(h);
        var saved = await h.Put("save", $"{Customers}/{id}", AggregateApiCases.Customer("C-4", "Acme Ltd", null));
        Assert.Equal(200, saved.Status);
        Assert.Equal("Acme Ltd", saved.Json.GetProperty("name").GetString());
        Assert.Equal(ids, saved.Ids());
        Assert.Equal(2, Addresses(h, id));
    });

    /// <summary>Unblocking lifts the restriction: the same change is then accepted.</summary>
    public static Task UnblockedCustomerSavesChildren(bool postgres) => AggregateApiCases.Run(postgres, async h =>
    {
        var (id, _) = await SeedBlocked(h);
        var unblocked = await h.Send("unblock", "POST", $"/api/command/customers/UnblockCustomer/{id}");
        Assert.Equal(200, unblocked.Status);
        Assert.DoesNotContain("_readOnly", Props(unblocked.Json));
        var saved = await h.Put("save", $"{Customers}/{id}", AggregateApiCases.Customer("C-4", "Acme", AggregateApiCases.Item("Only")));
        Assert.Equal(200, saved.Status);
        Assert.Equal(["Only"], saved.Labels());
    });

    /// <summary>"Flag on the record": `_readOnly` sits after the collection and before `_actions` on read-one, update and
    /// command responses of a Blocked customer; an Active customer, a create response, list rows and an entity without
    /// children carry no key.</summary>
    public static Task FlagOnTheRecord(bool postgres) => AggregateApiCases.Run(postgres, async h =>
    {
        var created = await h.Post("create", Customers, AggregateApiCases.Customer("C-4", "Acme", AggregateApiCases.Item("Home")));
        Assert.Equal(201, created.Status);
        Assert.DoesNotContain("_readOnly", Props(created.Json));
        var active = await h.Get("active", $"{Customers}/{created.Id}");
        Assert.DoesNotContain("_readOnly", Props(active.Json));

        var blocked = await Block(h, created.Id);
        Assert.Equal(200, blocked.Status);
        Assert.Equal(["addresses"], ReadOnly(blocked.Json));
        var props = Props(blocked.Json);
        Assert.Equal(["addresses", "_readOnly", "_actions"], props[^3..]);

        var read = await h.Get("read", $"{Customers}/{created.Id}");
        Assert.Equal(["addresses"], ReadOnly(read.Json));
        Assert.Equal(["addresses", "_readOnly", "_actions"], Props(read.Json)[^3..]);

        var put = await h.Put("put", $"{Customers}/{created.Id}", AggregateApiCases.Customer("C-4", "Acme", null));
        Assert.Equal(["addresses"], ReadOnly(put.Json));

        var list = await h.Get("list", Customers);
        foreach (var row in list.Json.GetProperty("items").EnumerateArray()) Assert.DoesNotContain("_readOnly", Props(row));

        var supplier = await h.Post("supplier", Suppliers, AggregateApiCases.Supplier("Fabrikam", AggregateApiCases.Contact("A")));
        Assert.Equal(201, supplier.Status);
        Assert.DoesNotContain("_readOnly", Props((await h.Get("supplierRead", $"{Suppliers}/{supplier.Id}")).Json));
    });
}

/// <summary>Group 6.1 on SQLite.</summary>
public sealed class AggregateReadOnlyApiTests
{
    [Fact] public Task Blocked_customer() => AggregateReadOnlyCases.BlockedCustomer(false);
    [Fact] public Task Blocked_message_names_the_collection_and_the_customer() => AggregateReadOnlyCases.BlockedMessage(false);
    [Fact] public Task Unchanged_collection_still_saves() => AggregateReadOnlyCases.UnchangedCollectionStillSaves(false);
    [Fact] public Task Put_without_the_key_on_a_blocked_customer_is_accepted() => AggregateReadOnlyCases.PutWithoutTheKeyIsAccepted(false);
    [Fact] public Task Unblocking_lifts_the_restriction() => AggregateReadOnlyCases.UnblockedCustomerSavesChildren(false);
    [Fact] public Task Flag_on_the_record() => AggregateReadOnlyCases.FlagOnTheRecord(false);
}

/// <summary>Group 6.1 on PostgreSQL: the same cases.</summary>
public sealed class PostgresAggregateReadOnlyApiTests
{
    [PostgresFact] public Task Blocked_customer() => AggregateReadOnlyCases.BlockedCustomer(true);
    [PostgresFact] public Task Blocked_message_names_the_collection_and_the_customer() => AggregateReadOnlyCases.BlockedMessage(true);
    [PostgresFact] public Task Unchanged_collection_still_saves() => AggregateReadOnlyCases.UnchangedCollectionStillSaves(true);
    [PostgresFact] public Task Put_without_the_key_on_a_blocked_customer_is_accepted() => AggregateReadOnlyCases.PutWithoutTheKeyIsAccepted(true);
    [PostgresFact] public Task Unblocking_lifts_the_restriction() => AggregateReadOnlyCases.UnblockedCustomerSavesChildren(true);
    [PostgresFact] public Task Flag_on_the_record() => AggregateReadOnlyCases.FlagOnTheRecord(true);
}
