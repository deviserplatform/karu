using System.Data.Common;
using System.Net.Http.Json;
using System.Text.Json;
using Dapper;
using Karu.Data.PostgreSql;
using Karu.Data.Sqlite;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Karu.Runtime.Tests;

/// <summary>Runtime over a temp copy of fixtures/customers-aggregate (SQLite, Development).</summary>
public sealed class AggregateRuntimeFactory() : LoggingRuntimeFactory("customers-aggregate", ExtensionFixture.SourcesBeforeBuild);

/// <summary>Runtime over a temp copy of fixtures/customers-aggregate whose <c>postgres</c> data source reads a per-test
/// connection variable, migrated into a fresh schema and started with <c>--datasource postgres</c>.</summary>
public sealed class PgAggregateRuntimeFactory : WebApplicationFactory<Program>
{
    private readonly PgSchema _schema;

    public string ModelFolder { get; }
    public string ConnectionString => _schema.ConnectionString;

    public PgAggregateRuntimeFactory()
    {
        var variable = TestSupport.NewConnectionVariable();
        ModelFolder = TestSupport.CopyFixture("customers-aggregate", m =>
        {
            var file = Path.Combine(m, "infra", "datasources.yaml");
            var text = File.ReadAllText(file);
            Assert.Contains("KARU_POSTGRES_CONNECTION", text);
            File.WriteAllText(file, text.Replace("KARU_POSTGRES_CONNECTION", variable));
            ExtensionFixture.SourcesBeforeBuild(m);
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

/// <summary>One response of the aggregate cases.</summary>
internal sealed record AggregateReply(string Name, int Status, string Body)
{
    public JsonElement Json => JsonDocument.Parse(Body).RootElement;

    /// <summary>Every error as <c>field:code</c> (field <c>-</c> when null), in response order.</summary>
    public string[] Errors => [.. Json.GetProperty("errors").EnumerateArray()
        .Select(e => $"{e.GetProperty("field").GetString() ?? "-"}:{e.GetProperty("code").GetString()}")];

    public string Message(int index = 0) => Json.GetProperty("errors")[index].GetProperty("message").GetString()!;

    public JsonElement Addresses => Json.GetProperty("addresses");

    public string[] Labels(string collection = "addresses") =>
        [.. Json.GetProperty(collection).EnumerateArray().Select(a => a.GetProperty("label").GetString()!)];

    public long[] Ids(string collection = "addresses") =>
        [.. Json.GetProperty(collection).EnumerateArray().Select(a => a.GetProperty("id").GetInt64())];

    public long Id => Json.GetProperty("id").GetInt64();
}

/// <summary>The runtime of one provider, an HTTP client signed in as the manager, and read access to its database.</summary>
internal sealed class AggregateHarness : IDisposable
{
    private readonly IDisposable _factory;
    private readonly Func<DbConnection> _open;

    private AggregateHarness(IDisposable factory, HttpClient client, Func<DbConnection> open, bool postgres)
    {
        (_factory, Client, _open, Postgres) = (factory, client, open, postgres);
    }

    public HttpClient Client { get; }
    public bool Postgres { get; }
    public List<AggregateReply> Log { get; } = [];

    public static AggregateHarness Start(bool postgres, string user = TestSupport.Manager)
    {
        if (postgres)
        {
            var factory = new PgAggregateRuntimeFactory();
            return new(factory, factory.SignedInClient(user), () => new PostgreSqlProvider(factory.ConnectionString).Connections.Open(), true);
        }
        var sqlite = new AggregateRuntimeFactory();
        return new(sqlite, sqlite.SignedInClient(user),
            () => new SqliteProvider(TestSupport.DatabaseOf(sqlite.ModelFolder)).Connections.Open(), false);
    }

    public async Task<AggregateReply> Send(string name, string method, string path, object? body = null)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), path);
        if (body is not null) request.Content = JsonContent.Create(body);
        using var response = await Client.SendAsync(request);
        var reply = new AggregateReply(name, (int)response.StatusCode, await response.Content.ReadAsStringAsync());
        Log.Add(reply);
        return reply;
    }

    public Task<AggregateReply> Get(string name, string path) => Send(name, "GET", path);
    public Task<AggregateReply> Post(string name, string path, object body) => Send(name, "POST", path, body);
    public Task<AggregateReply> Put(string name, string path, object body) => Send(name, "PUT", path, body);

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
        Client.Dispose();
        _factory.Dispose();
    }
}

