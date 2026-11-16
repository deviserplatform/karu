using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Karu.Runtime.Tests;

/// <summary>Runtime over a temp copy of fixtures/sql-report (catalogue-access plus parameters, three sql queries, their
/// two dialect files and two pages), started in Development with captured logs.</summary>
public sealed class SqlReportRuntimeFactory() : LoggingRuntimeFactory("sql-report");

/// <summary>sql-report whose SQLite files fail only when run (they prepare fine, so startup passes): BrandCount overflows
/// an integer, BrandSummary returns a number where its column <c>brand</c> declares text.</summary>
public sealed class SqlReportFailingRuntimeFactory() : LoggingRuntimeFactory("sql-report", SqlReportData.MakeFailAtRun);

/// <summary>A database failure with a supplied parameter, exercising the value-free SQLite log policy.</summary>
public sealed class ParameterizedSqlFailureRuntimeFactory() : LoggingRuntimeFactory("sql-report", folder =>
    File.WriteAllText(Path.Combine(folder, "features", "catalogue", "BrandNames.sqlite.sql"),
        "select abs(-9223372036854775807 - 1) + length(@brand) as brand from catalogue_brand b\n"));

/// <summary>One recorded request and answer.</summary>
public sealed record SqlExchange(string Request, int Status, string Body);

internal static class SqlReportData
{
    public static Dictionary<string, object?> Product(string sku, string name, long brand, long category, string price) => new()
    {
        ["sku"] = sku, ["name"] = name, ["brand"] = brand, ["category"] = category, ["price"] = price,
        ["warrantyMonths"] = 24, ["status"] = "Draft",
    };

    /// <summary>Lumina (100.00, 200.02 and one 999.00 product that is soft-deleted afterwards), Sonora (300.00), Aurora
    /// (50.00): three brands, four live products. Returns the brand and product ids by name.</summary>
    public static async Task<Dictionary<string, long>> Seed(CommandsApi api)
    {
        var ids = new Dictionary<string, long>();
        var category = await api.Create("Category", new { name = "Audio" });
        foreach (var brand in new[] { "Lumina", "Sonora", "Aurora" })
            ids[brand] = await api.Create("Brand", new { name = brand });
        foreach (var (sku, brand, price) in new[]
                 { ("L-1", "Lumina", "100.00"), ("L-2", "Lumina", "200.02"), ("L-9", "Lumina", "999.00"), ("S-1", "Sonora", "300.00"), ("A-1", "Aurora", "50.00") })
            ids[sku] = await api.Create("Product", Product(sku, sku, ids[brand], category, price));
        return ids;
    }

    /// <summary>Edits the sql-report copy's SQLite files so they fail when run but still prepare.</summary>
    public static void MakeFailAtRun(string folder)
    {
        var dir = Path.Combine(folder, "features", "catalogue");
        File.WriteAllText(Path.Combine(dir, "BrandCount.sqlite.sql"), "select abs(-9223372036854775807 - 1) as brands\nfrom catalogue_brand b\n");
        File.WriteAllText(Path.Combine(dir, "BrandSummary.sqlite.sql"),
            "select @minPrice as brand, count(p.id) as products, avg(p.price) as averagePrice\nfrom catalogue_product p\nwhere p.deleted_at is null\n");
    }

    /// <summary>The PostgreSQL counterpart of <see cref="MakeFailAtRun"/>: a division by zero in BrandCount.</summary>
    public static void MakeFailAtRunPostgres(string folder)
    {
        var dir = Path.Combine(folder, "features", "catalogue");
        File.WriteAllText(Path.Combine(dir, "BrandCount.postgresql.sql"),
            "select cast(1 / (count(b.id) - count(b.id)) as integer) as brands\nfrom catalogue_brand b\n");
        File.WriteAllText(Path.Combine(dir, "BrandSummary.postgresql.sql"),
            "select @minPrice as brand, count(p.id) as products, avg(p.price) as \"averagePrice\"\nfrom catalogue_product p\nwhere p.deleted_at is null\n");
    }

