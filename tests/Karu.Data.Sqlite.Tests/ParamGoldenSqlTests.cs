using System.Text;
using Karu.Data.Query;
using Karu.Data.SqlKata;
using Karu.Metamodel;
using static Karu.Data.Sqlite.Tests.TestSupport;

namespace Karu.Data.Sqlite.Tests;

/// <summary>add-sql-queries design D9: a query whose only condition uses an omitted parameter compiles to exactly the
/// SQL of the query without <c>where</c> (SQLite, PostgreSQL and SQL Server compilers), and a supplied parameter is a
/// bound value, pinned as golden SQL. The PostgreSQL project holds its own golden for the same query.</summary>
public class ParamGoldenSqlTests
{
    private static readonly QueryParamDef MaxPrice = new("maxPrice",
        new FieldDef("maxPrice", FieldType.Decimal, "max_price", new Label("catalogue.queries.Capped.params.maxPrice", "Max price")), false);

    private static readonly string[] Select = ["sku", "name", "brand.name", "price"];

    private static readonly QueryDef Capped = new("Capped", "catalogue", "Catalogue.Product", Select,
        new CondCompare("price", CondOp.Le, new ParamRef("maxPrice")), [new OrderDef("name")]) { Params = [MaxPrice] };

    private static readonly QueryDef Uncapped = new("Uncapped", "catalogue", "Catalogue.Product", Select, null, [new OrderDef("name")]);

    private static string Compile(KataDialect dialect, QueryDef query, ListRequest request, out List<object?> parameters)
    {
        var resolution = QueryResolver.NamedQuery(Catalogue(), query, request, new SqliteValueConverter());
        Assert.True(resolution.IsValid, string.Join("; ", resolution.Errors));
        var compiled = new SqlKataQueryCompiler(dialect).Compile(resolution.Query!);
        parameters = compiled.Data.Parameters.Values.ToList();
        return $"-- data\n{compiled.Data}\n\n-- count\n{compiled.Count}\n";
    }

    private static ListRequest WithMaxPrice(string value) =>
        new(Page: "2", Size: "10") { Params = new Dictionary<string, IReadOnlyList<string>> { ["maxPrice"] = [value] } };

    private static void AssertGolden(string file, string actual)
    {
        var path = Path.Combine(GoldenDir, file);
        if (Environment.GetEnvironmentVariable("KARU_UPDATE_GOLDEN") == "1")
            File.WriteAllText(path, actual, new UTF8Encoding(false));
        Assert.True(File.Exists(path), $"Missing golden file {path}; run with KARU_UPDATE_GOLDEN=1 to create it.");
        var expected = File.ReadAllText(path);
        Assert.True(expected == actual, $"Golden SQL differs for {file}.{Environment.NewLine}--- expected ({path}){Environment.NewLine}{expected}{Environment.NewLine}--- actual{Environment.NewLine}{actual}");
    }

    [Theory]
    [InlineData(KataDialect.Sqlite, "sqlite")]
    [InlineData(KataDialect.PostgreSql, "postgresql")]
    [InlineData(KataDialect.SqlServer, "sqlserver")]
    public void Omitted_parameter_compiles_to_the_sql_of_the_query_without_where(KataDialect dialect, string suffix)
    {
        var request = new ListRequest(Page: "2", Size: "10");
        var omitted = Compile(dialect, Capped, request, out var parameters);
        Assert.Equal(Compile(dialect, Uncapped, request, out _), omitted);
        Assert.Equal(Compile(dialect, Capped, new ListRequest(Page: "2", Size: "10")
            { Params = new Dictionary<string, IReadOnlyList<string>> { ["maxPrice"] = [""] } }, out _), omitted); // empty is absent
        Assert.DoesNotContain("price\" <=", omitted, StringComparison.Ordinal);
        Assert.DoesNotContain("[price] <=", omitted, StringComparison.Ordinal);
        if (dialect != KataDialect.PostgreSql) AssertGolden($"product_param_omitted_query.{suffix}.sql", omitted);
    }

    [Theory]
    [InlineData(KataDialect.Sqlite, "sqlite")]
    [InlineData(KataDialect.SqlServer, "sqlserver")]
    public void Supplied_parameter_query_matches_golden(KataDialect dialect, string suffix) =>
        AssertGolden($"product_param_query.{suffix}.sql", Compile(dialect, Capped, WithMaxPrice("250.50"), out _));

    [Fact]
    public void Parameter_value_is_a_bound_parameter_not_sql_text()
    {
        var sql = Compile(KataDialect.Sqlite, Capped, WithMaxPrice("250.50"), out var parameters);
        // The golden text lists the bound values on "-- params" lines; the statements themselves must not hold the value.
        var statements = string.Join("\n", sql.Split('\n').Where(l => !l.TrimStart().StartsWith("-- params", StringComparison.Ordinal)));
        Assert.DoesNotContain("250", statements, StringComparison.Ordinal);
        Assert.Contains("@p0", statements, StringComparison.Ordinal);
        Assert.Contains(250.5, parameters);
    }
}