/// <summary>
/// The shared cases of add-children-and-value-objects group 5 (aggregates "Read", "Create", "Update", "One transaction
/// for root and children", "Same results on every provider"): each runs against SQLite or PostgreSQL through the HTTP
/// API over fixtures/customers-aggregate and checks the responses and the stored rows.
/// </summary>
internal static class AggregateApiCases
{
    private const string Customers = "/api/data/customers/Customer";
    private const string Suppliers = "/api/data/procurement/Supplier";

    public static Dictionary<string, object?> Address(string city = "Berlin", string country = "DE") => new()
    {
        ["line1"] = "Main St 1", ["line2"] = null, ["city"] = city, ["postalCode"] = "10115", ["country"] = country,
    };

    public static Dictionary<string, object?> Item(string label, object? address = null, bool? preferred = null, long? id = null)
    {
        var item = new Dictionary<string, object?>();
        if (id is not null) item["id"] = id;
        item["label"] = label;
        item["address"] = address ?? Address();
        if (preferred is not null) item["preferred"] = preferred;
        return item;
    }

    public static Dictionary<string, object?> Customer(string number, string name, params object?[]? addresses)
    {
        var body = new Dictionary<string, object?>
        {
            ["number"] = number, ["name"] = name, ["email"] = $"{number.ToLowerInvariant()}@example.test", ["billing"] = Address(),
        };
        if (addresses is not null) body["addresses"] = addresses;
        return body;
    }

    public static Dictionary<string, object?> Contact(string label, string? email = null, int? rank = null, long? region = null, long? id = null)
    {
        var item = new Dictionary<string, object?>();
        if (id is not null) item["id"] = id;
        item["label"] = label;
        if (email is not null) item["email"] = email;
        if (rank is not null) item["rank"] = rank;
        if (region is not null) item["region"] = region;
        return item;
    }

    public static Dictionary<string, object?> Supplier(string name, params object?[]? contacts)
    {
        var body = new Dictionary<string, object?> { ["name"] = name };
        if (contacts is not null) body["contacts"] = contacts;
        return body;
    }

    public static async Task Run(bool postgres, Func<AggregateHarness, Task> body, string user = TestSupport.Manager)
    {
        using var harness = AggregateHarness.Start(postgres, user);
        await body(harness);
    }

    private static string[] Props(JsonElement element) => [.. element.EnumerateObject().Select(p => p.Name)];

    // ---- 5.1 Read ------------------------------------------------------------------------------------------------

    /// <summary>"Customer with two addresses", "List rows without collections", "Read a root with its children", and the
    /// soft-deleted address a read leaves out.</summary>
    public static Task ReadRootWithChildren(bool postgres) => Run(postgres, async h =>
    {
        var created = await h.Post("create", Customers, Customer("C-4", "Acme",
            Item("Home", preferred: true), Item("Office", Address("Hamburg")), Item("Depot", Address("Bremen"))));
        Assert.Equal(201, created.Status);
        var id = created.Id;

        // Remove Depot: it is soft-deleted and the read leaves it out.
        var kept = created.Json.GetProperty("addresses").EnumerateArray().Take(2).Select(a => JsonSerializer.Deserialize<Dictionary<string, object?>>(a.GetRawText())!).ToList();
        var shrunk = await h.Put("shrink", $"{Customers}/{id}", Customer("C-4", "Acme", kept.Cast<object?>().ToArray()));
        Assert.Equal(200, shrunk.Status);
        Assert.Equal(1, h.Count($"SELECT count(*) FROM customers_customer_address WHERE label = 'Depot' AND deleted_at IS NOT NULL"));

        var read = await h.Get("read", $"{Customers}/{id}");
        Assert.Equal(200, read.Status);
        Assert.Equal(["Home", "Office"], read.Labels());
        var ids = read.Ids();
        Assert.Equal(ids.Order(), ids);
        foreach (var address in read.Addresses.EnumerateArray())
        {
            // Record JSON without the owner: id, the fields in declaration order, and no `customer` key.
            Assert.Equal(["id", "label", "address", "preferred"], Props(address));
            Assert.Equal(["line1", "line2", "city", "postalCode", "country"], Props(address.GetProperty("address")));
        }
        Assert.Equal("""{"id":%ID%,"label":"Home","address":{"line1":"Main St 1","line2":null,"city":"Berlin","postalCode":"10115","country":"DE"},"preferred":true}"""
            .Replace("%ID%", ids[0].ToString()), read.Addresses[0].GetRawText());
        // The collection sits after the fields and before the actions, which stay last.
        var props = Props(read.Json);
        Assert.Equal("_actions", props[^1]);
        Assert.Equal("addresses", props[^2]);
        Assert.Equal(read.Addresses.GetRawText(), shrunk.Addresses.GetRawText());

        // A customer created without the key reads with an empty collection.
        var bare = await h.Post("createBare", Customers, Customer("C-5", "Beta", null));
        Assert.Equal(201, bare.Status);
        Assert.Empty(bare.Addresses.EnumerateArray());

        // List rows never carry collections.
        var list = await h.Get("list", Customers);
        Assert.Equal(200, list.Status);
        Assert.Equal(2, list.Json.GetProperty("items").GetArrayLength());
        foreach (var row in list.Json.GetProperty("items").EnumerateArray()) Assert.DoesNotContain("addresses", Props(row));
        Assert.Equal(404, (await h.Get("missing", $"{Customers}/999")).Status);
    });

