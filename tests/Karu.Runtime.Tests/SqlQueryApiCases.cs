using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Karu.Runtime.Tests;

/// <summary>A theory that needs a PostgreSQL server; skipped when <c>KARU_TEST_POSTGRES</c> is unset, like
/// <see cref="PostgresFactAttribute"/>. Named for its group because PgSchema.cs has no theory counterpart.</summary>
internal sealed class SqlQueryPostgresTheoryAttribute : TheoryAttribute
{
    public SqlQueryPostgresTheoryAttribute()
    {
        if (PgSchema.ServerConnectionString is null) Skip = PgSchema.SkipReason;
    }
}

/// <summary>
/// Tasks 12.2 and 12.3: sql queries on <c>/api/query</c> and <c>/api/list</c> over fixtures/sql-report, run on SQLite
/// (<c>false</c>) or PostgreSQL (<c>true</c>) (sql-queries "Explicit permission", "Row cap without paging", "Value bound,
/// not inlined", "Read-only session"; access-control "SQL query permission on the API"). Where the database words its
/// failure differently, the case takes the expected text as a parameter, so each database asserts its own.
/// </summary>
internal static class SqlQueryApiCases
{
    private sealed class SqliteReportFactory(Action<string>? prepare) : LoggingRuntimeFactory("sql-report", prepare);

    /// <summary>A started sql-report runtime of one database with its captured logs.</summary>
    private sealed class Runtime : IDisposable
    {
        private readonly IDisposable _factory;

        public Runtime(bool postgres, Action<string>? prepare, bool sqlserver = false)
        {
            if (sqlserver)
            {
                var f = new SqlServerSqlReportRuntimeFactory(prepare);
                (_factory, Api, Logs) = (f, CommandsApi.For(f), f.Logs);
            }
            else if (postgres)
            {
                var f = new PgSqlReportRuntimeFactory(prepare);
                (_factory, Api, Logs) = (f, CommandsApi.For(f), f.Logs);
            }
            else
            {
                var f = new SqliteReportFactory(prepare);
                (_factory, Api, Logs) = (f, CommandsApi.For(f), f.Logs);
            }
        }

        public CommandsApi Api { get; }

        public CapturingLoggerProvider Logs { get; }

        public void Dispose() => _factory.Dispose();
    }

    /// <summary>The sql-report files of the chosen database that fail only when run (BrandCount, BrandSummary).</summary>
    private static Runtime Failing(bool postgres, bool sqlserver = false) =>
        new(postgres, sqlserver ? SqlServerSqlReport.MakeFailAtRun : postgres ? SqlReportData.MakeFailAtRunPostgres : SqlReportData.MakeFailAtRun, sqlserver);

    private static List<string> Names(Reply r, string key = "brand") =>
        [.. r.Body.GetProperty("items").EnumerateArray().Select(i => i.GetProperty(key).GetString()!)];

    // --- The provider-parity scenario ---

    /// <summary>Runs the scenario on a fresh runtime of the chosen database.</summary>
    internal static async Task<List<SqlExchange>> Run(bool postgres, bool sqlserver = false)
    {
        using var rt = new Runtime(postgres, null, sqlserver);
        return await SqlReportData.Scenario(rt.Api, (user, path) => rt.Api.Get(path, user));
    }

    /// <summary>Runs the scenario on one database and checks what it claims to exercise.</summary>
    internal static async Task ScenarioAnswersAreTheExpectedOnes(bool postgres, bool sqlserver = false) => AssertScenario(await Run(postgres, sqlserver));

    /// <summary>The expectations of the scenario, checked on each database.</summary>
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

    // --- Permission ---

    internal static async Task SalesIsRefusedAndManagerRunsTheQueryWithTheModelCommitHeader(bool postgres, bool sqlserver = false)
    {
        using var rt = new Runtime(postgres, null, sqlserver);
        var refused = await rt.Api.Get("/api/query/catalogue/BrandSummary?p.minPrice=0", CommandsApi.Sales);
        Assert.Equal("Your roles do not allow running Brand summary.", refused.Error(HttpStatusCode.Forbidden, "forbidden"));
        Assert.Equal(RuntimeFactory.Commit, refused.Commit);
        var ok = await rt.Api.Get("/api/query/catalogue/BrandSummary?p.minPrice=0", CommandsApi.Manager);
        Assert.Equal(HttpStatusCode.OK, ok.Status);
        Assert.Equal(RuntimeFactory.Commit, ok.Commit);
    }

