using Karu.Data.Dialect;
using Karu.Data.Query;
using Karu.Metamodel;
using static Karu.Tests.TestSupport;

namespace Karu.Tests;

/// <summary>add-sql-queries design D9: a query whose only condition uses an omitted parameter compiles to exactly the
/// SQL of the query without <c>where</c>, and a supplied parameter is a bound value, pinned as golden SQL. Each provider
/// project pins its own golden for the same query; the all-dialect omitted-parameter check and the SQL Server golden are
/// in <c>ParamGoldenSqlTestsSpecific</c>.</summary>
public class ParamGoldenSqlTests
{
    private static readonly QueryParamDef MaxPrice = new("maxPrice",
        new FieldDef("maxPrice", FieldType.Decimal, "max_price", new Label("catalogue.queries.Capped.params.maxPrice", "Max price")), false);

    private static readonly string[] Select = ["sku", "name", "brand.name", "price"];

    internal static readonly QueryDef Capped = new("Capped", "catalogue", "Catalogue.Product", Select,
        new CondCompare("price", CondOp.Le, new ParamRef("maxPrice")), [new OrderDef("name")]) { Params = [MaxPrice] };

    internal static readonly QueryDef Uncapped = new("Uncapped", "catalogue", "Catalogue.Product", Select, null, [new OrderDef("name")]);

    private static string Compile(QueryDef query, ListRequest request, out List<object?> parameters)
    {
        var provider = Dialect.OfflineProvider();
        using var _ = provider as IDisposable;
        var resolution = QueryResolver.NamedQuery(Catalogue(), query, request, provider.Values);
        Assert.True(resolution.IsValid, string.Join("; ", resolution.Errors));
        var compiled = provider.QueryCompiler.Compile(resolution.Query!);
        parameters = compiled.Data.Parameters.Values.ToList();
        return $"-- data\n{compiled.Data}\n\n-- count\n{compiled.Count}\n";
    }

    internal static ListRequest WithMaxPrice(string value) =>
        new(Page: "2", Size: "10") { Params = new Dictionary<string, IReadOnlyList<string>> { ["maxPrice"] = [value] } };

    [Fact]
    public void Supplied_parameter_query_matches_golden() =>
        AssertGolden(Dialect.GoldenFile("product_param_query"), Compile(Capped, WithMaxPrice("250.50"), out _));

    [Fact]
    public void Parameter_value_is_a_bound_parameter_not_sql_text()
    {
        var sql = Compile(Capped, WithMaxPrice("250.50"), out var parameters);
        // The golden text lists the bound values on "-- params" lines; the statements themselves must not hold the value.
        var statements = string.Join("\n", sql.Split('\n').Where(l => !l.TrimStart().StartsWith("-- params", StringComparison.Ordinal)));
        Assert.DoesNotContain("250", statements, StringComparison.Ordinal);
        Assert.Contains("@p0", statements, StringComparison.Ordinal);
        Assert.Contains(Dialect.Decimal(250.50m), parameters);
    }
}
