using System.Diagnostics;
using Karu.Data.Query.SqlQueries;
using Karu.Metamodel;
using static Karu.Data.Sqlite.Tests.TestSupport;

namespace Karu.Data.Sqlite.Tests;

public class SqlColumnCheckTests
{
    private static IReadOnlyList<SqlColumnProblem> Check(TempDb db, params SqlQueryDef[] queries) =>
        SqlColumnCheck.Check(db.Provider, SqlQueryKit.Model(queries));

    private static TempDb Seeded()
    {
        var db = new TempDb();
        using var c = db.Open();
        Exec(c, "CREATE TABLE catalogue_product (id INTEGER PRIMARY KEY, name TEXT, price REAL)");
        Exec(c, "INSERT INTO catalogue_product (name, price) VALUES ('a', 1), ('b', 2)");
        return db;
    }

    [Fact]
    public void The_check_prepares_without_executing_the_statement()
    {
        // D10: the recursive count runs for minutes if SQLite steps it; the driver's SchemaOnly does step (measured), so the SQLite provider prepares through sqlite3_prepare_v2.
        using var db = Seeded();
        var query = SqlQueryKit.Query(
            "WITH RECURSIVE c(x) AS (SELECT 1 UNION ALL SELECT x + 1 FROM c WHERE x < 100000000) SELECT count(*) AS n FROM c",
            [SqlQueryKit.Column("n", FieldType.Int)]);

        var watch = Stopwatch.StartNew();
        var problems = Check(db, query);
        watch.Stop();

        Assert.Empty(problems);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(2), $"took {watch.Elapsed}");
    }

    [Fact]
    public void A_matching_file_has_no_problem_whatever_the_column_order()
    {
        using var db = Seeded();
        var query = SqlQueryKit.Query("SELECT name AS brand, COUNT(id) AS products FROM catalogue_product WHERE price >= @minPrice GROUP BY name",
            [SqlQueryKit.Column("products", FieldType.Int), SqlQueryKit.Column("brand", FieldType.String)],
            [SqlQueryKit.Param("minPrice", FieldType.Decimal, true)]);

        Assert.Empty(Check(db, query));
    }

    [Fact]
    public void Column_renamed_in_the_file_names_the_file_the_missing_and_the_undeclared_column()
    {
        using var db = Seeded();
        var query = SqlQueryKit.Query("SELECT name AS brand, COUNT(id) AS productCount FROM catalogue_product GROUP BY name",
            [SqlQueryKit.Column("brand", FieldType.String), SqlQueryKit.Column("products", FieldType.Int)], name: "BrandSummary");

        var problem = Assert.Single(Check(db, query));

        Assert.Same(query, problem.Query);
        Assert.Equal("features/catalogue/BrandSummary.sqlite.sql", problem.File);
        Assert.Null(problem.Line);
        Assert.Equal("features/catalogue/BrandSummary.sqlite.sql returns different columns than declared: missing 'products'; undeclared 'productCount'", problem.Message);
    }

    [Fact]
    public void A_name_that_differs_only_in_case_gets_the_write_as_hint()
    {
        using var db = Seeded();
        var query = SqlQueryKit.Query("SELECT AVG(price) AS averageprice FROM catalogue_product", [SqlQueryKit.Column("averagePrice", FieldType.Decimal)]);

        var problem = Assert.Single(Check(db, query));

        Assert.Contains("missing 'averagePrice'; undeclared 'averageprice'", problem.Message);
        Assert.EndsWith("('averageprice' differs from 'averagePrice' only in case; write AS averagePrice)", problem.Message);
    }

    [Fact]
    public void An_unnamed_expression_column_gets_the_add_as_hint()
    {
        using var db = Seeded();
        var query = SqlQueryKit.Query("SELECT name AS brand, COUNT(id) FROM catalogue_product GROUP BY name",
            [SqlQueryKit.Column("brand", FieldType.String), SqlQueryKit.Column("products", FieldType.Int)]);

        var problem = Assert.Single(Check(db, query));

        Assert.Contains("missing 'products'; undeclared 'COUNT(id)'", problem.Message);
        Assert.EndsWith("('COUNT(id)' is an expression without a name; add AS products)", problem.Message);
    }

    [Fact]
    public void A_syntax_error_is_a_problem_with_the_database_message()
    {
        using var db = Seeded();
        var query = SqlQueryKit.Query("SELECT name AS brand\nFROM WHERE", [SqlQueryKit.Column("brand", FieldType.String)], name: "Broken");

        var problem = Assert.Single(Check(db, query));

        Assert.StartsWith("the database cannot prepare features/catalogue/Broken.sqlite.sql: ", problem.Message);
        Assert.Contains("syntax error", problem.Message);
    }

    [Fact]
    public void A_statement_that_fails_only_when_executed_is_not_a_problem_and_reads_no_row()
    {
        using var db = Seeded();
        var query = SqlQueryKit.Query("SELECT abs(-9223372036854775808) AS n FROM catalogue_product", [SqlQueryKit.Column("n", FieldType.Int)]);

        Assert.Empty(Check(db, query));
    }

    [Fact]
    public void Each_query_is_checked_and_a_query_without_a_file_for_the_dialect_is_reported()
    {
        using var db = Seeded();
        var good = SqlQueryKit.Query("SELECT 1 AS id", [SqlQueryKit.Column("id", FieldType.Int)], name: "Good");
        var other = SqlQueryKit.Query("SELECT 1 AS id", [SqlQueryKit.Column("id", FieldType.Int)], name: "Other", dialect: "postgresql");

        var problem = Assert.Single(Check(db, good, other));

        Assert.Same(other, problem.Query);
        Assert.Contains("no file for dialect 'sqlite'", problem.Message);
    }
}
