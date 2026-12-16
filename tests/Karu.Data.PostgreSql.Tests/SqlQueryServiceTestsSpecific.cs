using System.Data.Common;
using Karu.Data.Query.SqlQueries;
using Karu.Data.Records;
using Karu.Metamodel;
using static Karu.Data.PostgreSql.Tests.TestSupport;

namespace Karu.Data.PostgreSql.Tests;

/// <summary>The sql-query service tests that differ in data, SQL or error type from the other provider; the rest are in the shared <c>SqlQueryServiceTests</c>.</summary>
public class SqlQueryServiceTestsSpecific
{
    private static PgSchema Seeded()
    {
        var schema = new PgSchema();
        using var c = schema.Open();
        Exec(c, "CREATE TABLE catalogue_brand (id bigserial PRIMARY KEY, name text NOT NULL)");
        Exec(c, "INSERT INTO catalogue_brand (name) VALUES ('Lumina'), ('Nova'), ('Orbit')");
        Exec(c, "CREATE TABLE sale (id bigint PRIMARY KEY, placed date NOT NULL, amount numeric(12,2) NOT NULL, stamp timestamptz NOT NULL, flag boolean NOT NULL, qty bigint NOT NULL)");
        Exec(c, "INSERT INTO sale (id, placed, amount, stamp, flag, qty) VALUES " +
                "(1, '2026-02-28', 10.50, '2026-02-28 23:59:59.999+00', false, 1), " +
                "(2, '2026-03-01', 10.50, '2026-03-01 00:00:00+00', true, 2), " +
                "(3, '2026-03-01', 10.49, '2026-03-01 08:30:00+00', true, 3), " +
                "(4, '2026-03-02', 99.00, '2026-03-02 12:00:00+00', false, 4)");
        return schema;
    }

    private static SqlColumnDef Id() => SqlQueryKit.Column("id", FieldType.Int);

    [PostgresFact]
    public void Datetime_bool_int_and_ref_parameters_compare_as_stored()
    {
        using var db = Seeded();
        var query = SqlQueryKit.Query("SELECT id AS id FROM sale WHERE stamp >= @since AND flag = @flag AND qty >= @qty AND id <> @other ORDER BY id", [Id()],
            [SqlQueryKit.Param("since", FieldType.DateTime, true), SqlQueryKit.Param("flag", FieldType.Bool, true),
             SqlQueryKit.Param("qty", FieldType.Int, true), SqlQueryKit.Param("other", FieldType.Int, true)]);

        var result = new SqlQueryService(db.Provider).Run(query,
            SqlQueryKit.Values(("since", new DateTime(2026, 3, 1, 0, 0, 0, DateTimeKind.Utc)), ("flag", true), ("qty", 3L), ("other", 2L)));

        Assert.Equal([3], result.Items.Select(r => r["id"]));
    }

    [PostgresFact]
    public void Optional_parameter_left_out_binds_a_typed_null()
    {
        using var db = Seeded();
        var query = SqlQueryKit.Query("SELECT name AS brand FROM catalogue_brand WHERE (@brand IS NULL OR name = @brand) ORDER BY name",
            [SqlQueryKit.Column("brand", FieldType.String)], [SqlQueryKit.Param("brand", FieldType.String)]);
        var service = new SqlQueryService(db.Provider);

        Assert.Equal(["Lumina", "Nova", "Orbit"], service.Run(query, SqlQueryKit.Values()).Items.Select(r => r["brand"]));
        Assert.Equal(["Nova"], service.Run(query, SqlQueryKit.Values(("brand", "Nova"))).Items.Select(r => r["brand"]));
    }

    [PostgresTheory]
    [InlineData(FieldType.String, "name = @p::text")]
    [InlineData(FieldType.Int, "id >= @p")]
    [InlineData(FieldType.Decimal, "amount >= @p")]
    [InlineData(FieldType.Bool, "flag = @p")]
    [InlineData(FieldType.Date, "placed >= @p")]
    [InlineData(FieldType.DateTime, "stamp >= @p")]
    public void An_omitted_parameter_of_every_type_is_a_typed_null(FieldType type, string comparison)
    {
        using var db = Seeded();
        var table = type == FieldType.String ? "catalogue_brand" : "sale";
        var query = SqlQueryKit.Query($"SELECT COUNT(*) AS n FROM {table} WHERE (@p IS NULL OR {comparison})",
            [SqlQueryKit.Column("n", FieldType.Int)], [SqlQueryKit.Param("p", type)]);

        var row = Assert.Single(new SqlQueryService(db.Provider).Run(query, SqlQueryKit.Values()).Items);

        Assert.Equal(type == FieldType.String ? 3 : 4, row["n"]);
    }