    /// <summary>"Direct read of a child": every data, list and lookup route of a child answers 404 naming the child and
    /// its root, before the permission check.</summary>
    public static Task DirectChildRoutes(bool postgres) => Run(postgres, async h =>
    {
        const string body = """{"errors":[{"field":null,"code":"notFound","message":"customers/CustomerAddress is read through customers/Customer."}]}""";
        const string data = "/api/data/customers/CustomerAddress";
        var routes = new (string Method, string Path, object? Body)[]
        {
            ("GET", $"{data}/1", null), ("GET", data, null), ("POST", data, Item("Home")), ("PUT", $"{data}/1", Item("Home")),
            ("DELETE", $"{data}/1", null), ("GET", "/api/lookup/customers/CustomerAddress", null),
        };
        foreach (var (method, path, content) in routes)
        {
            var reply = await h.Send($"{method} {path}", method, path, content);
            Assert.Equal(404, reply.Status);
            Assert.Equal(body, reply.Body);
        }
        // The root's own routes are untouched, and the child's rows exist only through the root.
        Assert.Equal(200, (await h.Get("root", Customers)).Status);
        Assert.Equal(404, (await h.Get("noSuchEntity", "/api/data/customers/Nothing/1")).Status);
    });

    /// <summary>A caller without any permission on the root still gets the 404 of a child route (not 403).</summary>
    public static Task DirectChildRoutesBeforePermissions(bool postgres) => Run(postgres, async h =>
    {
        var reply = await h.Get("child", "/api/data/customers/CustomerAddress/1");
        Assert.Equal(404, reply.Status);
        Assert.Equal("customers/CustomerAddress is read through customers/Customer.", reply.Message());
    }, "sales.dev");

    // ---- 5.2 Create ----------------------------------------------------------------------------------------------

    /// <summary>"Customer and two addresses": 201 with both addresses and new ids in posted order.</summary>
    public static Task CreateWithAddresses(bool postgres) => Run(postgres, async h =>
    {
        var created = await h.Post("create", Customers, Customer("C-1", "Acme", Item("Home", preferred: true), Item("Office", Address("Hamburg"))));
        Assert.Equal(201, created.Status);
        Assert.Equal(["Home", "Office"], created.Labels());
        var ids = created.Ids();
        Assert.Equal(2, ids.Distinct().Count());
        Assert.True(ids[0] < ids[1]);
        Assert.Equal("Hamburg", created.Addresses[1].GetProperty("address").GetProperty("city").GetString());
        Assert.Equal(2, h.Count($"SELECT count(*) FROM customers_customer_address WHERE customer_id = {created.Id} AND deleted_at IS NULL"));
        Assert.Equal(created.Addresses.GetRawText(), (await h.Get("read", $"{Customers}/{created.Id}")).Addresses.GetRawText());
    });

