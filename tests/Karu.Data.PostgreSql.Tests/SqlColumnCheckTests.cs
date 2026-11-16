using System.Diagnostics;
using Karu.Data.Query.SqlQueries;
using Karu.Metamodel;
using static Karu.Data.PostgreSql.Tests.TestSupport;

namespace Karu.Data.PostgreSql.Tests;

public class SqlColumnCheckTests
{
    private static IReadOnlyList<SqlColumnProblem> Check(PgSchema schema, params SqlQueryDef[] queries) =>
        SqlColumnCheck.Check(schema.Provider, SqlQueryKit.Model(queries));

    private static PgSchema Seeded()
    {
        var schema = new PgSchema();
        using var c = schema.Open();
        Exec(c, "CREATE TABLE catalogue_product (id bigserial PRIMARY KEY, name text, price numeric(12,2))");
        Exec(c, "INSERT INTO catalogue_product (name, price) VALUES ('a', 1), ('b', 2)");
        return schema;
    }

    [PostgresFact]
    public void Schema_only_does_not_execute_the_statement()
    {
        // D10: pg_sleep(10) would take ten seconds if the statement ran.
        using var schema = Seeded();
        var query = SqlQueryKit.Query("SELECT 1 AS n FROM pg_sleep(10)", [SqlQueryKit.Column("n", FieldType.Int)]);

        var watch = Stopwatch.StartNew();
        var problems = Check(schema, query);
        watch.Stop();

        Assert.Empty(problems);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(2), $"took {watch.Elapsed}");
    }

    [PostgresFact]
    public void A_matching_file_has_no_problem_whatever_the_column_order()
    {
        using var schema = Seeded();
        var query = SqlQueryKit.Query("SELECT name AS brand, COUNT(id) AS products FROM catalogue_product WHERE price >= @minPrice GROUP BY name",
            [SqlQueryKit.Column("products", FieldType.Int), SqlQueryKit.Column("brand", FieldType.String)],
            [SqlQueryKit.Param("minPrice", FieldType.Decimal, true)]);

        Assert.Empty(Check(schema, query));
    }

    [PostgresFact]
    public void Column_renamed_in_the_file_names_the_file_the_missing_and_the_undeclared_column()
    {
        using var schema = Seeded();
        var query = SqlQueryKit.Query("SELECT name AS brand, COUNT(id) AS \"productCount\" FROM catalogue_product GROUP BY name",
            [SqlQueryKit.Column("brand", FieldType.String), SqlQueryKit.Column("products", FieldType.Int)], name: "BrandSummary");

        var problem = Assert.Single(Check(schema, query));

        Assert.Same(query, problem.Query);
        Assert.Equal("features/catalogue/BrandSummary.postgresql.sql", problem.File);
        Assert.Null(problem.Line);
        Assert.Equal("features/catalogue/BrandSummary.postgresql.sql returns different columns than declared: missing 'products'; undeclared 'productCount'", problem.Message);
    }

    [PostgresFact]
    public void An_unquoted_alias_is_folded_and_gets_the_quote_it_hint()
    {
        using var schema = Seeded();
        var query = SqlQueryKit.Query("SELECT AVG(price) AS averagePrice FROM catalogue_product", [SqlQueryKit.Column("averagePrice", FieldType.Decimal)]);

        var problem = Assert.Single(Check(schema, query));

        Assert.Contains("missing 'averagePrice'; undeclared 'averageprice'", problem.Message);
        Assert.EndsWith("('averageprice' differs from 'averagePrice' only in case; PostgreSQL folds unquoted names to lower case; write AS \"averagePrice\")", problem.Message);
    }

    [PostgresFact]
    public void A_syntax_error_is_reported_with_the_line_in_the_file()
    {
        using var schema = Seeded();
        var query = SqlQueryKit.Query("SELECT name AS brand\nFROM catalogue_product\nWHERE price >= @minPrice\n  AND nme = 'x'",
            [SqlQueryKit.Column("brand", FieldType.String)], [SqlQueryKit.Param("minPrice", FieldType.Decimal, true)], name: "Broken");

        var problem = Assert.Single(Check(schema, query));

        Assert.Equal(4, problem.Line);
        Assert.Equal("features/catalogue/Broken.postgresql.sql", problem.File);
        Assert.Equal("the database cannot prepare features/catalogue/Broken.postgresql.sql: column \"nme\" does not exist", problem.Message);
    }

    [PostgresFact]
    public void The_line_counts_parameters_that_Npgsql_rewrites_and_skips_strings_and_comments()
    {
        using var schema = Seeded();
        var text = "-- @minPrice in a comment\nSELECT name AS brand, '@minPrice\n' AS note, @minPrice AS min\nFROM catalogue_product\nWHERE bogus_column > 1";
        var query = SqlQueryKit.Query(text, [SqlQueryKit.Column("brand", FieldType.String)],
            [SqlQueryKit.Param("minPrice", FieldType.Decimal)]);

        var problem = Assert.Single(Check(schema, query));

        Assert.Equal(5, problem.Line);
    }

    [Theory]
    [InlineData("SELECT 1", 1, 1)]
    [InlineData("SELECT 1\nFROM x", 10, 2)]
    [InlineData("SELECT @a,\n@b\nFROM x", 14, 2)] // sent as "SELECT $1,\n$2\nFROM x": character 14 is the newline ending line 2
    [InlineData("SELECT @a,\n@b\nFROM x", 15, 3)] // the F of FROM
    public void Line_at_server_position_maps_a_position_to_a_line(string text, int position, int expected)
    {
        Assert.Equal(expected, SqlColumnCheck.LineAtServerPosition(text, position, new HashSet<string> { "a", "b" }));
    }

    [PostgresFact]
    public void A_statement_that_fails_only_when_executed_is_not_a_problem_and_reads_no_row()
    {
        using var schema = Seeded();
        var query = SqlQueryKit.Query("SELECT 1 / (id - id) AS n FROM catalogue_product", [SqlQueryKit.Column("n", FieldType.Int)]);

        Assert.Empty(Check(schema, query));
    }

    [PostgresFact]
    public void Each_query_is_checked_and_a_query_without_a_file_for_the_dialect_is_reported()
    {
        using var schema = Seeded();
        var good = SqlQueryKit.Query("SELECT 1 AS id", [SqlQueryKit.Column("id", FieldType.Int)], name: "Good");
        var other = SqlQueryKit.Query("SELECT 1 AS id", [SqlQueryKit.Column("id", FieldType.Int)], name: "Other", dialect: "sqlite");

        var problem = Assert.Single(Check(schema, good, other));

        Assert.Same(other, problem.Query);
        Assert.Contains("no file for dialect 'postgresql'", problem.Message);
    }
}
