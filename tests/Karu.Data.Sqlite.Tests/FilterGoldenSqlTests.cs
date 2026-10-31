using System.Text;
using Karu.Data.Query;
using Karu.Data.SqlKata;
using static Karu.Data.Sqlite.Tests.TestSupport;

namespace Karu.Data.Sqlite.Tests;

/// <summary>data-api "User filter results on every provider": a filtered list-page query pinned as golden SQL, with
/// every filter value a parameter (design D7). The PostgreSQL project holds the same case.</summary>
public class FilterGoldenSqlTests
{
    internal const string Injection = "'; DROP TABLE x; --";

    internal static readonly string[] Filters =
        ["sku:startsWith:TV", "brand:eq:3", "category:isNull:true", "price:ge:1299.00", "name:contains:" + Injection];

    /// <summary>The value texts that must never appear in SQL: every filter value except the id, plus the where value.</summary>
    internal static readonly string[] Literals = ["TV", "1299", "DROP", "'; ", Injection, "Active"];

    private static CompiledQueryText Compile()
    {
        var model = Catalogue();
        var request = new ListRequest("2", "10")
        {
            Filters = Filters,
            AllowedFilters = ["sku", "name", "brand", "category", "price", "status"],
        };
        var resolution = QueryResolver.NamedQuery(model, model.FindQuery("catalogue", "ActiveProducts")!, request, new SqliteValueConverter());
        Assert.True(resolution.IsValid, string.Join("; ", resolution.Errors));
        var compiled = new SqlKataQueryCompiler(KataDialect.Sqlite).Compile(resolution.Query!);
        return new(compiled.Data.Sql, compiled.Count.Sql, compiled.Data.Parameters.Values.ToList(),
            $"-- data\n{compiled.Data}\n\n-- count\n{compiled.Count}\n");
    }

    private sealed record CompiledQueryText(string Data, string Count, List<object?> Parameters, string Golden);

    [Fact]
    public void Filtered_query_matches_golden()
    {
        var actual = Compile().Golden;
        var path = Path.Combine(GoldenDir, "product_filtered_query.sqlite.sql");
        if (Environment.GetEnvironmentVariable("KARU_UPDATE_GOLDEN") == "1")
            File.WriteAllText(path, actual, new UTF8Encoding(false));
        Assert.True(File.Exists(path), $"Missing golden file {path}; run with KARU_UPDATE_GOLDEN=1 to create it.");
        var expected = File.ReadAllText(path);
        Assert.True(expected == actual, $"Golden SQL differs.{Environment.NewLine}--- expected ({path}){Environment.NewLine}{expected}{Environment.NewLine}--- actual{Environment.NewLine}{actual}");
    }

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
        Assert.Contains("TV%", q.Parameters);
        Assert.Contains(3L, q.Parameters);
        Assert.Contains(1299.0, q.Parameters);
        Assert.Contains("%" + Injection + "%", q.Parameters);
        Assert.Contains("Active", q.Parameters);
    }
}
