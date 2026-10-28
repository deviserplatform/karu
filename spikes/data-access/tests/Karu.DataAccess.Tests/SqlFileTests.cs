using Karu.DataAccess;
using Xunit.Abstractions;

namespace Karu.DataAccess.Tests;

/// <summary>Q5: a developer-written .sql file with declared parameters runs through the same Dapper path.</summary>
public class SqlFileTests(ITestOutputHelper output)
{
    private static SqlFileQueryDefinition Def => Db.Queries.SqlQueries["CustomerRevenue"];

    [Fact]
    public void Sql_file_runs_with_declared_parameters_and_typed_columns()
    {
        using var conn = Db.Open();
        var args = new Dictionary<string, object?> { ["since"] = "2026-10-01T00:00:00Z", ["minRevenue"] = "140" };
        var bound = SqlFileQueries.Bind(Def, args);
        output.WriteLine(bound.ToString());
        File.AppendAllText(Path.Combine(Db.Dir, "compiled-sql.txt"), $"### CustomerRevenue (.sql file){Environment.NewLine}{bound}{Environment.NewLine}{Environment.NewLine}");

        var rows = SqlFileQueries.Execute(conn, Def, args);
        // c3: 1200; c1: 150 + 500 (Draft excluded) = 650; c2: 80.50 + 300 = 380.50; c4: 99.99 + 45.10 = 145.09
        Assert.Equal([3L, 1L, 2L, 4L], rows.Select(r => (long)r["customerId"]!).ToArray());
        Assert.Equal([1200m, 650m, 380.50m, 145.09m], rows.Select(r => (decimal)r["revenue"]!).ToArray());
        Assert.Equal(2, Assert.IsType<int>(rows[1]["orderCount"]));
        Assert.True(Assert.IsType<bool>(rows[3]["vip"]));
        Assert.Equal(new DateTime(2026, 10, 8, 14, 0, 0, DateTimeKind.Utc), rows[3]["lastOrderAt"]);
    }

    [Fact]
    public void Having_filter_on_aggregate_works_because_decimals_bind_as_real()
    {
        using var conn = Db.Open();
        var rows = SqlFileQueries.Execute(conn, Def,
            new Dictionary<string, object?> { ["since"] = "2026-10-01T00:00:00Z", ["minRevenue"] = 400m });
        Assert.Equal([3L, 1L], rows.Select(r => (long)r["customerId"]!).ToArray());
    }

    [Fact]
    public void Missing_unknown_and_mistyped_parameters_are_rejected()
    {
        using var conn = Db.Open();
        Assert.Contains("missing parameter 'minRevenue'", Assert.Throws<QueryValidationException>(() =>
            SqlFileQueries.Execute(conn, Def, new Dictionary<string, object?> { ["since"] = "2026-10-01T00:00:00Z" })).Message);
        Assert.Contains("unknown parameters region", Assert.Throws<QueryValidationException>(() =>
            SqlFileQueries.Execute(conn, Def, new Dictionary<string, object?>
                { ["since"] = "2026-10-01T00:00:00Z", ["minRevenue"] = "1", ["region"] = "EU" })).Message);
        Assert.Contains("is not a valid Decimal", Assert.Throws<QueryValidationException>(() =>
            SqlFileQueries.Execute(conn, Def, new Dictionary<string, object?>
                { ["since"] = "2026-10-01T00:00:00Z", ["minRevenue"] = "1; DROP TABLE orders" })).Message);
    }

    [Fact]
    public void Undeclared_parameter_in_sql_text_is_caught_at_load()
    {
        var bad = Def with { SqlText = Def.SqlText.Replace("@minRevenue", "@minRevenu") };
        var ex = Assert.Throws<QueryValidationException>(() => SqlFileQueries.Validate(bad));
        Assert.Contains("undeclared parameters minRevenu", ex.Message);
    }

    [Fact]
    public void Result_columns_must_match_the_declaration()
    {
        using var conn = Db.Open();
        var bad = Def with { Columns = new Dictionary<string, FieldType>(Def.Columns) { ["margin"] = FieldType.Decimal } };
        var ex = Assert.Throws<RowConversionException>(() => SqlFileQueries.Execute(conn, bad,
            new Dictionary<string, object?> { ["since"] = "2026-10-01T00:00:00Z", ["minRevenue"] = "1" }));
        Assert.Contains("missing: [margin]", ex.Message);
    }
}
