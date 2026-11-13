using System.Data.Common;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Dapper;
using Karu.Data.PostgreSql;
using Karu.Data.Sqlite;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;

namespace Karu.Runtime.Tests;

/// <summary>
/// add-children-and-value-objects group 12.2: the aggregate scenarios once more on the REAL sample (a temp copy of
/// samples/backoffice with the customers feature of design D12, no extension contracts), on SQLite and on PostgreSQL:
/// ui-metadata "Sample customers group" and warehouse metadata unchanged, "Customer with two addresses", "Blocked
/// customer", unchanged collection saves, and an Admin deleting a customer with addresses.
/// </summary>
internal sealed class SampleCustomerHarness : IDisposable
{
    private const string PgVariable = "KARU_POSTGRES_CONNECTION";

    private readonly PgSchema? _schema;
    private readonly string _model;
    private readonly WebApplication _app;
    private readonly Func<DbConnection> _open;

    private SampleCustomerHarness(string model, PgSchema? schema, WebApplication app, Func<DbConnection> open, Uri address)
    {
        (_model, _schema, _app, _open, Address) = (model, schema, app, open, address);
    }

    public Uri Address { get; }

    public static async Task<SampleCustomerHarness> Start(bool postgres, string? model = null, Action<string>? prepare = null,
        IReadOnlyDictionary<string, string>? variables = null, params string[] arguments)
    {
        model ??= TestSupport.CopyBackoffice();
        prepare?.Invoke(model);
        ExtensionFixture.SourcesBeforeBuild(model);
        PgSchema? schema = null;
        try
        {
            Func<DbConnection> open;
            if (postgres)
            {
                schema = new PgSchema();
                TestSupport.MigratePostgres(model, schema.ConnectionString);
                var connection = schema.ConnectionString;
                open = () => new PostgreSqlProvider(connection).Connections.Open();
            }
            else
            {
                TestSupport.Migrate(model);
                open = () => new SqliteProvider(TestSupport.DatabaseOf(model)).Connections.Open();
            }
            var pg = schema?.ConnectionString;
            Func<string, string?> env = n => n switch
            {
                "KARU_MODEL_COMMIT" => RuntimeFactory.Commit,
                PgVariable => pg,
                _ => variables is not null && variables.TryGetValue(n, out var value) ? value : null,
            };
            var app = RuntimeHost.Build(new RuntimeOptions(model, DataSource: postgres ? "postgres" : null),
                TestSupport.Development(["--urls", "http://127.0.0.1:0", .. arguments]), null, env);
            await app.StartAsync();
            var address = new Uri(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First());
            return new(model, schema, app, open, address);
        }
        catch
        {
            schema?.Dispose();
            try { Directory.Delete(Path.GetDirectoryName(model)!, true); } catch (IOException) { }
            throw;
        }
    }

    public Task<HttpClient> Client(string user) => TestSupport.SignIn(new HttpClient { BaseAddress = Address }, user);

    public long Count(string sql)
    {
        using var connection = _open();
        return Convert.ToInt64(connection.ExecuteScalar(sql));
    }

    public List<string> Strings(string sql)
    {
        using var connection = _open();
        return [.. connection.Query<string>(sql)];
    }

    public void Dispose()
    {
        _app.StopAsync().GetAwaiter().GetResult();
        _app.DisposeAsync().AsTask().GetAwaiter().GetResult();
        _schema?.Dispose();
        try { Directory.Delete(Path.GetDirectoryName(_model)!, true); } catch (IOException) { }
    }
}

internal static class SampleCustomerCases
{
    private const string Customers = "/api/data/customers/Customer";

    private static Dictionary<string, object?> Address(string city = "Berlin", string country = "DE", string? line2 = null) => new()
    {
        ["line1"] = "Main St 1", ["line2"] = line2, ["city"] = city, ["postalCode"] = "10115", ["country"] = country,
    };

