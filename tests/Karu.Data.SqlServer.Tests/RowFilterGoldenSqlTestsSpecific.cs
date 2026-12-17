// The shared RowFilterGoldenSqlTests asserts SQLite/PostgreSQL SQL text (double-quoted names, LIMIT, RETURNING) and has no seam for it, so it is
// left out of this project (see the Compile Remove list in the csproj); this class runs every one of its tests with the SQL Server form.
using System.Text;
using Karu.Data.Dialect;
using Karu.Data.Query;
using Karu.Metamodel;
using Karu.Tests;
using static Karu.Tests.TestSupport;

namespace Karu.Data.SqlServer.Tests;

/// <summary>add-conditions-audit-row-filter D8, "Golden SQL": the row filter <c>status ne Draft</c> on the entity list,
/// a named query with view and user filter, a lookup and a read by id, with the live condition first and the filter last,
/// every value a parameter. A reference path in the filter joins once. Each provider project runs them.</summary>
public class RowFilterGoldenSqlTestsSpecific
{
    private static readonly IDialectProvider Provider = Karu.Tests.Dialect.OfflineProvider();

    private static readonly ConditionDef NotDraft = new CondCompare("status", CondOp.Ne, "Draft");
    private static readonly ConditionDef BrandLu = new CondAll([NotDraft, new CondCompare("brand.name", CondOp.StartsWith, "Lu")]);

    private static string Text(ResolvedQuery query)
    {
        var compiled = Provider.QueryCompiler.Compile(query);
        return $"-- data\n{compiled.Data}\n\n-- count\n{compiled.Count}\n";
    }

    internal static string Golden()
    {
        var model = Catalogue();
        var product = model.FindEntity("Catalogue.Product")!;
        var values = Provider.Values;
        var sb = new StringBuilder();

        void Section(string name, ResolvedQuery q) => sb.Append("=== ").Append(name).Append(" ===\n").Append(Text(q)).Append('\n');

        var list = QueryResolver.ListQuery(model, product, new ListRequest(Sort: "name"), NotDraft, values);
        Assert.True(list.IsValid);
        Section("entity list, status ne Draft", list.Query!);

        var request = new ListRequest
        {
            View = new CondCompare("status", CondOp.In, new object[] { "Draft", "Active" }),
            Filters = ["sku:startsWith:tv"],
            AllowedFilters = ["sku", "name", "status"],
        };
        var named = QueryResolver.NamedQuery(model, model.FindQuery("catalogue", "ActiveProducts")!, request, values, NotDraft);
        Assert.True(named.IsValid, string.Join("; ", named.Errors));
        Section("named query with view and user filter", named.Query!);

        var lookup = QueryResolver.Lookup(model, product, "tv", null, NotDraft, values);
        Assert.True(lookup.IsValid);
        Section("lookup", lookup.Query!);

        Section("by id", QueryResolver.ById(model, product, 7, NotDraft, values));

        var joined = QueryResolver.Lookup(model, product, null, "5", BrandLu, values);
        Assert.True(joined.IsValid);
        Section("lookup, reference path in the filter", joined.Query!);
        return sb.ToString();
    }

    [Fact]
    public void Filtered_queries_match_golden()
    {
        AssertGolden(Karu.Tests.Dialect.GoldenFile("product_row_filter"), Golden());
    }

    [Fact]
    public void Live_condition_comes_first_and_the_filter_last_with_the_value_a_parameter()
    {
        var model = Catalogue();
        var product = model.FindEntity("Catalogue.Product")!;
        var q = QueryResolver.ListQuery(model, product, new ListRequest(), NotDraft, Provider.Values).Query!;
        var compiled = Provider.QueryCompiler.Compile(q);
        var sql = compiled.Data.Sql;
        var live = sql.IndexOf("[t0].[deleted_at] IS NULL", StringComparison.Ordinal);
        var filter = sql.IndexOf("[t0].[status] <>", StringComparison.Ordinal);
        Assert.True(live >= 0 && filter > live, sql);
        Assert.DoesNotContain("Draft", sql, StringComparison.Ordinal);
        Assert.Contains("Draft", compiled.Data.Parameters.Values);
    }

    [Fact]
    public void A_reference_path_in_the_filter_adds_one_join()
    {
        var model = Catalogue();
        var product = model.FindEntity("Catalogue.Product")!;
        var sql = Provider.QueryCompiler.Compile(
            QueryResolver.ListQuery(model, product, new ListRequest(), BrandLu, Provider.Values).Query!).Data.Sql;
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(sql, System.Text.RegularExpressions.Regex.Escape("LEFT JOIN [catalogue_brand]")));
    }

    [Fact]
    public void An_entity_without_a_filter_compiles_to_the_same_sql()
    {
        var model = Catalogue();
        var brand = model.FindEntity("Catalogue.Brand")!;
        var compiler = Provider.QueryCompiler;
        var before = compiler.Compile(QueryResolver.ListQuery(model, brand, new ListRequest()).Query!);
        var after = compiler.Compile(QueryResolver.ListQuery(model, brand, new ListRequest(), null, Provider.Values).Query!);
        Assert.Equal(before.Data.ToString(), after.Data.ToString());
        Assert.Equal(before.Count.ToString(), after.Count.ToString());
        Assert.EndsWith("WHERE [t0].[deleted_at] IS NULL ORDER BY [t0].[id] OFFSET @p0 ROWS FETCH NEXT @p1 ROWS ONLY", before.Data.Sql.Replace("\r", "").Split('\n').Last());
    }
}
