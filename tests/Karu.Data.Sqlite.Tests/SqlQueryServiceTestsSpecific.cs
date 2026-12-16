using System.Data.Common;
using Karu.Data.Query.SqlQueries;
using Karu.Data.Records;
using Karu.Metamodel;
using static Karu.Data.Sqlite.Tests.TestSupport;

namespace Karu.Data.Sqlite.Tests;

/// <summary>The sql-query service tests that differ in data, SQL or error type from the other provider; the rest are in the shared <c>SqlQueryServiceTests</c>.</summary>
public class SqlQueryServiceTestsSpecific
{
    private static DbException SqliteError(Exception? e) { Assert.Equal("SqliteException", e!.GetType().Name); return (DbException)e; }

    private static TempDb Seeded()
    {
        var db = new TempDb();
        using var c = db.Open();
        Exec(c, "CREATE TABLE catalogue_brand (id INTEGER PRIMARY KEY, name TEXT NOT NULL)");
        Exec(c, "INSERT INTO catalogue_brand (name) VALUES ('Lumina'), ('Nova'), ('Orbit')");
        Exec(c, "CREATE TABLE sale (id INTEGER PRIMARY KEY, placed TEXT NOT NULL, amount REAL NOT NULL, stamp TEXT NOT NULL, flag INTEGER NOT NULL)");
        Exec(c, "INSERT INTO sale (id, placed, amount, stamp, flag) VALUES " +
                "(1, '2026-02-28', 10.50, '2026-02-28 23:59:59.999', 0), " +
                "(2, '2026-03-01', 10.50, '2026-03-01 00:00:00.000', 1), " +
                "(3, '2026-03-01', 10.49, '2026-03-01 08:30:00.000', 1), " +
                "(4, '2026-03-02', 99.00, '2026-03-02 12:00:00.000', 0)");
        return db;
    }

    private static SqlColumnDef Id() => SqlQueryKit.Column("id", FieldType.Int);

    [Fact]
    public void Datetime_and_bool_parameters_compare_as_stored()
    {
        using var db = Seeded();
        var query = SqlQueryKit.Query("SELECT id AS id FROM sale WHERE stamp >= @since AND flag = @flag ORDER BY id", [Id()],
            [SqlQueryKit.Param("since", FieldType.DateTime, true), SqlQueryKit.Param("flag", FieldType.Bool, true)]);

        var result = new SqlQueryService(db.Provider).Run(query,
            SqlQueryKit.Values(("since", new DateTime(2026, 3, 1, 0, 0, 0, DateTimeKind.Utc)), ("flag", true)));

        Assert.Equal([2, 3], result.Items.Select(r => r["id"]));
    }

    [Fact]
    public void Optional_parameter_left_out_binds_null()
    {
        using var db = Seeded();
        var query = SqlQueryKit.Query("SELECT name AS brand FROM catalogue_brand WHERE (@brand IS NULL OR name = @brand) ORDER BY name",
            [SqlQueryKit.Column("brand", FieldType.String)], [SqlQueryKit.Param("brand", FieldType.String)]);
        var service = new SqlQueryService(db.Provider);

        Assert.Equal(["Lumina", "Nova", "Orbit"], service.Run(query, SqlQueryKit.Values()).Items.Select(r => r["brand"]));
        Assert.Equal(["Nova"], service.Run(query, SqlQueryKit.Values(("brand", "Nova"))).Items.Select(r => r["brand"]));
    }

    [Fact]
    public void Values_are_converted_to_the_declared_types_and_formatted_for_json()
    {
        using var db = Seeded();
        var columns = new[]
        {
            SqlQueryKit.Column("n", FieldType.Int), SqlQueryKit.Column("average", FieldType.Decimal),
            SqlQueryKit.Column("flag", FieldType.Bool), SqlQueryKit.Column("day", FieldType.Date), SqlQueryKit.Column("at", FieldType.DateTime),
            SqlQueryKit.Column("missing", FieldType.String),
        };
        var query = SqlQueryKit.Query(
            "SELECT COUNT(id) AS n, AVG(amount) AS average, MAX(flag) AS flag, MAX(placed) AS day, MAX(stamp) AS at, NULL AS missing FROM sale WHERE id IN (1, 2)",
            columns);

        var row = Assert.Single(new SqlQueryService(db.Provider).Run(query, SqlQueryKit.Values()).Items);

        Assert.Equal(["n", "average", "flag", "day", "at", "missing"], row.Keys);
        Assert.Equal(2, row["n"]);
        Assert.Equal(10.50m, row["average"]);
        Assert.Equal(true, row["flag"]);
        Assert.Equal(new DateOnly(2026, 3, 1), row["day"]);
        Assert.Equal(new DateTime(2026, 3, 1, 0, 0, 0, DateTimeKind.Utc), row["at"]);
        Assert.Null(row["missing"]);
        var json = columns.ToDictionary(c => c.Name, c => RecordJson.Format(c.Field, row[c.Name]));
        Assert.Equal(2, json["n"]);
        Assert.Equal("10.50", json["average"]);
        Assert.Equal("2026-03-01", json["day"]);
        Assert.Equal("2026-03-01T00:00:00.000Z", json["at"]);
    }

    [Fact]
    public void A_database_error_becomes_a_failure_with_the_query_name_and_the_database_message_inside()
    {
        using var db = Seeded();
        var query = SqlQueryKit.Query("SELECT x AS id FROM no_such_table", [Id()], name: "Broken");

        var error = Assert.Throws<SqlQueryFailedException>(() => new SqlQueryService(db.Provider).Run(query, SqlQueryKit.Values()));

        Assert.Equal("Query Catalogue.Broken failed.", error.Message);
        Assert.Null(error.Column);
        var inner = SqliteError(error.InnerException);
        Assert.Contains("no_such_table", inner.Message);
    }

    [Fact]
    public void A_statement_that_writes_is_refused_and_the_table_is_unchanged()
    {
        using var db = Seeded();
        var query = SqlQueryKit.Query("INSERT INTO catalogue_brand (name) VALUES ('Intruder') RETURNING id AS id", [Id()]);

        var error = Assert.Throws<SqlQueryFailedException>(() => new SqlQueryService(db.Provider).Run(query, SqlQueryKit.Values()));

        SqliteError(error.InnerException);
        using var c = db.Open();
        Assert.Equal(3L, Scalar(c, "SELECT COUNT(*) FROM catalogue_brand"));
    }
}