    private static Dictionary<string, object?> Item(string label, object? address = null, bool? preferred = null, long? id = null)
    {
        var item = new Dictionary<string, object?>();
        if (id is not null) item["id"] = id;
        item["label"] = label;
        item["address"] = address ?? Address();
        if (preferred is not null) item["preferred"] = preferred;
        return item;
    }

    private static Dictionary<string, object?> Customer(string number, string name, params object?[]? addresses)
    {
        var body = new Dictionary<string, object?>
        {
            ["number"] = number, ["name"] = name, ["email"] = $"{number.ToLowerInvariant()}@example.test", ["billing"] = Address(line2: "Flat 2"),
        };
        if (addresses is not null) body["addresses"] = addresses;
        return body;
    }

    private sealed record Reply(int Status, string Body)
    {
        public JsonElement Json => JsonDocument.Parse(Body).RootElement;
        public string[] Errors => [.. Json.GetProperty("errors").EnumerateArray()
            .Select(e => $"{e.GetProperty("field").GetString() ?? "-"}:{e.GetProperty("code").GetString()}")];
        public long Id => Json.GetProperty("id").GetInt64();
        public string[] Labels => [.. Json.GetProperty("addresses").EnumerateArray().Select(a => a.GetProperty("label").GetString()!)];
        public long[] Ids => [.. Json.GetProperty("addresses").EnumerateArray().Select(a => a.GetProperty("id").GetInt64())];
        public string[] Props => [.. Json.EnumerateObject().Select(p => p.Name)];
    }