    /// <summary>"Invalid child" and the other create refusals: every error is returned in collection order, and nothing is stored.</summary>
    public static Task CreateRefusals(bool postgres) => Run(postgres, async h =>
    {
        async Task Refused(string name, object body, params string[] errors)
        {
            var reply = await h.Post(name, Customers, body);
            Assert.Equal(422, reply.Status);
            Assert.Equal(errors, reply.Errors);
            Assert.Equal(0, h.Count("SELECT count(*) FROM customers_customer"));
            Assert.Equal(0, h.Count("SELECT count(*) FROM customers_customer_address"));
        }

        var noLabel = Item("x");
        noLabel.Remove("label");
        await Refused("secondWithoutLabel", Customer("C-1", "Acme", Item("Home"), noLabel), "addresses[1].label:required");

        var badCity = Item("Office", Address());
        ((Dictionary<string, object?>)badCity["address"]!).Remove("city");
        var rootAndChildren = Customer("C-1", "Acme", noLabel, badCity);
        rootAndChildren.Remove("name");
        // Root field errors first, then the collection in order: items in array order, fields in field order.
        await Refused("everyError", rootAndChildren, "name:required", "addresses[0].label:required", "addresses[1].address.city:required");

        // An item with an id is readOnly (the spec's message of every generated field).
        await Refused("itemWithId", Customer("C-1", "Acme", Item("Home", id: 7)), "addresses[0].id:readOnly");

        // A non-array collection, a non-object item, an unknown item key, an item field of the wrong type.
        var notArray = Customer("C-1", "Acme", null);
        notArray["addresses"] = "Main St";
        await Refused("notArray", notArray, "addresses:type");
        Assert.Equal("Addresses must be a list of records.", (await h.Post("notArrayMessage", Customers, notArray)).Message());
        var nullCollection = Customer("C-1", "Acme", null);
        nullCollection["addresses"] = null;
        await Refused("nullCollection", nullCollection, "addresses:type");
        await Refused("itemNotObject", Customer("C-1", "Acme", "Home"), "addresses[0]:type");
        var unknown = Item("Home");
        unknown["zip"] = "1";
        await Refused("unknownItemKey", Customer("C-1", "Acme", unknown), "addresses[0].zip:unknownField");
        var ownerKey = Item("Home");
        ownerKey["customer"] = 1;
        await Refused("ownerKey", Customer("C-1", "Acme", ownerKey), "addresses[0].customer:unknownField");
        var wrongType = Item("Home");
        wrongType["preferred"] = "yes";
        await Refused("itemFieldType", Customer("C-1", "Acme", wrongType), "addresses[0].preferred:type");
        var longLabel = Item(new string('x', 41));
        await Refused("itemLongLabel", Customer("C-1", "Acme", Item("Home"), longLabel), "addresses[1].label:maxLength");
        Assert.Equal(0, h.Count("SELECT count(*) FROM customers_customer"));

        // A root error alone still stores no child; a customer that is fine afterwards is not blocked by earlier attempts.
        var ok = await h.Post("afterRefusals", Customers, Customer("C-1", "Acme", Item("Home")));
        Assert.Equal(201, ok.Status);
    });

    /// <summary>A child unique violation at its path, with the root rolled back; a child reference that does not exist.</summary>
    public static Task CreateUniqueAndReferences(bool postgres) => Run(postgres, async h =>
    {
        var duplicate = await h.Post("duplicateLabel", Suppliers, Supplier("Northwind", Contact("A"), Contact("B"), Contact("A")));
        Assert.Equal(422, duplicate.Status);
        Assert.Equal(["contacts[2].label:unique"], duplicate.Errors);
        Assert.Equal("Label is already used.", duplicate.Message());
        Assert.Equal(0, h.Count("SELECT count(*) FROM procurement_supplier"));
        Assert.Equal(0, h.Count("SELECT count(*) FROM procurement_supplier_contact"));
        Assert.Equal(0, h.Count("SELECT count(*) FROM karu_approval_request"));

        var first = await h.Post("first", Suppliers, Supplier("Northwind", Contact("A"), Contact("B")));
        Assert.Equal(201, first.Status);
        // The same label on another supplier violates the child's unique column at its index.
        var other = await h.Post("sameLabelElsewhere", Suppliers, Supplier("Contoso", Contact("C"), Contact("B")));
        Assert.Equal(422, other.Status);
        Assert.Equal(["contacts[1].label:unique"], other.Errors);
        Assert.Equal(1, h.Count("SELECT count(*) FROM procurement_supplier"));
        Assert.Equal(2, h.Count("SELECT count(*) FROM procurement_supplier_contact"));

        // A reference in an item must name a live record, and reads back with its display text.
        var missing = await h.Post("missingRegion", Suppliers, Supplier("Fabrikam", Contact("R", region: 999)));
        Assert.Equal(422, missing.Status);
        Assert.Equal(["contacts[0].region:reference"], missing.Errors);
        Assert.Equal("Region 999 does not exist.", missing.Message());
        var region = await h.Post("region", "/api/data/procurement/Region", new { name = "North" });
        Assert.Equal(201, region.Status);
        var withRegion = await h.Post("withRegion", Suppliers, Supplier("Fabrikam", Contact("R", region: region.Id, rank: 3)));
        Assert.Equal(201, withRegion.Status);
        var contact = withRegion.Json.GetProperty("contacts")[0];
        Assert.Equal(["id", "label", "email", "rank", "region"], Props(contact));
        Assert.Equal($$"""{"id":{{region.Id}},"display":"North"}""", contact.GetProperty("region").GetRawText());
        Assert.Equal(3, contact.GetProperty("rank").GetInt32());
        var tooHigh = await h.Post("rank", Suppliers, Supplier("Fabrikam2", Contact("Q", rank: 10)));
        Assert.Equal(["contacts[0].rank:max"], tooHigh.Errors);
    });

