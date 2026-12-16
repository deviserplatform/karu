using Karu.Data.Dialect;
using Karu.Data.Query;
using static Karu.Tests.TestSupport;

namespace Karu.Tests;

/// <summary>data-api "User filter results on every provider": a filtered list-page query pinned as golden SQL, with
/// every filter value a parameter (design D7). Each provider project runs it.</summary>
public class FilterGoldenSqlTests
{
    private const string Injection = "'; DROP TABLE x; --";

    private static readonly string[] Filters =
        ["sku:startsWith:TV", "brand:eq:3", "category:isNull:true", "price:ge:1299.00", "name:contains:" + Injection];

    /// <summary>The value texts that must never appear in SQL: every filter value except the id, plus the where value, and the
    /// ASCII-lowered forms some providers bind (the same list on every provider).</summary>
    private static readonly string[] Literals = ["TV", "tv", "1299", "DROP", "drop", "'; ", Injection, Injection.ToLowerInvariant(), "Active"];

    private static CompiledQueryText Compile()
    {
        var provider = Dialect.OfflineProvider();
        using var _ = provider as IDisposable;
        var model = Catalogue();
        var request = new ListRequest("2", "10")
        {
            Filters = Filters,
            AllowedFilters = ["sku", "name", "brand", "category", "price", "status"],
        };
        var resolution = QueryResolver.NamedQuery(model, model.FindQuery("catalogue", "ActiveProducts")!, request, provider.Values);
        Assert.True(resolution.IsValid, string.Join("; ", resolution.Errors));
        var compiled = provider.QueryCompiler.Compile(resolution.Query!);
        return new(compiled.Data.Sql, compiled.Count.Sql, compiled.Data.Parameters.Values.ToList(),
            $"-- data\n{compiled.Data}\n\n-- count\n{compiled.Count}\n");
    }

    private sealed record CompiledQueryText(string Data, string Count, List<object?> Parameters, string Golden);

    [Fact]
    public void Filtered_query_matches_golden() => AssertGolden(Dialect.GoldenFile("product_filtered_query"), Compile().Golden);

    [Fact]
    public void No_filter_literal_appears_in_the_sql_text()
    {
        var q = Compile();
        foreach (var literal in Literals)
        {
            Assert.DoesNotContain(literal, q.Data, StringComparison.Ordinal);
            Assert.DoesNotContain(literal, q.Count, StringComparison.Ordinal);
        }
        // The values travel as parameters instead, in storage form.
        Assert.Contains(Dialect.LikeParam("TV%"), q.Parameters);
        Assert.Contains(3L, q.Parameters);
        Assert.Contains(Dialect.Decimal(1299m), q.Parameters);
        Assert.Contains(Dialect.LikeParam("%" + Injection + "%"), q.Parameters);
        Assert.Contains("Active", q.Parameters);
    }
}