    private static async Task<Reply> Send(HttpClient client, string method, string path, object? body = null)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), path);
        if (body is not null) request.Content = JsonContent.Create(body);
        using var response = await client.SendAsync(request);
        return new((int)response.StatusCode, await response.Content.ReadAsStringAsync());
    }

    private static async Task Run(bool postgres, Func<SampleCustomerHarness, Task> body)
    {
        using var harness = await SampleCustomerHarness.Start(postgres);
        await body(harness);
    }

    /// <summary>ui-metadata "Sample customers group": a Manager sees Customers between Catalogue and Approvals and the
    /// start route stays the product list; warehouse.dev (no read on customers) keeps the Catalogue group only.</summary>
    public static Task CustomersGroup(bool postgres) => Run(postgres, async h =>
    {
        var manager = await h.Client(TestSupport.Manager);
        var metadata = (await Send(manager, "GET", "/api/metadata")).Json;
        var groups = metadata.GetProperty("navigation").EnumerateArray().ToList();
        Assert.Equal(["Catalogue", "Customers", "Approvals"], groups.Select(g => g.GetProperty("label").GetProperty("text").GetString()));
        var item = Assert.Single(groups[1].GetProperty("items").EnumerateArray());
        Assert.Equal("CustomerList", item.GetProperty("page").GetString());
        Assert.Equal("catalogue/product", metadata.GetProperty("startRoute").GetString());

        var warehouse = await h.Client("warehouse.dev");
        var wh = (await Send(warehouse, "GET", "/api/metadata")).Json;
        Assert.Equal(["Catalogue"], wh.GetProperty("navigation").EnumerateArray().Select(g => g.GetProperty("label").GetProperty("text").GetString()));
        Assert.Equal(["ProductList", "ProductDetail", "karu.MyNotifications"], wh.GetProperty("pages").EnumerateArray().Select(p => p.GetProperty("name").GetString()));
        Assert.Equal(403, (await Send(warehouse, "GET", Customers)).Status);
    });

    /// <summary>"Customer with two addresses" and billing round trip, plus the 422 paths of a value object.</summary>
    public static Task CreateWithAddresses(bool postgres) => Run(postgres, async h =>
    {
        var manager = await h.Client(TestSupport.Manager);
        var created = await Send(manager, "POST", Customers, Customer("C-1", "Acme",
            Item("Home", preferred: true), Item("Office", Address("Hamburg", line2: "3rd floor"))));
        Assert.Equal(201, created.Status);
        Assert.Equal(["Home", "Office"], created.Labels);
        Assert.Equal(2, created.Ids.Length);
        Assert.Equal("Active", created.Json.GetProperty("status").GetString());
        Assert.Equal("Consumer", created.Json.GetProperty("segment").GetString());
        Assert.Equal("""{"line1":"Main St 1","line2":"Flat 2","city":"Berlin","postalCode":"10115","country":"DE"}""",
            created.Json.GetProperty("billing").GetRawText());

        var read = await Send(manager, "GET", $"{Customers}/{created.Id}");
        Assert.Equal(200, read.Status);
        Assert.Equal(created.Json.GetProperty("billing").GetRawText(), read.Json.GetProperty("billing").GetRawText());
        Assert.Equal(["Home", "Office"], read.Labels);
        Assert.Equal("Hamburg", read.Json.GetProperty("addresses")[1].GetProperty("address").GetProperty("city").GetString());
        Assert.Equal(["addresses", "_actions"], read.Props[^2..]);
        Assert.DoesNotContain("_readOnly", read.Props);

        // Stored in the part columns of both tables.
        Assert.Equal(["Berlin"], h.Strings($"SELECT billing_city FROM customers_customer WHERE id = {created.Id}"));
        Assert.Equal(["Hamburg", "Berlin"], h.Strings($"SELECT address_city FROM customers_customer_address WHERE customer_id = {created.Id} ORDER BY id DESC"));

        // List rows carry neither the value nor the collection.
        var list = await Send(manager, "GET", Customers);
        Assert.Equal(200, list.Status);
        foreach (var row in list.Json.GetProperty("items").EnumerateArray())
        {
            Assert.DoesNotContain("addresses", row.EnumerateObject().Select(p => p.Name));
            Assert.DoesNotContain("_readOnly", row.EnumerateObject().Select(p => p.Name));
        }

        // Value object rules: country is exactly two letters, billing is required, a part path is reported.
        var badCountry = await Send(manager, "POST", Customers, Customer("C-2", "Beta", Item("Home", Address(country: "DEU"))));
        Assert.Equal(422, badCountry.Status);
        Assert.Equal(["addresses[0].address.country:maxLength"], badCountry.Errors);
        var noBilling = Customer("C-3", "Gamma");
        noBilling.Remove("billing");
        var missing = await Send(manager, "POST", Customers, noBilling);
        Assert.Equal(422, missing.Status);
        Assert.Contains(missing.Errors, e => e.StartsWith("billing"));
        Assert.Equal(1, h.Count("SELECT count(*) FROM customers_customer"));

        // Child entities have no routes of their own.
        Assert.Equal(404, (await Send(manager, "GET", "/api/data/customers/CustomerAddress")).Status);
    });

    /// <summary>"Blocked customer": BlockCustomer answers 200 with `_readOnly`; adding, changing or removing an address is
    /// 409 `notAvailable` at `addresses`; an unchanged collection still saves; Unblock reopens it.</summary>
    public static Task BlockedCustomer(bool postgres) => Run(postgres, async h =>
    {
        var manager = await h.Client(TestSupport.Manager);
        var created = await Send(manager, "POST", Customers, Customer("C-1", "Acme", Item("Home"), Item("Office", Address("Hamburg"))));
        Assert.Equal(201, created.Status);
        var path = $"{Customers}/{created.Id}";
        var ids = created.Ids;

        var blocked = await Send(manager, "POST", $"/api/command/customers/BlockCustomer/{created.Id}", new { reason = "Fraud check" });
        Assert.Equal(200, blocked.Status);
        Assert.Equal("Blocked", blocked.Json.GetProperty("status").GetString());
        Assert.Equal("Fraud check", blocked.Json.GetProperty("blockReason").GetString());
        Assert.Equal(["addresses"], blocked.Json.GetProperty("_readOnly").EnumerateArray().Select(e => e.GetString()));
        Assert.Equal(["addresses", "_readOnly", "_actions"], blocked.Props[^3..]);
        Assert.Equal(["Home", "Office"], blocked.Labels);

        var read = await Send(manager, "GET", path);
        Assert.Equal(["addresses"], read.Json.GetProperty("_readOnly").EnumerateArray().Select(e => e.GetString()));
        Assert.Equal(["addresses", "_readOnly", "_actions"], read.Props[^3..]);

        object?[] Same() => [Item("Home", id: ids[0]), Item("Office", Address("Hamburg"), id: ids[1])];
        var current = Customer("C-1", "Acme", Same());

        // Unchanged collection: 200 (the array equals what a read returns), other fields still update.
        current["name"] = "Acme Ltd";
        var saved = await Send(manager, "PUT", path, current);
        Assert.True(saved.Status == 200, saved.Body);
        Assert.Equal("Acme Ltd", saved.Json.GetProperty("name").GetString());
        Assert.Equal(["Home", "Office"], saved.Labels);

        // PUT without the key does no child work.
        var bare = Customer("C-1", "Acme Ltd", (object?[]?)null);
        Assert.Equal(200, (await Send(manager, "PUT", path, bare)).Status);

        var added = await Send(manager, "PUT", path, Customer("C-1", "Acme Ltd", [.. Same(), Item("Depot")]));
        Assert.Equal(409, added.Status);
        Assert.Equal(["addresses:notAvailable"], added.Errors);
        var changed = await Send(manager, "PUT", path, Customer("C-1", "Acme Ltd", Item("Home", id: ids[0]), Item("Branch", Address("Hamburg"), id: ids[1])));
        Assert.Equal(409, changed.Status);
        var removed = await Send(manager, "PUT", path, Customer("C-1", "Acme Ltd", Item("Home", id: ids[0])));
        Assert.Equal(409, removed.Status);
        Assert.Equal(["addresses:notAvailable"], removed.Errors);
        Assert.Equal(2, h.Count($"SELECT count(*) FROM customers_customer_address WHERE customer_id = {created.Id} AND deleted_at IS NULL"));
        Assert.Equal(["Home", "Office"], h.Strings($"SELECT label FROM customers_customer_address WHERE customer_id = {created.Id} ORDER BY id"));

        var unblocked = await Send(manager, "POST", $"/api/command/customers/UnblockCustomer/{created.Id}");
        Assert.Equal(200, unblocked.Status);
        Assert.DoesNotContain("_readOnly", unblocked.Props);
        var open = await Send(manager, "PUT", path, Customer("C-1", "Acme Ltd", [.. Same(), Item("Depot")]));
        Assert.Equal(200, open.Status);
        Assert.Equal(["Home", "Office", "Depot"], open.Labels);

        // Only Manager may run the command: a Sales user gets 403 or 404 and the customer stays Active.
        var sales = await h.Client("sales.dev");
        Assert.True((await Send(sales, "POST", $"/api/command/customers/BlockCustomer/{created.Id}", new { reason = "x" })).Status is 403 or 404);
        Assert.Equal(["Active"], h.Strings($"SELECT status FROM customers_customer WHERE id = {created.Id}"));
    });

    /// <summary>admin.dev deletes a customer with addresses: 204, root and live children get the same `deleted_at`.</summary>
    public static Task AdminDeletesCustomerWithAddresses(bool postgres) => Run(postgres, async h =>
    {
        var manager = await h.Client(TestSupport.Manager);
        var admin = await h.Client("admin.dev");
        var created = await Send(manager, "POST", Customers, Customer("C-1", "Acme", Item("Home"), Item("Office"), Item("Depot")));
        Assert.Equal(201, created.Status);
        var other = await Send(manager, "POST", Customers, Customer("C-2", "Beta", Item("Elsewhere")));
        var ids = created.Ids;

        // Depot leaves first and keeps its own stamp.
        var shrunk = await Send(manager, "PUT", $"{Customers}/{created.Id}", Customer("C-1", "Acme", Item("Home", id: ids[0]), Item("Office", id: ids[1])));
        Assert.Equal(200, shrunk.Status);
        var depotBefore = h.Strings($"SELECT CAST(deleted_at AS TEXT) FROM customers_customer_address WHERE id = {ids[2]}").Single();
        Assert.NotNull(depotBefore);
        await Task.Delay(20);

        // Manager has no delete permission on customers.
        Assert.Equal(403, (await Send(manager, "DELETE", $"{Customers}/{created.Id}")).Status);
        Assert.Equal(0, h.Count($"SELECT count(*) FROM customers_customer WHERE id = {created.Id} AND deleted_at IS NOT NULL"));

        Assert.Equal(204, (await Send(admin, "DELETE", $"{Customers}/{created.Id}")).Status);
        var root = h.Strings($"SELECT CAST(deleted_at AS TEXT) FROM customers_customer WHERE id = {created.Id}").Single();
        Assert.NotNull(root);
        Assert.Equal(2, h.Count($"SELECT count(*) FROM customers_customer_address WHERE customer_id = {created.Id} " +
            $"AND deleted_at = (SELECT deleted_at FROM customers_customer WHERE id = {created.Id})"));
        Assert.Equal(0, h.Count($"SELECT count(*) FROM customers_customer_address WHERE customer_id = {created.Id} AND deleted_at IS NULL"));
        Assert.Equal(depotBefore, h.Strings($"SELECT CAST(deleted_at AS TEXT) FROM customers_customer_address WHERE id = {ids[2]}").Single());
        Assert.NotEqual(root, depotBefore);
        Assert.Equal(1, h.Count($"SELECT count(*) FROM customers_customer_address WHERE customer_id = {other.Id} AND deleted_at IS NULL"));
        Assert.Equal(404, (await Send(admin, "GET", $"{Customers}/{created.Id}")).Status);
        // The number and email are free again after a soft delete (unique among live rows only).
        Assert.Equal(201, (await Send(manager, "POST", Customers, Customer("C-1", "Acme again"))).Status);
    });

    /// <summary>ui-metadata "Warehouse metadata" unchanged: warehouse.dev's metadata on the sample equals its metadata on the
    /// sample as of 0003 (no customers feature), byte for byte.</summary>
    public static async Task WarehouseMetadataIsUnchanged()
    {
        string With, Without;
        using (var h = await SampleCustomerHarness.Start(false))
            With = await (await h.Client("warehouse.dev")).GetStringAsync("/api/metadata");
        using (var h = await SampleCustomerHarness.Start(false, TestSupport.CopyBackofficeAt0003()))
            Without = await (await h.Client("warehouse.dev")).GetStringAsync("/api/metadata");
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(With), JsonNode.Parse(Without)), "warehouse.dev metadata changed");
        Assert.DoesNotContain("Customer", With);
    }
}