    // ---- 5.3 Update ----------------------------------------------------------------------------------------------

    private static async Task<(long Id, long[] Ids)> Seed(AggregateHarness h, string number = "C-4")
    {
        var created = await h.Post("seed " + number, Customers, Customer(number, "Acme", Item("Home"), Item("Office", Address("Hamburg"))));
        Assert.Equal(201, created.Status);
        return (created.Id, created.Ids());
    }

    /// <summary>"Edit, add and remove in one save", "Collection left out" and an emptied collection.</summary>
    public static Task UpdateEditAddRemove(bool postgres) => Run(postgres, async h =>
    {
        var (id, ids) = await Seed(h);
        var edited = await h.Put("edit", $"{Customers}/{id}", Customer("C-4", "Acme Ltd",
            Item("Home (new)", id: ids[0]), Item("Depot", Address("Bremen"))));
        Assert.Equal(200, edited.Status);
        Assert.Equal("Acme Ltd", edited.Json.GetProperty("name").GetString());
        Assert.Equal(["Home (new)", "Depot"], edited.Labels());
        Assert.Equal(ids[0], edited.Ids()[0]);
        Assert.True(edited.Ids()[1] > ids[1]);
        Assert.Equal("Bremen", edited.Addresses[1].GetProperty("address").GetProperty("city").GetString());
        // Office is soft-deleted, not removed; the stored rows are the response.
        Assert.Equal(1, h.Count($"SELECT count(*) FROM customers_customer_address WHERE id = {ids[1]} AND deleted_at IS NOT NULL"));
        Assert.Equal(3, h.Count("SELECT count(*) FROM customers_customer_address"));
        var read = await h.Get("read", $"{Customers}/{id}");
        Assert.Equal(edited.Addresses.GetRawText(), read.Addresses.GetRawText());

        // A PUT without the collection key keeps the children.
        var nameOnly = await h.Put("collectionLeftOut", $"{Customers}/{id}", Customer("C-4", "Acme Inc", null));
        Assert.Equal(200, nameOnly.Status);
        Assert.Equal("Acme Inc", nameOnly.Json.GetProperty("name").GetString());
        Assert.Equal(edited.Addresses.GetRawText(), nameOnly.Addresses.GetRawText());
        Assert.Equal(3, h.Count("SELECT count(*) FROM customers_customer_address"));

        // An explicit empty array removes every child.
        var emptied = await h.Put("emptied", $"{Customers}/{id}", Customer("C-4", "Acme Inc", []));
        Assert.Equal(200, emptied.Status);
        Assert.Empty(emptied.Addresses.EnumerateArray());
        Assert.Equal(0, h.Count($"SELECT count(*) FROM customers_customer_address WHERE customer_id = {id} AND deleted_at IS NULL"));
        // A removed child's id is no longer one of this customer's.
        var revived = await h.Put("removedId", $"{Customers}/{id}", Customer("C-4", "Acme Inc", Item("Home", id: ids[0])));
        Assert.Equal(["addresses[0].id:notFound"], revived.Errors);
    });