    [PostgresFact]
    public void Values_are_converted_to_the_declared_types_and_formatted_for_json()
    {
        using var db = Seeded();
        var columns = new[]
        {
            SqlQueryKit.Column("n", FieldType.Int), SqlQueryKit.Column("total", FieldType.Int), SqlQueryKit.Column("average", FieldType.Decimal),
            SqlQueryKit.Column("flag", FieldType.Bool), SqlQueryKit.Column("day", FieldType.Date), SqlQueryKit.Column("at", FieldType.DateTime),
            SqlQueryKit.Column("missing", FieldType.String),
        };
        // COUNT is bigint, SUM(bigint) numeric, AVG(numeric) numeric with many decimals.
        var query = SqlQueryKit.Query(
            "SELECT COUNT(id) AS n, SUM(qty) AS total, AVG(amount) AS average, bool_or(flag) AS flag, MAX(placed) AS day, MAX(stamp) AS at, NULL::text AS missing FROM sale WHERE id IN (1, 2)",
            columns);

        var row = Assert.Single(new SqlQueryService(db.Provider).Run(query, SqlQueryKit.Values()).Items);

        Assert.Equal(["n", "total", "average", "flag", "day", "at", "missing"], row.Keys);
        Assert.Equal(2, row["n"]);
        Assert.Equal(3, row["total"]);
        Assert.Equal(10.50m, row["average"]);
        Assert.Equal(true, row["flag"]);
        Assert.Equal(new DateOnly(2026, 3, 1), row["day"]);
        Assert.Equal(new DateTime(2026, 3, 1, 0, 0, 0, DateTimeKind.Utc), row["at"]);
        Assert.Null(row["missing"]);
        var json = columns.ToDictionary(c => c.Name, c => RecordJson.Format(c.Field, row[c.Name]));
        Assert.Equal(3, json["total"]);
        Assert.Equal("10.50", json["average"]);
        Assert.Equal("2026-03-01", json["day"]);
        Assert.Equal("2026-03-01T00:00:00.000Z", json["at"]);
    }

    [PostgresFact]
    public void The_average_of_100_00_and_200_02_is_150_01()
    {
        using var db = Seeded();
        var query = SqlQueryKit.Query("SELECT AVG(v) AS \"averagePrice\" FROM (VALUES (100.00::numeric(12,2)), (200.02::numeric(12,2))) t(v)",
            [SqlQueryKit.Column("averagePrice", FieldType.Decimal)]);

        var row = Assert.Single(new SqlQueryService(db.Provider).Run(query, SqlQueryKit.Values()).Items);

        Assert.Equal("150.01", RecordJson.Format(SqlQueryKit.Synthetic("averagePrice", FieldType.Decimal), row["averagePrice"]));
    }

    [PostgresFact]
    public void A_database_error_becomes_a_failure_with_the_query_name_and_the_database_message_inside()
    {
        using var db = Seeded();
        var query = SqlQueryKit.Query("SELECT x AS id FROM no_such_table", [Id()], name: "Broken");

        var error = Assert.Throws<SqlQueryFailedException>(() => new SqlQueryService(db.Provider).Run(query, SqlQueryKit.Values()));

        Assert.Equal("Query Catalogue.Broken failed.", error.Message);
        Assert.Null(error.Column);
        var inner = Assert.IsAssignableFrom<DbException>(error.InnerException);
        Assert.Equal("42P01", inner.SqlState);
        Assert.Contains("no_such_table", inner.Message);
    }

    [PostgresFact]
    public void A_data_modifying_cte_is_refused_and_every_brand_is_still_there()
    {
        using var db = Seeded();
        var query = SqlQueryKit.Query("WITH d AS (DELETE FROM catalogue_brand RETURNING name) SELECT name AS brand FROM d",
            [SqlQueryKit.Column("brand", FieldType.String)]);

        var error = Assert.Throws<SqlQueryFailedException>(() => new SqlQueryService(db.Provider).Run(query, SqlQueryKit.Values()));

        Assert.Equal("25006", Assert.IsAssignableFrom<DbException>(error.InnerException).SqlState);
        using var c = db.Open();
        Assert.Equal(3L, Scalar(c, "SELECT COUNT(*) FROM catalogue_brand"));
    }
}