    /// <summary>The requests of the provider-parity scenario, answers recorded in order.</summary>
    public static async Task<List<SqlExchange>> Scenario(CommandsApi api, Func<string, string, Task<Reply>> get)
    {
        var ids = await Seed(api);
        var log = new List<SqlExchange>();
        async Task Send(string user, string path)
        {
            var r = await get(user, path);
            log.Add(new(user + " " + path, (int)r.Status, r.Text));
        }
        const string m = CommandsApi.Manager;
        await Send(m, "/api/query/catalogue/BrandSummary?p.minPrice=0");                            // 0
        await Send(m, "/api/list/catalogue/BrandSummaryReport?p.minPrice=100");                     // 1
        await Send(m, "/api/query/catalogue/BrandNames");                                           // 2 truncated at 2
        await Send(m, "/api/query/catalogue/BrandNames?p.brand=Lumina");                            // 3
        await Send(m, "/api/query/catalogue/BrandNames?p.brand=" + Uri.EscapeDataString("' OR '1'='1")); // 4 bound, not inlined
        await Send(CommandsApi.Finance, "/api/query/catalogue/BrandCount");                         // 5 role without entity read
        await Send(m, "/api/query/catalogue/BrandSummary");                                         // 6 required
        await Send(CommandsApi.Sales, "/api/list/catalogue/BrandSummaryReport?p.minPrice=bad");     // 7 403 before 422
        await Send(m, "/api/list/catalogue/BrandSummaryReport?p.minPrice=0&sort=brand");            // 8 notSupported
        await Send(m, "/api/query/catalogue/BrandSummary?p.minPrice=" + Uri.EscapeDataString("0' OR '1'='1")); // 9 paramInvalid
        await Send(m, "/api/list/catalogue/ProductList?p.maxPrice=250&size=100");                   // 10
        await Send(m, $"/api/query/catalogue/ProductsOfBrand?p.brand={ids["Lumina"]}&p.maxPrice=250"); // 11
        var deleted = await api.Delete("Product", ids["L-9"], CommandsApi.Admin);
        Assert.Equal(HttpStatusCode.NoContent, deleted.Status);
        await Send(m, "/api/query/catalogue/BrandSummary?p.minPrice=0");                            // 12 soft-deleted row excluded
        await Send(m, "/api/query/catalogue/BrandSummary?p.minPrice=900");                          // 13 nothing left
        await Send(m, "/api/list/catalogue/BrandSummaryReport?p.minPrice=0987.651");                // 14 parsed precision, no 500
        await Send(m, "/api/list/catalogue/ProductList?p.maxPrice=0100.001&size=100");               // 15 YAML threshold, no 422
        return log;
    }
}

/// <summary>
/// add-sql-queries task 8.2: sql queries on <c>/api/query</c> and <c>/api/list</c> over fixtures/sql-report on SQLite
/// (sql-queries "Explicit permission", "Row cap without paging", "Value bound, not inlined", "Read-only session";
/// access-control "SQL query permission on the API"). PostgreSQL runs the same scenario in PostgresSqlQueryApiTests.
/// </summary>
public class SqlQueryApiTests : IDisposable
{
    private readonly SqlReportRuntimeFactory _factory = new();
    private readonly CommandsApi _api;

    public SqlQueryApiTests() => _api = CommandsApi.For(_factory);

    public void Dispose() => _factory.Dispose();

    private static List<string> Names(Reply r, string key = "brand") =>
        [.. r.Body.GetProperty("items").EnumerateArray().Select(i => i.GetProperty(key).GetString()!)];

    [Fact]
    public async Task Scenario_answers_are_the_expected_ones()
    {
        var log = await SqlReportData.Scenario(_api, (user, path) => _api.Get(path, user));
        AssertScenario(log);
    }

