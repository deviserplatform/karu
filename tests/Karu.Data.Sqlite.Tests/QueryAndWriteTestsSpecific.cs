using System.Text.RegularExpressions;
using Karu.Data.Dialect;
using Karu.Data.Query;
using Karu.Data.SqlKata;
using static Karu.Data.Sqlite.Tests.TestSupport;

namespace Karu.Data.Sqlite.Tests;

/// <summary>The SQLite-only compiled-SQL checks of the query and write builders (the PostgreSQL compiler adds NULLS LAST and its paging form).</summary>
public class QueryAndWriteTestsSpecific
{
    private static Dictionary<string, object?> Values(string sku, string name = "n") => new()
    {
        ["sku"] = sku, ["name"] = name, ["brand"] = "b", ["category"] = "Audio", ["price"] = 1.5, ["warrantyMonths"] = 12L,
    };

    private static CompiledQuery Paged(string sort, bool desc, int page, int size)
    {
        var r = QueryResolver.ListQuery(Product(), new ListRequest(page.ToString(), size.ToString(), sort, desc ? "desc" : "asc"));
        return new SqlKataQueryCompiler().Compile(r.Query!);
    }

    [Fact]
    public void Paged_sorted_list_orders_by_name_desc_then_id_with_parameterised_paging()
    {
        var q = Paged("name", true, 2, 20);
        Assert.Contains("ORDER BY \"t0\".\"name\" DESC, \"t0\".\"id\"", q.Data.Sql);
        Assert.Contains("WHERE \"t0\".\"deleted_at\" IS NULL", q.Data.Sql);
        Assert.Contains("WHERE \"t0\".\"deleted_at\" IS NULL", q.Count.Sql);
        Assert.Contains("LIMIT @", q.Data.Sql);
        Assert.Contains("OFFSET @", q.Data.Sql);
        Assert.Equal([20, 20], q.Data.Parameters.Values.Select(Convert.ToInt32).ToArray());
        Assert.DoesNotContain("ORDER BY", q.Count.Sql);
        Assert.DoesNotContain("LIMIT", q.Count.Sql);
        Assert.DoesNotContain("OFFSET", q.Count.Sql);
        Assert.Empty(q.Count.Parameters);
    }

    [Fact]
    public void No_value_literal_appears_in_compiled_sql()
    {
        var eq = new RCompare(new ResolvedField("name", "t0", "name", Product().Field("name")!, ""), Op.Eq, "secret'); DROP");
        var rq = QueryResolver.ListQuery(Product(), new ListRequest("3", "7")).Query! with { Where = eq };
        var q = new SqlKataQueryCompiler().Compile(rq);
        foreach (var s in new[] { q.Data, q.Count })
        {
            Assert.DoesNotContain("secret", s.Sql);
            Assert.DoesNotMatch(new Regex(@"(?<![\w@""])\d+(?![\w""])"), s.Sql);
        }
        Assert.Contains("secret'); DROP", q.Data.Parameters.Values.OfType<string>());
        Assert.Contains(14, q.Data.Parameters.Values.Select(v => Convert.ToInt32(v is string ? -1 : v)));
    }

    [Fact]
    public void Insert_sql_quotes_identifiers_and_returns_id()
    {
        using var db = new TempDb();
        var sql = db.Provider.Writes.Insert(Product(), Values("A"));
        Assert.StartsWith("INSERT INTO \"catalogue_product\" (\"sku\", ", sql.Sql);
        Assert.EndsWith("RETURNING \"id\"", sql.Sql);
        Assert.Contains("\"warranty_months\"", sql.Sql);
        Assert.DoesNotContain("'A'", sql.Sql);
    }
}

/// <summary>The SQLite-only compiled-SQL check of reference joins (the PostgreSQL project has no counterpart).</summary>
public class ReferenceQueryTestsSpecific
{
    private static readonly Karu.Metamodel.AppModel Model = Catalogue();
    private static readonly SqlKataQueryCompiler Compiler = new();

    private static ResolvedQuery Named(string query, ListRequest? request = null) =>
        QueryResolver.NamedQuery(Model, Model.FindQuery("catalogue", query)!, request ?? new ListRequest(), new SqliteValueConverter()).Query!;

    [Fact]
    public void Reference_path_join_has_one_left_join_per_prefix_and_maps_output_names_to_paths()
    {
        var q = Compiler.Compile(Named("ProductTree"));
        var joins = Regex.Matches(q.Data.Sql, "LEFT JOIN").Count;
        Assert.Equal(3, joins);
        Assert.Contains("FROM \"catalogue_product\" AS \"t0\"", q.Data.Sql);
        Assert.Contains("LEFT JOIN \"catalogue_brand\" AS \"j_brand\" ON \"t0\".\"brand_id\" = \"j_brand\".\"id\"", q.Data.Sql);
        Assert.Contains("LEFT JOIN \"catalogue_category\" AS \"j_category\" ON \"t0\".\"category_id\" = \"j_category\".\"id\"", q.Data.Sql);
        Assert.Contains("LEFT JOIN \"catalogue_category\" AS \"j_category_parent\" ON \"j_category\".\"parent_id\" = \"j_category_parent\".\"id\"", q.Data.Sql);
        Assert.Contains("\"j_category_parent\".\"name\" AS \"c3\"", q.Data.Sql);
        Assert.Equal(["id", "name", "brand.name", "category.parent.name"], q.Select.Select(f => f.Path));
        Assert.Equal(3, Regex.Matches(q.Count.Sql, "LEFT JOIN").Count);
        Assert.Contains("WHERE \"t0\".\"deleted_at\" IS NULL", q.Count.Sql);
    }
}