    /// <summary>"Another root's child", <c>duplicateChild</c> and the other id refusals; nothing changes.</summary>
    public static Task UpdateIdRefusals(bool postgres) => Run(postgres, async h =>
    {
        var (id, ids) = await Seed(h, "C-4");
        var (_, otherIds) = await Seed(h, "C-5");
        var before = (await h.Get("before", $"{Customers}/{id}")).Body;

        async Task Refused(string name, object body, string message, params string[] errors)
        {
            var reply = await h.Put(name, $"{Customers}/{id}", body);
            Assert.Equal(422, reply.Status);
            Assert.Equal(errors, reply.Errors);
            if (message.Length > 0) Assert.Equal(message, reply.Message());
            Assert.Equal(before, (await h.Get("after " + name, $"{Customers}/{id}")).Body);
        }

        await Refused("anotherRootsChild", Customer("C-4", "Changed", Item("Home", id: otherIds[0])),
            $"Customer address {otherIds[0]} is not one of this Customer's Addresses.", "addresses[0].id:notFound");
        await Refused("unknownId", Customer("C-4", "Changed", Item("Home", id: 9999)),
            "Customer address 9999 is not one of this Customer's Addresses.", "addresses[0].id:notFound");
        await Refused("duplicateChild", Customer("C-4", "Changed", Item("Home", id: ids[0]), Item("Again", id: ids[0])),
            $"Customer address {ids[0]} is listed twice.", "addresses[1].id:duplicateChild");
        var badId = Item("Home");
        badId["id"] = "abc";
        await Refused("idNotNumber", Customer("C-4", "Changed", badId), "Id must be the id of a record (a whole number).", "addresses[0].id:type");

        // Error order (design D5): root fields first, then each item in order: its id, then its fields.
        var noCity = Item("Home", Address(), id: ids[0]);
        ((Dictionary<string, object?>)noCity["address"]!).Remove("city");
        var order = Customer("C-4", "Changed", noCity, Item("Office", id: otherIds[1]));
        order.Remove("name");
        await Refused("errorOrder", order, "", "name:required", "addresses[0].address.city:required", "addresses[1].id:notFound");

        // The other customer was not touched by any of it.
        Assert.Equal(2, h.Count($"SELECT count(*) FROM customers_customer_address WHERE customer_id = (SELECT id FROM customers_customer WHERE number = 'C-5') AND deleted_at IS NULL"));
    });

    /// <summary>A unique violation of a child on update rolls the root back too.</summary>
    public static Task UpdateUniqueRollsBack(bool postgres) => Run(postgres, async h =>
    {
        var one = await h.Post("one", Suppliers, Supplier("Northwind", Contact("A"), Contact("B")));
        var two = await h.Post("two", Suppliers, Supplier("Contoso", Contact("C")));
        var requestsBefore = h.Count("SELECT count(*) FROM karu_approval_request");
        var logsBefore = h.Count("SELECT count(*) FROM procurement_change_log");

        // Edit supplier two: rename, keep C, add B (taken by supplier one): the new child fails after the root update.
        var clash = await h.Put("clash", $"{Suppliers}/{two.Id}", Supplier("Contoso Ltd", Contact("C", id: two.Ids("contacts")[0]), Contact("B")));
        Assert.Equal(422, clash.Status);
        Assert.Equal(["contacts[1].label:unique"], clash.Errors);
        var read = await h.Get("read", $"{Suppliers}/{two.Id}");
        Assert.Equal("Contoso", read.Json.GetProperty("name").GetString());
        Assert.Equal(["C"], read.Labels("contacts"));
        // Editing an existing child into a taken label fails at its own index, with the removed sibling still live.
        var edit = await h.Put("editClash", $"{Suppliers}/{one.Id}", Supplier("Northwind", Contact("A", id: one.Ids("contacts")[0]), Contact("C", id: one.Ids("contacts")[1])));
        Assert.Equal(["contacts[1].label:unique"], edit.Errors);
        Assert.Equal(["A", "B"], (await h.Get("readOne", $"{Suppliers}/{one.Id}")).Labels("contacts"));
        // No approval work and no event came out of the failed saves.
        Assert.Equal(requestsBefore, h.Count("SELECT count(*) FROM karu_approval_request"));
        Assert.Equal(logsBefore, h.Count("SELECT count(*) FROM procurement_change_log"));
    });