    internal static async Task ReadOnTheEntitiesIsNotEnoughAnd403ComesBeforeTheParameters(bool postgres, bool sqlserver = false)
    {
        using var rt = new Runtime(postgres, null, sqlserver);
        // sales.dev reads Product and Brand but is not on the query's list.
        foreach (var path in new[] { "/api/list/catalogue/BrandSummaryReport?p.minPrice=bad", "/api/query/catalogue/BrandSummary?p.zzz=1&sort=x" })
        {
            var r = await rt.Api.Get(path, CommandsApi.Sales);
            Assert.Equal("Your roles do not allow running Brand summary.", r.Error(HttpStatusCode.Forbidden, "forbidden"));
        }
        // No cookie at all is the 401 of the gate, not a run.
        var anonymous = await rt.Api.Get("/api/query/catalogue/BrandSummary?p.minPrice=0", user: null!);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.Status);
    }

    internal static async Task RoleWithoutEntityReadMayRunTheQuery(bool postgres, bool sqlserver = false)
    {
        using var rt = new Runtime(postgres, null, sqlserver);
        // finance.dev reads no entity, and is on BrandCount's list.
        var r = await rt.Api.Get("/api/list/catalogue/BrandCount", CommandsApi.Finance);
        Assert.Equal(HttpStatusCode.NotFound, r.Status); // a sql query is not a page
        r = await rt.Api.Get("/api/query/catalogue/BrandCount", CommandsApi.Finance);
        Assert.Equal(HttpStatusCode.OK, r.Status);
        Assert.Equal(["brands"], r.Body.GetProperty("items")[0].EnumerateObject().Select(p => p.Name));
        Assert.False(r.Body.GetProperty("truncated").GetBoolean());
        var denied = await rt.Api.Get("/api/query/catalogue/BrandCount", CommandsApi.Support);
        Assert.Equal("Your roles do not allow running Brand count.", denied.Error(HttpStatusCode.Forbidden, "forbidden"));
    }

    // --- Request keys and parameters ---

    internal static async Task PagingSortFilterAndViewAreNotSupportedOnBothEndpoints(bool postgres, string name, string value, bool sqlserver = false)
    {
        using var rt = new Runtime(postgres, null, sqlserver);
        foreach (var path in new[] { "/api/query/catalogue/BrandSummary", "/api/list/catalogue/BrandSummaryReport" })
        {
            var r = await rt.Api.Get($"{path}?p.minPrice=0&{name}={value}", CommandsApi.Manager);
            Assert.Equal(HttpStatusCode.BadRequest, r.Status);
            var e = r.SingleError();
            Assert.Equal(name, e.GetProperty("field").GetString());
            Assert.Equal("notSupported", e.GetProperty("code").GetString());
            Assert.Equal($"{name} does not apply to a sql query: Catalogue.BrandSummary orders its rows in its SQL and returns at most 1000 rows.",
                e.GetProperty("message").GetString());
        }
        var capped = await rt.Api.Get($"/api/query/catalogue/BrandNames?{name}={value}", CommandsApi.Manager);
        Assert.Contains("returns at most 2 rows.", capped.SingleError().GetProperty("message").GetString());
    }

    internal static async Task ParameterErrorsOfASqlQueryUseThePFields(bool postgres, bool sqlserver = false)
    {
        using var rt = new Runtime(postgres, null, sqlserver);
        var unknown = await rt.Api.Get("/api/query/catalogue/BrandSummary?p.minPrice=1&p.maxPrice=2", CommandsApi.Manager);
        Assert.Equal(HttpStatusCode.BadRequest, unknown.Status);
        var e = unknown.SingleError();
        Assert.Equal("p.maxPrice", e.GetProperty("field").GetString());
        Assert.Equal("unknownParam", e.GetProperty("code").GetString());
        Assert.Equal("Unknown parameter 'maxPrice' of query BrandSummary. Parameters: minPrice.", e.GetProperty("message").GetString());

        var none = await rt.Api.Get("/api/query/catalogue/BrandCount?p.x=1", CommandsApi.Manager);
        Assert.Equal("Unknown parameter 'x' of query BrandCount. The query has no parameters.", none.SingleError().GetProperty("message").GetString());

        var repeated = await rt.Api.Get("/api/query/catalogue/BrandSummary?p.minPrice=1&p.minPrice=2", CommandsApi.Manager);
        Assert.Equal("paramRepeated", repeated.SingleError().GetProperty("code").GetString());
        Assert.Equal(HttpStatusCode.BadRequest, repeated.Status);
    }

    // --- Rows ---

    internal static async Task RowsHoldTheDeclaredKeysOnlyInColumnOrderOnBothEndpoints(bool postgres, bool sqlserver = false)
    {
        using var rt = new Runtime(postgres, null, sqlserver);
        await SqlReportData.Seed(rt.Api);
        foreach (var path in new[] { "/api/query/catalogue/BrandSummary?p.minPrice=0", "/api/list/catalogue/BrandSummaryReport?p.minPrice=0" })
        {
            var r = await rt.Api.Get(path, CommandsApi.Manager);
            Assert.Equal(HttpStatusCode.OK, r.Status);
            Assert.Equal(["items", "truncated"], r.Body.EnumerateObject().Select(p => p.Name));
            Assert.All(r.Body.GetProperty("items").EnumerateArray(),
                i => Assert.Equal(["brand", "products", "averagePrice"], i.EnumerateObject().Select(p => p.Name)));
            var lumina = r.Body.GetProperty("items").EnumerateArray().Single(i => i.GetProperty("brand").GetString() == "Lumina");
            Assert.Equal(JsonValueKind.Number, lumina.GetProperty("products").ValueKind);
            Assert.Equal(JsonValueKind.String, lumina.GetProperty("averagePrice").ValueKind);
        }
    }

    internal static async Task TruncatedResultHoldsTheFirstMaxRowsRows(bool postgres, bool sqlserver = false)
    {
        using var rt = new Runtime(postgres, null, sqlserver);
        await SqlReportData.Seed(rt.Api); // 3 brands, BrandNames caps at 2
        var r = await rt.Api.Get("/api/query/catalogue/BrandNames", CommandsApi.Manager);
        Assert.Equal(2, r.Body.GetProperty("items").GetArrayLength());
        Assert.True(r.Body.GetProperty("truncated").GetBoolean());
        var one = await rt.Api.Get("/api/query/catalogue/BrandNames?p.brand=Lumina", CommandsApi.Manager);
        Assert.Equal(["Lumina"], Names(one));
        Assert.False(one.Body.GetProperty("truncated").GetBoolean());
    }

    internal static async Task ValueIsBoundNotInlined(bool postgres, bool sqlserver = false)
    {
        using var rt = new Runtime(postgres, null, sqlserver);
        await SqlReportData.Seed(rt.Api);
        // A number parameter refuses the text before any SQL runs.
        var bad = await rt.Api.Get("/api/query/catalogue/BrandSummary?p.minPrice=" + Uri.EscapeDataString("0' OR '1'='1"), CommandsApi.Manager);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, bad.Status);
        Assert.Equal("paramInvalid", bad.SingleError().GetProperty("code").GetString());
        // A text parameter is data: inlined, it would list every brand.
        var text = await rt.Api.Get("/api/query/catalogue/BrandNames?p.brand=" + Uri.EscapeDataString("' OR '1'='1"), CommandsApi.Manager);
        Assert.Equal(HttpStatusCode.OK, text.Status);
        Assert.Empty(text.Body.GetProperty("items").EnumerateArray());
        // And the brand table is still there.
        Assert.Equal(3, (await rt.Api.Get("/api/query/catalogue/BrandCount", CommandsApi.Manager)).Body.GetProperty("items")[0].GetProperty("brands").GetInt32());
    }

    internal static async Task SoftDeletedRowsAreExcludedByTheDevelopersSql(bool postgres, bool sqlserver = false)
    {
        using var rt = new Runtime(postgres, null, sqlserver);
        var ids = await SqlReportData.Seed(rt.Api);
        Assert.Equal(HttpStatusCode.NoContent, (await rt.Api.Delete("Product", ids["L-9"], CommandsApi.Admin)).Status);
        var r = await rt.Api.Get("/api/query/catalogue/BrandSummary?p.minPrice=0", CommandsApi.Manager);
        var lumina = r.Body.GetProperty("items").EnumerateArray().Single(i => i.GetProperty("brand").GetString() == "Lumina");
        Assert.Equal(2, lumina.GetProperty("products").GetInt32());
        Assert.Equal("150.01", lumina.GetProperty("averagePrice").GetString());
    }

    // --- Failures ---

    /// <summary>A parameter the database echoes in its error stays out of the log. <paramref name="databaseMessage"/>
    /// is how the log words the database error: <c>(error code </c> on SQLite, <c>(SQLSTATE 22P02).</c> on PostgreSQL;
    /// <paramref name="wholeMessage"/> asserts the whole log line rather than its start, as the PostgreSQL test always did.</summary>
    internal static async Task ParameterizedDatabaseFailureLogsOnlyAValueFreeDiagnosticAndErrorCode(bool postgres, string databaseMessage,
        bool wholeMessage, bool sqlserver = false)
    {
        // The statement casts the text parameter to an integer, so the database fails on it and could echo it.
        using var rt = new Runtime(postgres, folder => File.WriteAllText(
            Path.Combine(folder, "features", "catalogue", sqlserver ? "BrandNames.sqlserver.sql" : postgres ? "BrandNames.postgresql.sql" : "BrandNames.sqlite.sql"),
            sqlserver
                ? "select cast(1 / (len(@brand) - len(@brand)) as varchar(10)) as brand from catalogue_brand b\n"
                : postgres
                    ? "select cast(cast(@brand as integer) as text) as brand from catalogue_brand b\n"
                    : "select abs(-9223372036854775807 - 1) + length(@brand) as brand from catalogue_brand b\n"), sqlserver);
        await rt.Api.Create("Brand", new { name = "Example" });
        const string value = "private-report-value";
        var response = await rt.Api.Get("/api/query/catalogue/BrandNames?p.brand=" + value, CommandsApi.Manager);
        Assert.Equal("Query Catalogue.BrandNames failed.", response.Error(HttpStatusCode.InternalServerError, "sqlQueryFailed"));
        var message = Assert.Single(rt.Logs.Messages, m => m.StartsWith("Sql query Catalogue.BrandNames failed: ", StringComparison.Ordinal));
        if (wholeMessage) Assert.Equal("Sql query Catalogue.BrandNames failed: Database query failed " + databaseMessage, message);
        else Assert.StartsWith("Sql query Catalogue.BrandNames failed: Database query failed " + databaseMessage, message);
        Assert.EndsWith(").", message);
        Assert.DoesNotContain(value, message, StringComparison.Ordinal);
        Assert.DoesNotContain("overflow", message, StringComparison.OrdinalIgnoreCase);
    }

    internal static async Task NormalizedParameterConversionFailureDoesNotLogTheValue(bool postgres, bool sqlserver = false)
    {
        using var rt = Failing(postgres, sqlserver);
        var response = await rt.Api.Get("/api/query/catalogue/BrandSummary?p.minPrice=0987.651", CommandsApi.Manager);
        Assert.Equal("Query Catalogue.BrandSummary failed.", response.Error(HttpStatusCode.InternalServerError, "sqlQueryFailed"));
        var message = Assert.Single(rt.Logs.Messages, m => m.StartsWith("Sql query Catalogue.BrandSummary failed at column brand: ", StringComparison.Ordinal));
        Assert.DoesNotContain("987.651", message, StringComparison.Ordinal);
    }

    /// <summary>A failing statement is a 500 without the database message, which only the log carries.
    /// <paramref name="databaseMessage"/> is what that log line says: <c>overflow</c> on SQLite, <c>division by zero</c> on
    /// PostgreSQL.</summary>
    internal static async Task DatabaseErrorIsA500WithoutItsMessageAndTheMessageIsLogged(bool postgres, string databaseMessage, bool sqlserver = false)
    {
        using var rt = Failing(postgres, sqlserver);
        await rt.Api.Create("Brand", new { name = CommandsApi.Unique("Overflow") });
        var r = await rt.Api.Get("/api/query/catalogue/BrandCount", CommandsApi.Manager);
        Assert.Equal("Query Catalogue.BrandCount failed.", r.Error(HttpStatusCode.InternalServerError, "sqlQueryFailed"));
        Assert.DoesNotContain(databaseMessage[(databaseMessage.LastIndexOf(' ') + 1)..], r.Text, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(RuntimeFactory.Commit, r.Commit);
        var line = Assert.Single(rt.Logs.Messages, m => m.StartsWith("Sql query Catalogue.BrandCount failed: ", StringComparison.Ordinal));
        Assert.Contains(databaseMessage, line, StringComparison.OrdinalIgnoreCase);
    }

    internal static async Task UnconvertibleValueIsA500AndTheLogNamesTheColumnButNotTheParameterValue(bool postgres, bool sqlserver = false)
    {
        using var rt = Failing(postgres, sqlserver);
        var r = await rt.Api.Get("/api/list/catalogue/BrandSummaryReport?p.minPrice=987.65", CommandsApi.Manager);
        Assert.Equal("Query Catalogue.BrandSummary failed.", r.Error(HttpStatusCode.InternalServerError, "sqlQueryFailed"));
        var line = Assert.Single(rt.Logs.Messages, m => m.StartsWith("Sql query Catalogue.BrandSummary failed at column brand: ", StringComparison.Ordinal));
        Assert.DoesNotContain("987.65", line, StringComparison.Ordinal);
        Assert.DoesNotContain("987.65", rt.Logs.Messages.Where(m => m.Contains("Sql query", StringComparison.Ordinal)).Aggregate("", (a, b) => a + b), StringComparison.Ordinal);
    }

    internal static async Task AFailedQueryLeavesTheRuntimeServing(bool postgres, bool sqlserver = false)
    {
        using var rt = Failing(postgres, sqlserver);
        _ = await rt.Api.Get("/api/query/catalogue/BrandCount", CommandsApi.Manager);
        var r = await rt.Api.Get("/api/query/catalogue/BrandNames", CommandsApi.Manager);
        Assert.Equal(HttpStatusCode.OK, r.Status);
    }
}