/// <summary>Group 12.2 on SQLite.</summary>
public sealed class SampleCustomerApiTests
{
    [Fact] public Task Sample_customers_group() => SampleCustomerCases.CustomersGroup(false);
    [Fact] public Task Create_with_addresses() => SampleCustomerCases.CreateWithAddresses(false);
    [Fact] public Task Blocked_customer() => SampleCustomerCases.BlockedCustomer(false);
    [Fact] public Task Admin_deletes_a_customer_with_addresses() => SampleCustomerCases.AdminDeletesCustomerWithAddresses(false);
    [Fact] public Task Warehouse_metadata_is_unchanged() => SampleCustomerCases.WarehouseMetadataIsUnchanged();
}

/// <summary>Group 12.2 on PostgreSQL: the same cases (they must run, not skip).</summary>
public sealed class PostgresSampleCustomerApiTests
{
    [PostgresFact] public Task Sample_customers_group() => SampleCustomerCases.CustomersGroup(true);
    [PostgresFact] public Task Create_with_addresses() => SampleCustomerCases.CreateWithAddresses(true);
    [PostgresFact] public Task Blocked_customer() => SampleCustomerCases.BlockedCustomer(true);
    [PostgresFact] public Task Admin_deletes_a_customer_with_addresses() => SampleCustomerCases.AdminDeletesCustomerWithAddresses(true);
}
