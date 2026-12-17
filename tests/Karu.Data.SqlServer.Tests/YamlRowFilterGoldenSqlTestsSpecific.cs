// The shared YamlRowFilterGoldenSqlTests asserts SQLite/PostgreSQL SQL text (double-quoted names, LIMIT, RETURNING) and has no seam for it, so it is
// left out of this project (see the Compile Remove list in the csproj); this class runs every one of its tests with the SQL Server form.
using System.Text;
using Karu.Data.Dialect;
using Karu.Data.Query;
using Karu.Data.RowFilters;
using Karu.Metamodel;
using Karu.Tests;
using static Karu.Tests.TestSupport;

namespace Karu.Data.SqlServer.Tests;

/// <summary>add-yaml-row-filters group 1, "Golden SQL" of an entity with a YAML row filter: the condition comes out of
/// <see cref="RowFilterSource"/> (no invoker) and lands where a contract's result does, the live condition first and the
/// filter last, the value a parameter; a staff caller's SQL has no filter at all. Each provider project runs them.</summary>
public class YamlRowFilterGoldenSqlTestsSpecific
{
    private static readonly IDialectProvider Provider = Karu.Tests.Dialect.OfflineProvider();

    private static readonly Caller Customer = new("ann", new HashSet<string> { "Customer" });
    private static readonly Caller Manager = new("max", new HashSet<string> { "CatalogueManager" });

    private static string Text(ResolvedQuery query)
    {
        var compiled = Provider.QueryCompiler.Compile(query);
        return $"-- data\n{compiled.Data}\n\n-- count\n{compiled.Count}\n";
    }

    internal static string Golden()
    {
        var model = YamlRowFilterShop.Model;
        var product = YamlRowFilterShop.Product;
        var values = Provider.Values;
        var source = new RowFilterSource(model, null);
        var customer = source.For(product, Customer);
        var sb = new StringBuilder();

        void Section(string name, ResolvedQuery q) => sb.Append("=== ").Append(name).Append(" ===\n").Append(Text(q)).Append('\n');

        var list = QueryResolver.ListQuery(model, product, new ListRequest(Sort: "sku"), customer, values);
        Assert.True(list.IsValid);
        Section("entity list, YAML filter status eq Active", list.Query!);

        var request = new ListRequest { Filters = ["sku:startsWith:act"], AllowedFilters = ["sku", "name", "status"] };
        var named = QueryResolver.NamedQuery(model, YamlRowFilterShop.AllProducts, request, values, customer);
        Assert.True(named.IsValid, string.Join("; ", named.Errors));
        Section("named query with user filter", named.Query!);

        var lookup = QueryResolver.Lookup(model, product, "act", null, customer, values);
        Assert.True(lookup.IsValid);
        Section("lookup", lookup.Query!);

        Section("by id", QueryResolver.ById(model, product, 7, customer, values));

        var staff = QueryResolver.ListQuery(model, product, new ListRequest(Sort: "sku"), source.For(product, Manager), values);
        Assert.True(staff.IsValid);
        Section("entity list, staff caller (no filter)", staff.Query!);

        var owned = QueryResolver.ListQuery(model, YamlRowFilterShop.Ticket, new ListRequest(Sort: "title"), source.For(YamlRowFilterShop.Ticket, Customer), values);
        Assert.True(owned.IsValid);
        Section("entity list, ownership and YAML filter", owned.Query!);
        return sb.ToString();
    }

    [Fact]
    public void YAML_filtered_queries_match_golden()
    {
        AssertGolden(Karu.Tests.Dialect.GoldenFile("product_yaml_row_filter"), Golden());
    }

    [Fact]
    public void The_YAML_filter_sits_where_a_contracts_result_does()
    {
        var model = YamlRowFilterShop.Model;
        var product = YamlRowFilterShop.Product;
        var values = Provider.Values;
        var yaml = new RowFilterSource(model, null).For(product, Customer);
        var contract = new CondCompare("status", CondOp.Eq, "Active");   // what a contract returning the same condition gives
        var compiler = Provider.QueryCompiler;
        var viaYaml = compiler.Compile(QueryResolver.ListQuery(model, product, new ListRequest(), yaml, values).Query!);
        var viaContract = compiler.Compile(QueryResolver.ListQuery(model, product, new ListRequest(), contract, values).Query!);
        Assert.Equal(viaContract.Data.ToString(), viaYaml.Data.ToString());
        Assert.Equal(viaContract.Count.ToString(), viaYaml.Count.ToString());
        var sql = viaYaml.Data.Sql;
        var live = sql.IndexOf("[t0].[deleted_at] IS NULL", StringComparison.Ordinal);
        var filter = sql.IndexOf("[t0].[status] =", StringComparison.Ordinal);
        Assert.True(live >= 0 && filter > live, sql);
        Assert.DoesNotContain("Active", sql, StringComparison.Ordinal);
        Assert.Contains("Active", viaYaml.Data.Parameters.Values);
    }
}
