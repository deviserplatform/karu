using Karu.Data.Query;
using static Karu.Data.PostgreSql.Tests.TestSupport;

namespace Karu.Data.PostgreSql.Tests;

/// <summary>data-api "User filter results on every provider": the filtered list-page query of the SQLite project's
/// FilterGoldenSqlTests, pinned for the PostgreSQL compiler, with every filter value a parameter (design D7).</summary>
public class FilterGoldenSqlTests
{
    private const string Injection = "'; DROP TABLE x; --";

    private static readonly string[] Filters =
        ["sku:startsWith:TV", "brand:eq:3", "category:isNull:true", "price:ge:1299.00", "name:contains:" + Injection];

    /// <summary>Every filter value except the id, the where value, and the ASCII-lowered patterns PostgreSQL binds.</summary>
    private static readonly string[] Literals = ["TV", "tv", "1299", "DROP", "drop", "'; ", Injection, Injection.ToLowerInvariant(), "Active"];

    private static (string Data, string Count, List<object?> Parameters, string Golden) Compile()
    {
        using var provider = new PostgreSqlProvider(null);
        var model = Catalogue();
        var request = new ListRequest("2", "10")
        {
            Filters = Filters,
            AllowedFilters = ["sku", "name", "brand", "category", "price", "status"],
        };
        var resolution = QueryResolver.NamedQuery(model, model.FindQuery("catalogue", "ActiveProducts")!, request, provider.Values);
        Assert.True(resolution.IsValid, string.Join("; ", resolution.Errors));
        var compiled = provider.QueryCompiler.Compile(resolution.Query!);
        return (compiled.Data.Sql, compiled.Count.Sql, compiled.Data.Parameters.Values.ToList(),
            $"-- data\n{compiled.Data}\n\n-- count\n{compiled.Count}\n");
    }

    [Fact]
    public void Filtered_query_matches_golden() => AssertGolden("product_filtered_query.postgresql.sql", Compile().Golden);

    [Fact]
    public void No_filter_literal_appears_in_the_sql_text()
    {
        var q = Compile();
        foreach (var literal in Literals)
        {
            Assert.DoesNotContain(literal, q.Data, StringComparison.Ordinal);
            Assert.DoesNotContain(literal, q.Count, StringComparison.Ordinal);
        }
        Assert.Contains("tv%", q.Parameters);
        Assert.Contains(3L, q.Parameters);
        Assert.Contains(1299.00m, q.Parameters);
        Assert.Contains("%'; drop table x; --%", q.Parameters);
        Assert.Contains("Active", q.Parameters);
    }
}
