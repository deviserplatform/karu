using System.Text;
using Karu.Data.Query;
using Karu.Data.SqlKata;
using Karu.Metamodel;
using static Karu.Data.Sqlite.Tests.TestSupport;

namespace Karu.Data.Sqlite.Tests;

/// <summary>add-views design D7: a list-page query with a view and a user filter pinned as golden SQL, with every view
/// and filter value a parameter (data-api "View value not in the SQL text"). The PostgreSQL project holds the same
/// case.</summary>
public class ViewGoldenSqlTests
{
    internal const string Injection = "'; DROP TABLE x; --";

    /// <summary>The design D7 view: All(status In [Draft, Active], Not(name contains "x"), brand.name startsWith "Lu").</summary>
    internal static readonly ConditionDef View = new CondAll([
        new CondCompare("status", CondOp.In, new object[] { "Draft", "Active" }),
        new CondNot(new CondCompare("name", CondOp.Contains, "x")),
        new CondCompare("brand.name", CondOp.StartsWith, "Lu"),
    ]);

    internal static readonly string[] Filters = ["sku:startsWith:tv"];

    /// <summary>The value texts that must never appear in SQL: the view values, the filter value and the where value.</summary>
    internal static readonly string[] Literals = ["Draft", "Active", "%x%", "'x'", "Lu", "tv", "DROP", "'; ", Injection];

    private static CompiledQueryText Compile(ConditionDef view, string[] filters)
    {
        var model = Catalogue();
        var request = new ListRequest
        {
            View = view,
            Filters = filters,
            AllowedFilters = ["sku", "name", "brand", "brand.name", "category", "price", "status"],
        };
        var resolution = QueryResolver.NamedQuery(model, model.FindQuery("catalogue", "ActiveProducts")!, request, new SqliteValueConverter());
        Assert.True(resolution.IsValid, string.Join("; ", resolution.Errors));
        var compiled = new SqlKataQueryCompiler(KataDialect.Sqlite).Compile(resolution.Query!);
        return new(compiled.Data.Sql, compiled.Count.Sql, compiled.Data.Parameters.Values.ToList(),
            $"-- data\n{compiled.Data}\n\n-- count\n{compiled.Count}\n");
    }

    private sealed record CompiledQueryText(string Data, string Count, List<object?> Parameters, string Golden);

    [Fact]
    public void View_query_matches_golden()
    {
        var actual = Compile(View, Filters).Golden;
        var path = Path.Combine(GoldenDir, "product_view_query.sqlite.sql");
        if (Environment.GetEnvironmentVariable("KARU_UPDATE_GOLDEN") == "1")
            File.WriteAllText(path, actual, new UTF8Encoding(false));
        Assert.True(File.Exists(path), $"Missing golden file {path}; run with KARU_UPDATE_GOLDEN=1 to create it.");
        var expected = File.ReadAllText(path);
        Assert.True(expected == actual, $"Golden SQL differs.{Environment.NewLine}--- expected ({path}){Environment.NewLine}{expected}{Environment.NewLine}--- actual{Environment.NewLine}{actual}");
    }

    [Fact]
    public void No_view_or_filter_literal_appears_in_the_sql_text()
    {
        var q = Compile(View, Filters);
        foreach (var literal in Literals)
        {
            Assert.DoesNotContain(literal, q.Data, StringComparison.Ordinal);
            Assert.DoesNotContain(literal, q.Count, StringComparison.Ordinal);
        }
        Assert.Contains("Draft", q.Parameters);
        Assert.Contains("Active", q.Parameters);
        Assert.Contains("%x%", q.Parameters);
        Assert.Contains("Lu%", q.Parameters);
        Assert.Contains("tv%", q.Parameters);
    }

    [Fact]
    public void Quoted_view_value_is_bound_as_a_parameter()
    {
        var q = Compile(new CondCompare("name", CondOp.Eq, Injection), ["name:contains:" + Injection]);
        foreach (var literal in new[] { "DROP", "'; ", Injection, "--" })
        {
            Assert.DoesNotContain(literal, q.Data, StringComparison.Ordinal);
            Assert.DoesNotContain(literal, q.Count, StringComparison.Ordinal);
        }
        Assert.Contains(Injection, q.Parameters);
        Assert.Contains("%" + Injection + "%", q.Parameters);
    }
}
