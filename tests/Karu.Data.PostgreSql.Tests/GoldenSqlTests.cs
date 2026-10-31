using Karu.Data.Query;
using static Karu.Data.PostgreSql.Tests.TestSupport;

namespace Karu.Data.PostgreSql.Tests;

/// <summary>sqlite-dialect "Golden SQL across dialect compilers", PostgreSQL part: the provider's own compiler.</summary>
public class GoldenSqlTests
{
    public static TheoryData<string> Cases() =>
        new("product_list_default", "product_list_paged_sorted", "product_list_sort_by_reference", "product_join_query", "brand_lookup");

    private static ResolvedQuery Resolve(string name, PostgreSqlProvider provider)
    {
        var model = Catalogue();
        return name switch
        {
            "product_list_default" => QueryResolver.ListQuery(Product(), new ListRequest()).Query!,
            "product_list_paged_sorted" => QueryResolver.ListQuery(Product(), new ListRequest("2", "20", "name", "desc")).Query!,
            "product_list_sort_by_reference" => QueryResolver.ListQuery(
                model, model.FindEntity("Catalogue.Product")!, new ListRequest(Sort: "brand", Dir: "desc")).Query!,
            "product_join_query" => QueryResolver.NamedQuery(
                model, model.FindQuery("catalogue", "JoinGolden")!, new ListRequest("2", "10"), provider.Values).Query!,
            "brand_lookup" => QueryResolver.Lookup(model.FindEntity("Catalogue.Brand")!, "lu_m%", "10").Query!,
            var other => throw new ArgumentException(other),
        };
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void Compiled_sql_matches_golden(string name)
    {
        using var provider = new PostgreSqlProvider(null);
        var compiled = provider.QueryCompiler.Compile(Resolve(name, provider));
        AssertGolden(name + ".postgresql.sql", $"-- data\n{compiled.Data}\n\n-- count\n{compiled.Count}\n");
    }

    [Fact]
    public void Text_match_folds_ascii_only_and_binds_the_lowered_pattern()
    {
        using var provider = new PostgreSqlProvider(null);
        var model = Catalogue();
        var compiled = provider.QueryCompiler.Compile(QueryResolver.Lookup(model.FindEntity("Catalogue.Brand")!, "ÄrLU_M", "10").Query!);
        Assert.Contains("translate(\"t0\".\"name\", 'ABCDEFGHIJKLMNOPQRSTUVWXYZ', 'abcdefghijklmnopqrstuvwxyz') LIKE @p0 ESCAPE '\\'", compiled.Data.Sql);
        Assert.Equal("%Ärlu\\_m%", compiled.Data.Parameters["p0"]);
    }
}
