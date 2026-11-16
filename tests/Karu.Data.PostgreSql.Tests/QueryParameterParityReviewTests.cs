using Karu.Data.Query;
using Karu.Data.Query.SqlQueries;
using Karu.Metamodel;
using static Karu.Data.PostgreSql.Tests.TestSupport;

namespace Karu.Data.PostgreSql.Tests;

public class QueryParameterParityReviewTests
{
    [PostgresFact]
    public void Accepted_Int64_query_threshold_is_bound_without_storage_Int32_narrowing()
    {
        using var db = new PgSchema();
        using (var c = db.Open()) Exec(c, "CREATE TABLE probe (id INTEGER)");
        var query = SqlQueryKit.Query("SELECT 'accepted' AS result WHERE @n > 2147483647",
            [SqlQueryKit.Column("result", FieldType.String)], [SqlQueryKit.Param("n", FieldType.Int)]);
        var raw = new Dictionary<string, IReadOnlyList<string>> { ["n"] = ["3000000000"] };
        var parsed = QueryParams.Parse(query.QualifiedName, query.Params, raw);
        Assert.Empty(parsed.Errors);
        var service = new SqlQueryService(db.Provider);
        Assert.Equal(3000000000L, service.Prepare(query, parsed.Values).Parameters["n"]);
        Assert.Equal("accepted", Assert.Single(service.Run(query, parsed.Values).Items)["result"]);
    }

    private static SqlQueryDef Probe() => SqlQueryKit.Query("SELECT label AS result FROM probe WHERE stamp >= @since ORDER BY label",
        [SqlQueryKit.Column("result", FieldType.String)], [SqlQueryKit.Param("since", FieldType.DateTime)]);

    private static (IReadOnlyDictionary<string, object> Values, IReadOnlyList<QueryError> Errors) Parse(SqlQueryDef query, string since) =>
        QueryParams.Parse(query.QualifiedName, query.Params, new Dictionary<string, IReadOnlyList<string>> { ["since"] = [since] });

    [PostgresFact]
    public void Datetime_threshold_beyond_a_millisecond_is_refused_not_truncated()
    {
        var query = Probe();
        foreach (var since in new[] { "2026-03-01T00:00:00.0005Z", "2026-03-01T00:00:00.0000001Z", "2026-03-01T01:00:00.0010001+01:00" })
        {
            var error = Assert.Single(Parse(query, since).Errors);
            Assert.Equal(("p.since", QueryParams.InvalidCode, "Since needs a date and time such as 2026-01-31T09:30:00Z."),
                (error.Parameter, error.Code, error.Message));
        }
    }

    [PostgresFact]
    public void Datetime_threshold_of_exactly_a_millisecond_is_accepted_after_UTC_normalisation()
    {
        using var db = new PgSchema();
        using (var c = db.Open())
        {
            Exec(c, "CREATE TABLE probe (label TEXT, stamp timestamptz)");
            Exec(c, "INSERT INTO probe VALUES ('earlier', '2026-03-01 00:00:00.000+00'), ('later', '2026-03-01 00:00:00.001+00')");
        }
        var query = Probe();
        var service = new SqlQueryService(db.Provider);
        foreach (var since in new[] { "2026-03-01T00:00:00.0010000Z", "2026-03-01T01:00:00.0010000+01:00", "2026-02-28T19:00:00.001-05:00" })
        {
            var parsed = Parse(query, since);
            Assert.Empty(parsed.Errors);
            Assert.Equal(["later"], service.Run(query, parsed.Values).Items.Select(r => r["result"]));
        }
    }
}
