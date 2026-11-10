using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Karu.Runtime.Tests;

/// <summary>Runtime over a temp copy of fixtures/customers-queries (SQLite): Customer with TWO value fields of one value
/// object, queries, list pages, user filters and views on their parts.</summary>
public sealed class QueriesRuntimeFactory() : LoggingRuntimeFactory("customers-queries");

/// <summary>As <see cref="QueriesRuntimeFactory"/> with a <c>postgres</c> data source in a fresh schema.</summary>
public sealed class PgQueriesRuntimeFactory : WebApplicationFactory<Program>
{
    private readonly PgSchema _schema;

    public string ModelFolder { get; }

    public PgQueriesRuntimeFactory()
    {
        var variable = TestSupport.NewConnectionVariable();
        ModelFolder = TestSupport.CopyFixture("customers-queries", m => TestSupport.AddPostgresDataSource(m, variable));
        _schema = new PgSchema();
        try
        {
            TestSupport.MigratePostgres(ModelFolder, _schema.ConnectionString);
            using (TestSupport.SetEnv(
                ("KARU_MODEL", ModelFolder), ("KARU_DATABASE", null), ("KARU_WEB_ROOT", null), ("KARU_DATASOURCE", null),
                ("KARU_MODEL_COMMIT", RuntimeFactory.Commit), (variable, _schema.ConnectionString)))
            {
                _ = Server;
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
        builder.UseSetting("datasource", "postgres");
        builder.UseEnvironment("Development");
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (!disposing) return;
        _schema.Dispose();
        try { Directory.Delete(Path.GetDirectoryName(ModelFolder)!, true); } catch (IOException) { }
    }
}

/// <summary>
/// Task 7.2: "Customers by city" and its user filters and views on value-object parts, run on SQLite and on PostgreSQL
/// with the same bodies and the same expectations. Five customers, chosen so that ordering shows the provider rules: a
/// NULL part (no shipping address), mixed case (Berlin / berlin / Zurich / amsterdam) and a non-ASCII initial (Östersund).
/// </summary>
public static class ValueObjectListScenario
{
    private static object Addr(string line1, string city, string country) => new { line1, city, country };

    public static async Task<Dictionary<string, ValueExchange>> Run(HttpClient client)
    {
        var log = new Dictionary<string, ValueExchange>();
        async Task<ValueExchange> Get(string name, string path)
        {
            var r = await client.GetAsync(path);
            return log[name] = new ValueExchange(name, (int)r.StatusCode, await r.Content.ReadAsStringAsync());
        }
        async Task Post(string path, object body)
        {
            var r = await client.PostAsJsonAsync(path, body);
            Assert.Equal(201, (int)r.StatusCode);
        }
        const string data = "/api/data/customers/Customer";
        await Post(data, new { number = "C-1", name = "Acme", billing = Addr("a 1", "Berlin", "DE") });
        await Post(data, new { number = "C-2", name = "Beta", billing = Addr("b 1", "berlin", "DE"), shipping = Addr("b 2", "Zurich", "CH") });
        await Post(data, new { number = "C-3", name = "Gamma", billing = Addr("c 1", "Zurich", "CH"), shipping = Addr("c 2", "amsterdam", "NL") });
        await Post(data, new { number = "C-4", name = "Delta", billing = Addr("d 1", "Amsterdam", "NL"), shipping = Addr("d 2", "Berlin", "DE") });
        await Post(data, new { number = "C-5", name = "Eps", billing = Addr("e 1", "Östersund", "SE") });
        const string orders = "/api/data/customers/Order";
        await Post(orders, new { reference = "O-1", customer = 1 });
        await Post(orders, new { reference = "O-2", customer = 2 });
        await Post(orders, new { reference = "O-3", customer = 4 });
        await Post(orders, new { reference = "O-4", customer = 3 });

        const string list = "/api/list/customers/";
        // Customers by city: ordered by billing.city, shipping.city (NULL first / last), with the id as tie-break.
        await Get("byBillingCity", list + "CustomerList");
        await Get("byShippingCityAsc", list + "ShippingList");
        await Get("byShippingCityDesc", list + "ShippingDescList");
        await Get("queryEndpointSort", "/api/query/customers/CustomersByCity?sort=shipping.city&dir=desc");
        await Get("queryEndpointWholeSort", "/api/query/customers/CustomersByCity?sort=billing");
        await Get("dataListSort", data + "?sort=shipping.city");
        await Get("dataListWholeSort", data + "?sort=shipping");
        await Get("dataListUnknownPartSort", data + "?sort=shipping.town");

        // User filters: the part name repeats, the columns do not.
        await Get("filterBillingEq", list + "CustomerList?f=billing.city:eq:Berlin");
        await Get("filterShippingEq", list + "ShippingList?f=shipping.city:eq:Berlin");
        await Get("filterBothFields", list + "CustomerList?f=billing.city:eq:Berlin&f=shipping.city:isNull:true");
        await Get("filterStartsWith", list + "CustomerList?f=billing.city:startsWith:ber");
        await Get("filterShippingNull", list + "CustomerList?f=shipping.city:isNull:true");
        await Get("filterShippingNotNull", list + "CustomerList?f=shipping.city:isNull:false");
        await Get("filterBillingNull", list + "CustomerList?f=billing.city:isNull:true");
        await Get("filterWholeField", list + "CustomerList?f=billing:eq:x");
        await Get("filterPartNotListed", list + "CustomerList?f=billing.line1:eq:x");
        await Get("filterNonAscii", list + "CustomerList?f=billing.city:startsWith:" + Uri.EscapeDataString("Ö"));
        await Get("filterAfterReference", list + "OrderList?f=customer.shipping.city:eq:Berlin");

        // Views on billing.country and shipping.city.
        await Get("viewGerman", list + "CustomerList?view=German");
        await Get("viewNoShipping", list + "CustomerList?view=NoShipping");
        await Get("viewSwiss", list + "CustomerList?view=Swiss");
        await Get("viewAndFilter", list + "CustomerList?view=German&f=billing.city:eq:berlin");

        await Get("orders", list + "OrderList");
        return log;
    }

    public static List<long> Ids(ValueExchange x) =>
        x.Json.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("id").GetInt64()).ToList();

    public static List<string?> Cells(ValueExchange x, string key) =>
        x.Json.GetProperty("items").EnumerateArray().Select(i => i.GetProperty(key).GetString()).ToList();

    private static (string Field, string Code) Error(ValueExchange x)
    {
        Assert.Equal(400, x.Status);
        var e = Assert.Single(x.Json.GetProperty("errors").EnumerateArray());
        return (e.GetProperty("field").GetString()!, e.GetProperty("code").GetString()!);
    }

    private static void AssertIds(Dictionary<string, ValueExchange> log, string name, params long[] ids)
    {
        Assert.Equal(200, log[name].Status);
        Assert.Equal(ids, Ids(log[name]));
        Assert.Equal(ids.Length, log[name].Json.GetProperty("total").GetInt32());
    }

    /// <summary>The assertions of the scenario, the same for both providers.</summary>
    public static void Verify(Dictionary<string, ValueExchange> log)
    {
        // Rows carry the part paths as keys, a NULL part is JSON null, and the actions come last.
        var first = log["byBillingCity"].Json.GetProperty("items")[0];
        Assert.Equal(["id", "name", "billing.city", "shipping.city", "billing.country", "_actions"], first.EnumerateObject().Select(p => p.Name));

        // Customers by city, byte order (SQLite BINARY, PostgreSQL COLLATE "C"): uppercase before lowercase, the
        // non-ASCII initial last. NULLS FIRST ascending, NULLS LAST descending, then the id.
        AssertIds(log, "byBillingCity", 4, 1, 3, 2, 5);
        Assert.Equal(["Amsterdam", "Berlin", "Zurich", "berlin", "Östersund"], Cells(log["byBillingCity"], "billing.city"));
        AssertIds(log, "byShippingCityAsc", 1, 5, 4, 2, 3);
        Assert.Equal([null, null, "Berlin", "Zurich", "amsterdam"], Cells(log["byShippingCityAsc"], "shipping.city"));
        AssertIds(log, "byShippingCityDesc", 3, 2, 4, 1, 5);
        Assert.Equal(["amsterdam", "Zurich", "Berlin", null, null], Cells(log["byShippingCityDesc"], "shipping.city"));
        AssertIds(log, "queryEndpointSort", 3, 2, 4, 1, 5);
        Assert.Equal(("sort", "notSelectable"), Error(log["queryEndpointWholeSort"]));
        AssertIds(log, "dataListSort", 1, 5, 4, 2, 3);
        Assert.Equal(("sort", "unknownField"), Error(log["dataListWholeSort"]));
        Assert.Equal(("sort", "unknownField"), Error(log["dataListUnknownPartSort"]));

        // billing.city and shipping.city are different columns.
        AssertIds(log, "filterBillingEq", 1);
        AssertIds(log, "filterShippingEq", 4);
        AssertIds(log, "filterBothFields", 1);
        AssertIds(log, "filterStartsWith", 1, 2);
        AssertIds(log, "filterShippingNull", 1, 5);
        AssertIds(log, "filterShippingNotNull", 4, 3, 2);
        Assert.Equal(("f", "filterOp"), Error(log["filterBillingNull"]));
        Assert.Equal(("f", "filterNotAllowed"), Error(log["filterWholeField"]));
        Assert.Equal(("f", "filterNotAllowed"), Error(log["filterPartNotListed"]));
        AssertIds(log, "filterNonAscii", 5);
        AssertIds(log, "filterAfterReference", 3);   // order O-3 of Delta, shipping city Berlin

        AssertIds(log, "viewGerman", 1, 2);
        AssertIds(log, "viewNoShipping", 1, 5);
        AssertIds(log, "viewSwiss", 3);
        AssertIds(log, "viewAndFilter", 2);

        // Orders whose customer has a shipping city, by the customer's billing city: Delta (Amsterdam) O-3, Gamma
        // (Zurich) O-4, Beta (berlin) O-2; O-1 belongs to Acme, which has no shipping address.
        Assert.Equal(["O-3", "O-4", "O-2"], Cells(log["orders"], "reference"));
        Assert.Equal(["Amsterdam", "Zurich", "berlin"], Cells(log["orders"], "customer.billing.city"));
    }
}

/// <summary>Task 7.2 on SQLite; the PostgreSQL twin runs the same scenario and compares every exchange.</summary>
public sealed class ValueObjectListApiTests
{
    [Fact]
    public async Task Customers_by_city_filters_and_views_on_parts()
    {
        using var f = new QueriesRuntimeFactory();
        using var c = f.SignedInClient();
        ValueObjectListScenario.Verify(await ValueObjectListScenario.Run(c));
    }
}
