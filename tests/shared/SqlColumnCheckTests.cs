using Karu.Data.Query.SqlQueries;
using Karu.Metamodel;
using static Karu.Tests.TestSupport;

namespace Karu.Tests;

public class SqlColumnCheckTests
{
    private static IReadOnlyList<SqlColumnProblem> Check(TestDb db, params SqlQueryDef[] queries) =>
        SqlColumnCheck.Check(db.Provider, SqlQueryKit.Model(queries));

    private static TestDb Seeded()
    {
        var db = new TestDb();
        using var c = db.Open();
        foreach (var statement in Dialect.SqlProductSeed) Exec(c, statement);
        return db;
    }

    [DbFact]
    public void A_matching_file_has_no_problem_whatever_the_column_order()
    {
        using var db = Seeded();
        var query = SqlQueryKit.Query("SELECT name AS brand, COUNT(id) AS products FROM catalogue_product WHERE price >= @minPrice GROUP BY name",
            [SqlQueryKit.Column("products", FieldType.Int), SqlQueryKit.Column("brand", FieldType.String)],
            [SqlQueryKit.Param("minPrice", FieldType.Decimal, true)]);

        Assert.Empty(Check(db, query));
    }

    [DbFact]
    public void Column_renamed_in_the_file_names_the_file_the_missing_and_the_undeclared_column()
    {
        using var db = Seeded();
        var query = SqlQueryKit.Query($"SELECT name AS brand, COUNT(id) AS {Dialect.SqlMixedCaseAlias("productCount")} FROM catalogue_product GROUP BY name",
            [SqlQueryKit.Column("brand", FieldType.String), SqlQueryKit.Column("products", FieldType.Int)], name: "BrandSummary");

        var problem = Assert.Single(Check(db, query));

        Assert.Same(query, problem.Query);
        Assert.Equal($"features/catalogue/BrandSummary.{Dialect.Name}.sql", problem.File);
        Assert.Null(problem.Line);
        Assert.Equal($"features/catalogue/BrandSummary.{Dialect.Name}.sql returns different columns than declared: missing 'products'; undeclared 'productCount'", problem.Message);
    }

    [DbFact]
    public void A_statement_that_fails_only_when_executed_is_not_a_problem_and_reads_no_row()
    {
        using var db = Seeded();
        var query = SqlQueryKit.Query(Dialect.SqlFailsWhenExecuted, [SqlQueryKit.Column("n", FieldType.Int)]);

        Assert.Empty(Check(db, query));
    }

    [DbFact]
    public void Each_query_is_checked_and_a_query_without_a_file_for_the_dialect_is_reported()
    {
        using var db = Seeded();
        var good = SqlQueryKit.Query("SELECT 1 AS id", [SqlQueryKit.Column("id", FieldType.Int)], name: "Good");
        var other = SqlQueryKit.Query("SELECT 1 AS id", [SqlQueryKit.Column("id", FieldType.Int)], name: "Other", dialect: Dialect.SqlOtherDialect);

        var problem = Assert.Single(Check(db, good, other));

        Assert.Same(other, problem.Query);
        Assert.Contains($"no file for dialect '{Dialect.Name}'", problem.Message);
    }
}
