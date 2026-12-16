using Karu.Data.Query.SqlQueries;
using Karu.Metamodel;
using static Karu.Tests.TestSupport;

namespace Karu.Tests;

public class SqlQueryServiceTests
{
    private static TestDb Seeded()
    {
        var db = new TestDb();
        using var c = db.Open();
        foreach (var statement in Dialect.SqlServiceSeed) Exec(c, statement);
        return db;
    }

    private static SqlColumnDef Id() => SqlQueryKit.Column("id", FieldType.Int);

    [DbFact]
    public void Decimal_parameter_keeps_precision_beyond_the_synthetic_field_scale()
    {
        using var db = Seeded();
        const string sql = "SELECT id AS id FROM sale WHERE amount >= @min ORDER BY id";
        var query = SqlQueryKit.Query(sql, [Id()], [SqlQueryKit.Param("min", FieldType.Decimal)]);
        var service = new SqlQueryService(db.Provider);
        var values = SqlQueryKit.Values(("min", 10.495m));
        Assert.Equal(sql, service.Prepare(query, values).Sql);
        Assert.Equal(Dialect.SqlDecimalParameter(10.495m), service.Prepare(query, values).Parameters["min"]);
        Assert.Equal([1, 2, 4], service.Run(query, values).Items.Select(r => r["id"]));
    }

    [DbFact]
    public void Prepare_returns_the_file_text_unchanged_with_the_values_as_parameters()
    {
        using var db = Seeded();
        const string sql = "SELECT id AS id FROM sale WHERE placed >= @from AND amount >= @min AND (@flag IS NULL OR flag = @flag)\n-- end\n";
        var query = SqlQueryKit.Query(sql, [Id()],
            [SqlQueryKit.Param("from", FieldType.Date), SqlQueryKit.Param("min", FieldType.Decimal), SqlQueryKit.Param("flag", FieldType.Bool)]);

        var compiled = new SqlQueryService(db.Provider).Prepare(query,
            SqlQueryKit.Values(("from", new DateOnly(2026, 3, 1)), ("min", 10.50m)));

        Assert.Equal(sql, compiled.Sql);
        Assert.Equal(["from", "min", "flag"], compiled.Parameters.Keys);
        Assert.Equal(Dialect.SqlDateParameter(new DateOnly(2026, 3, 1)), compiled.Parameters["from"]);
        Assert.Equal(Dialect.SqlDecimalParameter(10.50m), compiled.Parameters["min"]);
        Assert.Null(compiled.Parameters["flag"]);
    }

    [DbFact]
    public void Date_and_decimal_parameters_include_the_boundary_row()
    {
        using var db = Seeded();
        var query = SqlQueryKit.Query("SELECT id AS id FROM sale WHERE placed >= @from AND amount >= @min ORDER BY id", [Id()],
            [SqlQueryKit.Param("from", FieldType.Date, true), SqlQueryKit.Param("min", FieldType.Decimal, true)]);

        var result = new SqlQueryService(db.Provider).Run(query,
            SqlQueryKit.Values(("from", new DateOnly(2026, 3, 1)), ("min", 10.50m)));

        Assert.Equal([2, 4], result.Items.Select(r => r["id"]));
        Assert.False(result.Truncated);
    }

    [DbFact]
    public void Truncated_result_holds_the_first_rows_in_sql_order()
    {
        using var db = Seeded();
        var query = SqlQueryKit.Query("SELECT name AS brand FROM catalogue_brand ORDER BY name DESC", [SqlQueryKit.Column("brand", FieldType.String)], maxRows: 2);

        var result = new SqlQueryService(db.Provider).Run(query, SqlQueryKit.Values());

        Assert.Equal(["Orbit", "Nova"], result.Items.Select(r => r["brand"]));
        Assert.True(result.Truncated);
    }

    [DbFact]
    public void Exactly_max_rows_is_not_truncated()
    {
        using var db = Seeded();
        var query = SqlQueryKit.Query("SELECT name AS brand FROM catalogue_brand ORDER BY name", [SqlQueryKit.Column("brand", FieldType.String)], maxRows: 3);

        var result = new SqlQueryService(db.Provider).Run(query, SqlQueryKit.Values());

        Assert.Equal(3, result.Items.Count);
        Assert.False(result.Truncated);
    }

    [DbFact]
    public void Text_where_a_number_is_declared_fails_naming_the_column()
    {
        using var db = Seeded();
        var query = SqlQueryKit.Query("SELECT 'many' AS products", [SqlQueryKit.Column("products", FieldType.Int)], name: "BrandSummary");

        var error = Assert.Throws<SqlQueryFailedException>(() => new SqlQueryService(db.Provider).Run(query, SqlQueryKit.Values()));

        Assert.Equal("products", error.Column);
        Assert.Same(query, error.Query);
        Assert.Equal("Query Catalogue.BrandSummary failed.", error.Message);
        Assert.Contains("products", error.InnerException!.Message);
    }

    [DbFact]
    public void A_declared_column_the_sql_does_not_return_fails_naming_the_column()
    {
        using var db = Seeded();
        var query = SqlQueryKit.Query("SELECT 1 AS other", [SqlQueryKit.Column("products", FieldType.Int)]);

        var error = Assert.Throws<SqlQueryFailedException>(() => new SqlQueryService(db.Provider).Run(query, SqlQueryKit.Values()));

        Assert.Equal("products", error.Column);
    }

    [DbFact]
    public void A_file_for_another_dialect_only_is_an_error_naming_the_dialect()
    {
        using var db = Seeded();
        var query = SqlQueryKit.Query("SELECT 1 AS id", [Id()], dialect: Dialect.SqlOtherDialect);

        var error = Assert.Throws<InvalidOperationException>(() => new SqlQueryService(db.Provider).Prepare(query, SqlQueryKit.Values()));

        Assert.Contains($"'{Dialect.Name}'", error.Message);
    }
}