    /// <summary>The expectations of the scenario, shared with the PostgreSQL run.</summary>
    internal static void AssertScenario(List<SqlExchange> log)
    {
        const string rows0 = """{"items":[{"brand":"Aurora","products":1,"averagePrice":"50.00"},{"brand":"Lumina","products":3,"averagePrice":"433.01"},{"brand":"Sonora","products":1,"averagePrice":"300.00"}],"truncated":false}""";
        Assert.Equal(rows0, log[0].Body);
        Assert.Equal(200, log[0].Status);
        Assert.Equal("""{"items":[{"brand":"Lumina","products":3,"averagePrice":"433.01"},{"brand":"Sonora","products":1,"averagePrice":"300.00"}],"truncated":false}""", log[1].Body);
        Assert.Equal("""{"items":[{"brand":"Aurora"},{"brand":"Lumina"}],"truncated":true}""", log[2].Body);
        Assert.Equal("""{"items":[{"brand":"Lumina"}],"truncated":false}""", log[3].Body);
        Assert.Equal("""{"items":[],"truncated":false}""", log[4].Body);
        Assert.Equal("""{"items":[{"brands":3}],"truncated":false}""", log[5].Body);
        Assert.Equal(422, log[6].Status);
        Assert.Contains("""{"field":"p.minPrice","code":"paramRequired","message":"Min price is required."}""", log[6].Body);
        Assert.Equal(403, log[7].Status);
        Assert.Equal("""{"errors":[{"field":null,"code":"forbidden","message":"Your roles do not allow running Brand summary."}]}""", log[7].Body);
        Assert.Equal(400, log[8].Status);
        Assert.Contains("\"field\":\"sort\",\"code\":\"notSupported\"", log[8].Body);
        Assert.Equal(422, log[9].Status);
        Assert.Contains("\"code\":\"paramInvalid\"", log[9].Body);
        Assert.Equal(200, log[10].Status);
        Assert.Equal(200, log[11].Status);
        // The 999.00 Lumina product, soft-deleted by the scenario, no longer counts.
        Assert.Equal("""{"items":[{"brand":"Aurora","products":1,"averagePrice":"50.00"},{"brand":"Lumina","products":2,"averagePrice":"150.01"},{"brand":"Sonora","products":1,"averagePrice":"300.00"}],"truncated":false}""", log[12].Body);
        Assert.Equal("""{"items":[],"truncated":false}""", log[13].Body);
        Assert.Equal(200, log[14].Status);
        Assert.Equal("""{"items":[],"truncated":false}""", log[14].Body);
        Assert.Equal(200, log[15].Status);
        using var list = JsonDocument.Parse(log[15].Body);
        Assert.Equal(["A-1", "L-1"], list.RootElement.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("sku").GetString()));
    }

    [Fact]
    public async Task Sales_is_refused_and_manager_runs_the_query_with_the_model_commit_header()
    {
        var refused = await _api.Get("/api/query/catalogue/BrandSummary?p.minPrice=0", CommandsApi.Sales);
        Assert.Equal("Your roles do not allow running Brand summary.", refused.Error(HttpStatusCode.Forbidden, "forbidden"));
        Assert.Equal(RuntimeFactory.Commit, refused.Commit);
        var ok = await _api.Get("/api/query/catalogue/BrandSummary?p.minPrice=0", CommandsApi.Manager);
        Assert.Equal(HttpStatusCode.OK, ok.Status);
        Assert.Equal(RuntimeFactory.Commit, ok.Commit);
    }

    [Fact]
    public async Task Read_on_the_entities_is_not_enough_and_403_comes_before_the_parameters()
    {
        // sales.dev reads Product and Brand but is not on the query's list.
        foreach (var path in new[] { "/api/list/catalogue/BrandSummaryReport?p.minPrice=bad", "/api/query/catalogue/BrandSummary?p.zzz=1&sort=x" })
        {
            var r = await _api.Get(path, CommandsApi.Sales);
            Assert.Equal("Your roles do not allow running Brand summary.", r.Error(HttpStatusCode.Forbidden, "forbidden"));
        }
        // No cookie at all is the 401 of the gate, not a run.
        var anonymous = await _api.Get("/api/query/catalogue/BrandSummary?p.minPrice=0", user: null!);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.Status);
    }

    [Fact]
    public async Task Role_without_entity_read_may_run_the_query()
    {
        // finance.dev reads no entity, and is on BrandCount's list.
        var r = await _api.Get("/api/list/catalogue/BrandCount", CommandsApi.Finance);
        Assert.Equal(HttpStatusCode.NotFound, r.Status); // a sql query is not a page
        r = await _api.Get("/api/query/catalogue/BrandCount", CommandsApi.Finance);
        Assert.Equal(HttpStatusCode.OK, r.Status);
        Assert.Equal(["brands"], r.Body.GetProperty("items")[0].EnumerateObject().Select(p => p.Name));
        Assert.False(r.Body.GetProperty("truncated").GetBoolean());
        var denied = await _api.Get("/api/query/catalogue/BrandCount", CommandsApi.Support);
        Assert.Equal("Your roles do not allow running Brand count.", denied.Error(HttpStatusCode.Forbidden, "forbidden"));
    }

    [Theory]
    [InlineData("page", "1")]
    [InlineData("size", "5")]
    [InlineData("sort", "brand")]
    [InlineData("dir", "desc")]
    [InlineData("f", "brand:eq:x")]
    [InlineData("view", "x")]
    public async Task Paging_sort_filter_and_view_are_notSupported_on_both_endpoints(string name, string value)
    {
        foreach (var path in new[] { "/api/query/catalogue/BrandSummary", "/api/list/catalogue/BrandSummaryReport" })
        {
            var r = await _api.Get($"{path}?p.minPrice=0&{name}={value}", CommandsApi.Manager);
            Assert.Equal(HttpStatusCode.BadRequest, r.Status);
            var e = r.SingleError();
            Assert.Equal(name, e.GetProperty("field").GetString());
            Assert.Equal("notSupported", e.GetProperty("code").GetString());
            Assert.Equal($"{name} does not apply to a sql query: Catalogue.BrandSummary orders its rows in its SQL and returns at most 1000 rows.",
                e.GetProperty("message").GetString());
        }
        var capped = await _api.Get($"/api/query/catalogue/BrandNames?{name}={value}", CommandsApi.Manager);
        Assert.Contains("returns at most 2 rows.", capped.SingleError().GetProperty("message").GetString());
    }

    [Fact]
    public async Task Parameter_errors_of_a_sql_query_use_the_p_fields()
    {
        var unknown = await _api.Get("/api/query/catalogue/BrandSummary?p.minPrice=1&p.maxPrice=2", CommandsApi.Manager);
        Assert.Equal(HttpStatusCode.BadRequest, unknown.Status);
        var e = unknown.SingleError();
        Assert.Equal("p.maxPrice", e.GetProperty("field").GetString());
        Assert.Equal("unknownParam", e.GetProperty("code").GetString());
        Assert.Equal("Unknown parameter 'maxPrice' of query BrandSummary. Parameters: minPrice.", e.GetProperty("message").GetString());

        var none = await _api.Get("/api/query/catalogue/BrandCount?p.x=1", CommandsApi.Manager);
        Assert.Equal("Unknown parameter 'x' of query BrandCount. The query has no parameters.", none.SingleError().GetProperty("message").GetString());

        var repeated = await _api.Get("/api/query/catalogue/BrandSummary?p.minPrice=1&p.minPrice=2", CommandsApi.Manager);
        Assert.Equal("paramRepeated", repeated.SingleError().GetProperty("code").GetString());
        Assert.Equal(HttpStatusCode.BadRequest, repeated.Status);
    }

    [Fact]
    public async Task Rows_hold_the_declared_keys_only_in_column_order_on_both_endpoints()
    {
        await SqlReportData.Seed(_api);
        foreach (var path in new[] { "/api/query/catalogue/BrandSummary?p.minPrice=0", "/api/list/catalogue/BrandSummaryReport?p.minPrice=0" })
        {
            var r = await _api.Get(path, CommandsApi.Manager);
            Assert.Equal(HttpStatusCode.OK, r.Status);
            Assert.Equal(["items", "truncated"], r.Body.EnumerateObject().Select(p => p.Name));
            Assert.All(r.Body.GetProperty("items").EnumerateArray(),
                i => Assert.Equal(["brand", "products", "averagePrice"], i.EnumerateObject().Select(p => p.Name)));
            var lumina = r.Body.GetProperty("items").EnumerateArray().Single(i => i.GetProperty("brand").GetString() == "Lumina");
            Assert.Equal(JsonValueKind.Number, lumina.GetProperty("products").ValueKind);
            Assert.Equal(JsonValueKind.String, lumina.GetProperty("averagePrice").ValueKind);
        }
    }

    [Fact]
    public async Task Truncated_result_holds_the_first_maxRows_rows()
    {
        await SqlReportData.Seed(_api); // 3 brands, BrandNames caps at 2
        var r = await _api.Get("/api/query/catalogue/BrandNames", CommandsApi.Manager);
        Assert.Equal(2, r.Body.GetProperty("items").GetArrayLength());
        Assert.True(r.Body.GetProperty("truncated").GetBoolean());
        var one = await _api.Get("/api/query/catalogue/BrandNames?p.brand=Lumina", CommandsApi.Manager);
        Assert.Equal(["Lumina"], Names(one));
        Assert.False(one.Body.GetProperty("truncated").GetBoolean());
    }

    [Fact]
    public async Task Value_is_bound_not_inlined()
    {
        await SqlReportData.Seed(_api);
        // A number parameter refuses the text before any SQL runs.
        var bad = await _api.Get("/api/query/catalogue/BrandSummary?p.minPrice=" + Uri.EscapeDataString("0' OR '1'='1"), CommandsApi.Manager);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, bad.Status);
        Assert.Equal("paramInvalid", bad.SingleError().GetProperty("code").GetString());
        // A text parameter is data: inlined, it would list every brand.
        var text = await _api.Get("/api/query/catalogue/BrandNames?p.brand=" + Uri.EscapeDataString("' OR '1'='1"), CommandsApi.Manager);
        Assert.Equal(HttpStatusCode.OK, text.Status);
        Assert.Empty(text.Body.GetProperty("items").EnumerateArray());
        // And the brand table is still there.
        Assert.Equal(3, (await _api.Get("/api/query/catalogue/BrandCount", CommandsApi.Manager)).Body.GetProperty("items")[0].GetProperty("brands").GetInt32());
    }

    [Fact]
    public async Task Parameterized_database_failure_logs_only_a_value_free_diagnostic_and_error_code()
    {
        using var runtime = new ParameterizedSqlFailureRuntimeFactory();
        var api = CommandsApi.For(runtime);
        await api.Create("Brand", new { name = "Example" });
        var response = await api.Get("/api/query/catalogue/BrandNames?p.brand=private-report-value", CommandsApi.Manager);
        Assert.Equal("Query Catalogue.BrandNames failed.", response.Error(HttpStatusCode.InternalServerError, "sqlQueryFailed"));
        var message = Assert.Single(runtime.Logs.Messages, m => m.StartsWith("Sql query Catalogue.BrandNames failed: ", StringComparison.Ordinal));
        Assert.StartsWith("Sql query Catalogue.BrandNames failed: Database query failed (error code ", message);
        Assert.DoesNotContain("private-report-value", message, StringComparison.Ordinal);
        Assert.DoesNotContain("overflow", message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Soft_deleted_rows_are_excluded_by_the_developers_sql()
    {
        var ids = await SqlReportData.Seed(_api);
        Assert.Equal(HttpStatusCode.NoContent, (await _api.Delete("Product", ids["L-9"], CommandsApi.Admin)).Status);
        var r = await _api.Get("/api/query/catalogue/BrandSummary?p.minPrice=0", CommandsApi.Manager);
        var lumina = r.Body.GetProperty("items").EnumerateArray().Single(i => i.GetProperty("brand").GetString() == "Lumina");
        Assert.Equal(2, lumina.GetProperty("products").GetInt32());
        Assert.Equal("150.01", lumina.GetProperty("averagePrice").GetString());
    }
}

/// <summary>add-sql-queries task 8.2: <c>sqlQueryFailed</c> (500) with the database message in the log and not in the
/// body, never a parameter value in the log (sql-queries "Read-only session", "Result columns converted").</summary>
public class SqlQueryFailedApiTests : IDisposable
{
    private readonly SqlReportFailingRuntimeFactory factory = new();
    private readonly CommandsApi _api;

    public SqlQueryFailedApiTests() => _api = CommandsApi.For(factory);

    public void Dispose() => factory.Dispose();

    internal static async Task AssertNormalizedParameterIsNotLogged(CommandsApi api, CapturingLoggerProvider logs)
    {
        var response = await api.Get("/api/query/catalogue/BrandSummary?p.minPrice=0987.651", CommandsApi.Manager);
        Assert.Equal("Query Catalogue.BrandSummary failed.", response.Error(HttpStatusCode.InternalServerError, "sqlQueryFailed"));
        var message = Assert.Single(logs.Messages, m => m.StartsWith("Sql query Catalogue.BrandSummary failed at column brand: ", StringComparison.Ordinal));
        Assert.DoesNotContain("987.651", message, StringComparison.Ordinal);
    }

    [Fact]
    public Task Normalized_parameter_conversion_failure_does_not_log_the_value() =>
        AssertNormalizedParameterIsNotLogged(_api, factory.Logs);

    [Fact]
    public async Task Database_error_is_a_500_without_its_message_and_the_message_is_logged()
    {
        await _api.Create("Brand", new { name = CommandsApi.Unique("Overflow") });
        var r = await _api.Get("/api/query/catalogue/BrandCount", CommandsApi.Manager);
        Assert.Equal("Query Catalogue.BrandCount failed.", r.Error(HttpStatusCode.InternalServerError, "sqlQueryFailed"));
        Assert.DoesNotContain("overflow", r.Text, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(RuntimeFactory.Commit, r.Commit);
        var line = Assert.Single(factory.Logs.Messages, m => m.StartsWith("Sql query Catalogue.BrandCount failed: ", StringComparison.Ordinal));
        Assert.Contains("overflow", line, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Unconvertible_value_is_a_500_and_the_log_names_the_column_but_not_the_parameter_value()
    {
        var r = await _api.Get("/api/list/catalogue/BrandSummaryReport?p.minPrice=987.65", CommandsApi.Manager);
        Assert.Equal("Query Catalogue.BrandSummary failed.", r.Error(HttpStatusCode.InternalServerError, "sqlQueryFailed"));
        var line = Assert.Single(factory.Logs.Messages, m => m.StartsWith("Sql query Catalogue.BrandSummary failed at column brand: ", StringComparison.Ordinal));
        Assert.DoesNotContain("987.65", line, StringComparison.Ordinal);
        Assert.DoesNotContain("987.65", factory.Logs.Messages.Where(m => m.Contains("Sql query", StringComparison.Ordinal)).Aggregate("", (a, b) => a + b), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_failed_query_leaves_the_runtime_serving()
    {
        _ = await _api.Get("/api/query/catalogue/BrandCount", CommandsApi.Manager);
        var r = await _api.Get("/api/query/catalogue/BrandNames", CommandsApi.Manager);
        Assert.Equal(HttpStatusCode.OK, r.Status);
    }
}
