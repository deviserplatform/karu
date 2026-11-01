using Karu.Data.Query;
using Karu.Metamodel;
using static Karu.Data.PostgreSql.Tests.TestSupport;

namespace Karu.Data.PostgreSql.Tests;

/// <summary>add-views design D7: the view query of the SQLite project's ViewGoldenSqlTests, pinned for the PostgreSQL
/// compiler, with every view and filter value a parameter (data-api "View value not in the SQL text").</summary>
public class ViewGoldenSqlTests
{
    private const string Injection = "'; DROP TABLE x; --";

    /// <summary>The design D7 view: All(status In [Draft, Active], Not(name contains "x"), brand.name startsWith "Lu").</summary>
    private static readonly ConditionDef View = new CondAll([
        new CondCompare("status", CondOp.In, new object[] { "Draft", "Active" }),
        new CondNot(new CondCompare("name", CondOp.Contains, "x")),
        new CondCompare("brand.name", CondOp.StartsWith, "Lu"),
    ]);

    private static readonly string[] Filters = ["sku:startsWith:tv"];

    /// <summary>The view, filter and where values, plus the ASCII-lowered patterns PostgreSQL binds.</summary>
    private static readonly string[] Literals = ["Draft", "Active", "%x%", "'x'", "Lu", "lu%", "tv", "DROP", "drop", "'; ", Injection];

    private static (string Data, string Count, List<object?> Parameters, string Golden) Compile(ConditionDef view, string[] filters)
    {
        using var provider = new PostgreSqlProvider(null);
        var model = Catalogue();
        var request = new ListRequest
        {
            View = view,
            Filters = filters,
            AllowedFilters = ["sku", "name", "brand", "brand.name", "category", "price", "status"],
        };
        var resolution = QueryResolver.NamedQuery(model, model.FindQuery("catalogue", "ActiveProducts")!, request, provider.Values);
        Assert.True(resolution.IsValid, string.Join("; ", resolution.Errors));
        var compiled = provider.QueryCompiler.Compile(resolution.Query!);
        return (compiled.Data.Sql, compiled.Count.Sql, compiled.Data.Parameters.Values.ToList(),
            $"-- data\n{compiled.Data}\n\n-- count\n{compiled.Count}\n");
    }

    [Fact]
    public void View_query_matches_golden() => AssertGolden("product_view_query.postgresql.sql", Compile(View, Filters).Golden);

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
        Assert.Contains("lu%", q.Parameters);
        Assert.Contains("tv%", q.Parameters);
    }

    [Fact]
    public void Quoted_view_value_is_bound_as_a_parameter()
    {
        var q = Compile(new CondCompare("name", CondOp.Eq, Injection), ["name:contains:" + Injection]);
        foreach (var literal in new[] { "DROP", "drop", "'; ", Injection, Injection.ToLowerInvariant(), "--" })
        {
            Assert.DoesNotContain(literal, q.Data, StringComparison.Ordinal);
            Assert.DoesNotContain(literal, q.Count, StringComparison.Ordinal);
        }
        Assert.Contains(Injection, q.Parameters);
        Assert.Contains("%'; drop table x; --%", q.Parameters);
    }
}