    /// <summary>"Child rule refuses": a rule of the child entity (Supplier has no value field, so its contracts run today)
    /// answers 422 at <c>contacts[n]</c>, and neither the root's change nor any child changes.</summary>
    public static Task ChildRuleRefuses(bool postgres) => Run(postgres, async h =>
    {
        var created = await h.Post("create", Suppliers, Supplier("Northwind", Contact("A"), Contact("B")));
        Assert.Equal(201, created.Status);
        var ids = created.Ids("contacts");
        var before = (await h.Get("before", $"{Suppliers}/{created.Id}")).Body;

        var update = await h.Put("update", $"{Suppliers}/{created.Id}",
            Supplier("Renamed", Contact("A", id: ids[0]), Contact("XX")));
        Assert.Equal(422, update.Status);
        Assert.Equal(["contacts[1]:rule"], update.Errors);
        Assert.Equal("Contacts labelled XX are not served.", update.Message());
        Assert.Equal(before, (await h.Get("after", $"{Suppliers}/{created.Id}")).Body);
        Assert.Equal(2, h.Count("SELECT count(*) FROM procurement_supplier_contact"));

        // An existing child edited into XX, and several refusals at once: all returned, in item order.
        var edit = await h.Put("edit", $"{Suppliers}/{created.Id}",
            Supplier("Renamed", Contact("XX", id: ids[0]), Contact("B", id: ids[1]), Contact("XX")));
        Assert.Equal(["contacts[0]:rule", "contacts[2]:rule"], edit.Errors);
        Assert.Equal(before, (await h.Get("after2", $"{Suppliers}/{created.Id}")).Body);

        // A field error in one item stops the rules (they run only without field errors).
        var fieldFirst = await h.Put("fieldFirst", $"{Suppliers}/{created.Id}", Supplier("Renamed", Contact("XX"), Contact("C", rank: 10)));
        Assert.Equal(["contacts[1].rank:max"], fieldFirst.Errors);

        // Create refuses the same way and stores nothing.
        var refused = await h.Post("createRefused", Suppliers, Supplier("Contoso", Contact("C"), Contact("XX")));
        Assert.Equal(422, refused.Status);
        Assert.Equal(["contacts[1]:rule"], refused.Errors);
        Assert.Equal(1, h.Count("SELECT count(*) FROM procurement_supplier"));
        Assert.Equal(2, h.Count("SELECT count(*) FROM procurement_supplier_contact"));
        Assert.Equal(1, h.Count("SELECT count(*) FROM karu_approval_request"));
    });

    /// <summary>"Child rule refuses" on design D12: CustomerAddress's rule refuses country XX (read from its value field)
    /// at <c>addresses[n]</c>, and neither the root's name nor any address changes. The root's rule (no collection key,
    /// billing as an object) and the child's (no owner key) pass on every other save, so they pin the extension inputs.</summary>
    public static Task ChildRuleRefusesOnCustomerAddress(bool postgres) => Run(postgres, async h =>
    {
        var (id, ids) = await Seed(h);
        var before = (await h.Get("before", $"{Customers}/{id}")).Body;

        var update = await h.Put("update", $"{Customers}/{id}",
            Customer("C-4", "Renamed", Item("Home", id: ids[0]), Item("Office", Address("Hamburg"), id: ids[1]), Item("Far away", Address("Nowhere", "XX"))));
        Assert.Equal(422, update.Status);
        Assert.Equal(["addresses[2]:rule"], update.Errors);
        Assert.Equal("Addresses in XX are not served.", update.Message());
        Assert.Equal(before, (await h.Get("after", $"{Customers}/{id}")).Body);
        Assert.Equal(2, h.Count("SELECT count(*) FROM customers_customer_address"));

        // A valid save runs both rules and passes: their inputs were the customer without addresses and each address
        // without its owner.
        var ok = await h.Put("ok", $"{Customers}/{id}", Customer("C-4", "Renamed", Item("Home", id: ids[0]), Item("Depot", Address("Bremen"))));
        Assert.Equal(200, ok.Status);
        Assert.Equal(["Home", "Depot"], ok.Labels());
    });

    // ---- 5.4 Events and approval hooks ----------------------------------------------------------------------------

