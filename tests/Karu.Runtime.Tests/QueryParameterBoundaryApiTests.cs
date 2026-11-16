using System.Net;
using System.Text.Json;

namespace Karu.Runtime.Tests;

/// <summary>A sql-report copy with a YAML query over the int field warrantyMonths and a sql query with int and datetime
/// parameters, to exercise the parameter boundary contracts (add-sql-queries design D9) over HTTP.</summary>
internal static class BoundaryFixture
{
    public static void Prepare(string folder)
    {
        var dir = Path.Combine(folder, "features", "catalogue");
        var app = Path.Combine(dir, "catalogue.app.yaml");
        var text = File.ReadAllText(app);
        const string yaml = """
              WarrantyOver:
                from: Product
                params:
                  months: { type: int }
                select: [sku, name, warrantyMonths]
                where: { field: warrantyMonths, op: ge, value: { param: months } }
                orderBy: [sku]
              ParamProbe:
                sql: ParamProbe
                params:
                  count: { type: int }
                  since: { type: datetime }
                columns: { label: string }
                reads: [Brand]

            """;
        text = text.Replace("\n  BrandSummary:\n", "\n" + yaml + "\n  BrandSummary:\n");
        text = text.Replace("  BrandCount:   [Manager, Finance]", "  BrandCount:   [Manager, Finance]\n  ParamProbe:   [Manager]");
        File.WriteAllText(app, text);
        File.WriteAllText(Path.Combine(dir, "ParamProbe.sqlite.sql"),
            "select 'hit' as label from catalogue_brand b\n" +
            "where b.deleted_at is null and (@count is null or @count > 2147483647) and (@since is null or @since > '2026-03-01 00:00:00.000')\n" +
            "order by b.name\n");
        File.WriteAllText(Path.Combine(dir, "ParamProbe.postgresql.sql"),
            "select 'hit' as label from catalogue_brand b\n" +
            "where b.deleted_at is null and (@count is null or @count > 2147483647) and (@since is null or @since > timestamptz '2026-03-01 00:00:00+00')\n" +
            "order by b.name\n");
    }

    public static async Task Run(CommandsApi api)
    {
        var category = await api.Create("Category", new { name = "Audio" });
        var brand = await api.Create("Brand", new { name = "Lumina" });
        await api.Create("Product", SqlReportData.Product("W-1", "W-1", brand, category, "10.00"));

        async Task<Reply> Get(string path) => await api.Get(path, CommandsApi.Manager);
        static int Count(Reply r) => r.Body.GetProperty("items").GetArrayLength();
        static void Refused(Reply r, string field, string message)
        {
            Assert.True(r.Status == HttpStatusCode.UnprocessableEntity, $"expected 422, got {(int)r.Status}: {r.Text}");
            var e = r.SingleError();
            Assert.Equal(field, e.GetProperty("field").GetString());
            Assert.Equal("paramInvalid", e.GetProperty("code").GetString());
            Assert.Equal(message, e.GetProperty("message").GetString());
        }

        // YAML query: an int threshold above Int32 is a comparison value, not a stored int (the warranty is 24).
        foreach (var (months, rows) in new[]
                 { ("3000000000", 0), ("-3000000000", 1), ("9223372036854775807", 0), ("-9223372036854775808", 1), ("24", 1), ("25", 0) })
        {
            var r = await Get($"/api/query/catalogue/WarrantyOver?p.months={months}");
            Assert.True(r.Status == HttpStatusCode.OK, $"{months}: {(int)r.Status} {r.Text}");
            Assert.Equal(rows, Count(r));
        }
        Refused(await Get("/api/query/catalogue/WarrantyOver?p.months=9223372036854775808"), "p.months", "Months needs a whole number.");

        // sql query: the same Int64 range, and datetimes that need no more than millisecond precision.
        foreach (var count in new[] { "3000000000", "9223372036854775807" })
        {
            var r = await Get($"/api/query/catalogue/ParamProbe?p.count={count}");
            Assert.True(r.Status == HttpStatusCode.OK, $"{count}: {(int)r.Status} {r.Text}");
            Assert.Equal(1, Count(r));
        }
        Assert.Equal(0, Count(await Get("/api/query/catalogue/ParamProbe?p.count=-9223372036854775808")));

        const string message = "Since needs a date and time such as 2026-01-31T09:30:00Z.";
        // 0.0010000 s is exactly one millisecond (extra zero digits are fine) and the offset moves it to UTC first.
        foreach (var since in new[] { "2026-03-01T00:00:00.0010000Z", "2026-03-01T01:00:00.0010000+01:00", "2026-02-28T19:00:00.0010000-05:00" })
        {
            var r = await Get($"/api/query/catalogue/ParamProbe?p.since={Uri.EscapeDataString(since)}");
            Assert.True(r.Status == HttpStatusCode.OK, $"{since}: {(int)r.Status} {r.Text}");
            Assert.Equal(1, Count(r));
        }
        // Past the stored millisecond: refused on the sql query endpoint, never truncated or a 500.
        foreach (var since in new[] { "2026-03-01T00:00:00.0005Z", "2026-03-01T00:00:00.0000001Z", "2026-03-01T01:00:00.0010001+01:00" })
            Refused(await Get($"/api/query/catalogue/ParamProbe?p.since={Uri.EscapeDataString(since)}"), "p.since", message);
    }
}

/// <summary>Parameter boundary contracts of design D9 over HTTP on SQLite (the PostgreSQL run is below).</summary>
public class QueryParameterBoundaryApiTests
{
    private sealed class Factory() : LoggingRuntimeFactory("sql-report", BoundaryFixture.Prepare);

    [Fact]
    public async Task Int64_thresholds_and_submillisecond_datetimes_on_sqlite()
    {
        using var f = new Factory();
        await BoundaryFixture.Run(CommandsApi.For(f));
    }
}

public class PostgresQueryParameterBoundaryApiTests
{
    [PostgresFact]
    public async Task Int64_thresholds_and_submillisecond_datetimes_on_postgresql()
    {
        using var f = new PgSqlReportRuntimeFactory(BoundaryFixture.Prepare);
        await BoundaryFixture.Run(CommandsApi.For(f));
    }
}
