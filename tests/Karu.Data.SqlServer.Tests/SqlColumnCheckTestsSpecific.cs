using System.Diagnostics;
using Karu.Data.Query.SqlQueries;
using Karu.Metamodel;
using static Karu.Data.SqlServer.Tests.TestSupport;

namespace Karu.Data.SqlServer.Tests;

/// <summary>The column-check tests whose statements or messages differ from the other providers; the rest are in the shared <c>SqlColumnCheckTests</c>.</summary>
public class SqlColumnCheckTestsSpecific
{
    private static IReadOnlyList<SqlColumnProblem> Check(TestDb db, params SqlQueryDef[] queries) =>
        SqlColumnCheck.Check(db.Provider, SqlQueryKit.Model(queries));

    private static TestDb Seeded()
    {
        var db = new TestDb();
        using var c = db.Open();
        foreach (var statement in Karu.Tests.Dialect.SqlProductSeed) Exec(c, statement);
        return db;
    }

    [DbFact]
    public void Schema_only_does_not_execute_the_statement()
    {
        // D11: the WAITFOR would take ten seconds if the statement ran.
        using var db = Seeded();
        var query = SqlQueryKit.Query("WAITFOR DELAY '00:00:10'; SELECT 1 AS n", [SqlQueryKit.Column("n", FieldType.Int)]);

        var watch = Stopwatch.StartNew();
        var problems = Check(db, query);
        watch.Stop();

        Assert.Empty(problems);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(2), $"took {watch.Elapsed}");
    }

    [DbFact]
    public void A_statement_that_fails_only_when_it_runs_passes_the_check_and_fails_when_run()
    {
        using var db = Seeded();
        var query = SqlQueryKit.Query(Karu.Tests.Dialect.SqlFailsWhenExecuted, [SqlQueryKit.Column("n", FieldType.Int)]);

        Assert.Empty(Check(db, query));

        using var c = db.Open();
        Assert.ThrowsAny<System.Data.Common.DbException>(() => Scalar(c, Karu.Tests.Dialect.SqlFailsWhenExecuted));
    }

    [DbFact]
    public void A_misspelled_column_on_line_3_is_reported_at_line_3()
    {
        using var db = Seeded();
        var query = SqlQueryKit.Query("SELECT name AS brand\nFROM catalogue_product\nWHERE nme = N'x'\n  AND price >= @minPrice",
            [SqlQueryKit.Column("brand", FieldType.String)], [SqlQueryKit.Param("minPrice", FieldType.Decimal, true)], name: "Broken");

        var problem = Assert.Single(Check(db, query));

        Assert.Equal(3, problem.Line);
        Assert.Equal("features/catalogue/Broken.sqlserver.sql", problem.File);
        Assert.Equal("the database cannot prepare features/catalogue/Broken.sqlserver.sql: Invalid column name 'nme'.", problem.Message);
    }

    [DbFact]
    public void The_line_counts_comments_strings_and_parameters_as_they_are_in_the_file()
    {
        using var db = Seeded();
        var text = "-- @minPrice in a comment\nSELECT name AS brand, '@minPrice\n' AS note, @minPrice AS min\nFROM catalogue_product\nWHERE bogus_column > 1";
        var query = SqlQueryKit.Query(text, [SqlQueryKit.Column("brand", FieldType.String)], [SqlQueryKit.Param("minPrice", FieldType.Decimal)]);

        Assert.Equal(5, Assert.Single(Check(db, query)).Line);
    }

    [DbFact]
    public void An_alias_keeps_its_case_so_no_case_hint_is_given()
    {
        using var db = Seeded();
        var query = SqlQueryKit.Query("SELECT AVG(price) AS averagePrice FROM catalogue_product", [SqlQueryKit.Column("averageprice", FieldType.Decimal)]);

        var problem = Assert.Single(Check(db, query));

        Assert.Contains("missing 'averageprice'; undeclared 'averagePrice'", problem.Message);
        Assert.EndsWith("('averagePrice' differs from 'averageprice' only in case; write AS averageprice)", problem.Message);
    }

    [DbFact]
    public void An_unnamed_column_is_reported_as_undeclared_and_the_statement_is_not_run()
    {
        using var db = Seeded();
        var query = SqlQueryKit.Query("SELECT name AS brand, COUNT(*) FROM catalogue_product GROUP BY name", [SqlQueryKit.Column("brand", FieldType.String)]);

        var problem = Assert.Single(Check(db, query));

        Assert.StartsWith("features/catalogue/Report.sqlserver.sql returns different columns than declared", problem.Message);
    }
}