    /// <summary>Root events and approval hooks fire once per root write, whatever the number of children: the approval
    /// request of a create, and the explicit update command's event of an update.</summary>
    public static Task EventsAndHooksFireOncePerRootWrite(bool postgres) => Run(postgres, async h =>
    {
        var created = await h.Post("create", Suppliers, Supplier("Northwind", Contact("A"), Contact("B"), Contact("C")));
        Assert.Equal(201, created.Status);
        var ids = created.Ids("contacts");
        // The create entered Draft: exactly one approval request, not one per child; no event on create.
        Assert.Equal(1, h.Count("SELECT count(*) FROM karu_approval_request"));
        Assert.Equal(0, h.Count("SELECT count(*) FROM procurement_change_log"));

        // An update that edits one child, removes one and adds one: one UpdateSupplier event (one change log).
        var update = await h.Put("update", $"{Suppliers}/{created.Id}",
            Supplier("Northwind Ltd", Contact("A2", id: ids[0]), Contact("B", id: ids[1]), Contact("D")));
        Assert.Equal(200, update.Status);
        Assert.Equal(["A2", "B", "D"], update.Labels("contacts"));
        Assert.Equal(["Northwind Ltd"], h.Strings("SELECT text FROM procurement_change_log"));
        Assert.Equal(1, h.Count("SELECT count(*) FROM karu_approval_request"));

        // A second write with no collection fires its own single event; the hooks do not fire for a state that did not change.
        var second = await h.Put("second", $"{Suppliers}/{created.Id}", Supplier("Northwind Inc", null));
        Assert.Equal(200, second.Status);
        Assert.Equal(["Northwind Ltd", "Northwind Inc"], h.Strings("SELECT text FROM procurement_change_log ORDER BY id"));
        Assert.Equal(1, h.Count("SELECT count(*) FROM karu_approval_request"));
        Assert.Equal(["A2", "B", "D"], second.Labels("contacts"));
    });

    // ---- 5.4 Same results on every provider ----------------------------------------------------------------------

    /// <summary>One scripted session; its transcript (request, status, body) is compared between the providers.</summary>
    public static async Task<List<string>> Transcript(bool postgres)
    {
        using var h = AggregateHarness.Start(postgres);
        var created = await h.Post("createCustomer", Customers, Customer("C-1", "Acme", Item("Home", preferred: true), Item("Office", Address("Hamburg"))));
        var ids = created.Ids();
        await h.Get("readCustomer", $"{Customers}/{created.Id}");
        await h.Put("editAddRemove", $"{Customers}/{created.Id}", Customer("C-1", "Acme Ltd", Item("Home (new)", id: ids[0]), Item("Depot", Address("Bremen"))));
        await h.Put("collectionLeftOut", $"{Customers}/{created.Id}", Customer("C-1", "Acme Inc", null));
        await h.Put("anotherRootsChild", $"{Customers}/{created.Id}", Customer("C-1", "Acme Inc", Item("Home", id: 77)));
        var noLabel = Item("x");
        noLabel.Remove("label");
        await h.Post("invalidChild", Customers, Customer("C-2", "Beta", Item("Home"), noLabel));
        await h.Get("list", Customers);
        await h.Get("directChild", "/api/data/customers/CustomerAddress/1");

        var supplier = await h.Post("createSupplier", Suppliers, Supplier("Northwind", Contact("A"), Contact("B")));
        await h.Put("childRuleRefuses", $"{Suppliers}/{supplier.Id}", Supplier("Renamed", Contact("A", id: supplier.Ids("contacts")[0]), Contact("XX")));
        await h.Post("childUnique", Suppliers, Supplier("Contoso", Contact("B")));
        await h.Get("readSupplier", $"{Suppliers}/{supplier.Id}");
        var rows = h.Strings("SELECT id || ':' || label || ':' || CASE WHEN deleted_at IS NULL THEN 'live' ELSE 'deleted' END FROM customers_customer_address ORDER BY id");
        return [.. h.Log.Select(r => $"{r.Name} {r.Status} {r.Body}"), .. rows];
    }

    public static void AssertTranscriptShape(List<string> transcript)
    {
        Assert.Contains(transcript, l => l.StartsWith("createCustomer 201 "));
        Assert.Contains(transcript, l => l.StartsWith("invalidChild 422 ") && l.Contains("\"addresses[1].label\""));
        Assert.Contains(transcript, l => l.StartsWith("childRuleRefuses 422 ") && l.Contains("\"contacts[1]\""));
        Assert.Contains(transcript, l => l.StartsWith("directChild 404 "));
        Assert.Contains(transcript, l => l.EndsWith(":Office:deleted"));
    }
}
