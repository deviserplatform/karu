using System.Data.Common;
using System.Text.RegularExpressions;
using Karu.Data.Dialect;
using Karu.Data.Query;
using Karu.Data.Schema;
using Karu.Data.Sqlite;
using static Karu.Data.Sqlite.Tests.TestSupport;

namespace Karu.Data.Sqlite.Tests;

public class QueryAndWriteTests
{
    private static void CreateSchema(TempDb db, DbConnection c) =>
        Exec(c, string.Join(";\n", SchemaOperation.ForNewEntity(Product()).Select(db.Provider.Ddl.Render)));

    private static DbCommand Command(DbConnection c, CompiledSql sql, DbTransaction? tx = null)
    {
        var cmd = c.CreateCommand();
        cmd.CommandText = sql.Sql;
        cmd.Transaction = tx;
        foreach (var (name, value) in sql.Parameters)
        {
            var p = cmd.CreateParameter();
            p.ParameterName = "@" + name;
            p.Value = value ?? DBNull.Value;
            cmd.Parameters.Add(p);
        }
        return cmd;
    }

    private static Dictionary<string, object?> Values(string sku, string name = "n") => new()
    {
        ["sku"] = sku, ["name"] = name, ["brand"] = "b", ["category"] = "Audio", ["price"] = 1.5, ["warrantyMonths"] = 12L,
    };

    /// <summary>Insert in its own transaction on its own connection, as the runtime does.</summary>
    private static long Insert(TempDb db, Dictionary<string, object?> values)
    {
        using var c = db.Open();
        using var tx = c.BeginTransaction();
        using var cmd = Command(c, db.Provider.Writes.Insert(Product(), values), tx);
        var id = Convert.ToInt64(cmd.ExecuteScalar());
        tx.Commit();
        return id;
    }

    private static CompiledQuery Paged(string sort, bool desc, int page, int size)
    {
        var r = QueryResolver.ListQuery(Product(), new ListRequest(page.ToString(), size.ToString(), sort, desc ? "desc" : "asc"));
        return new SqlKataQueryCompiler().Compile(r.Query!);
    }

    [Fact]
    public void Paged_sorted_list_orders_by_name_desc_then_id_with_parameterised_paging()
    {
        var q = Paged("name", true, 2, 20);
        Assert.Contains("ORDER BY \"name\" DESC, \"id\"", q.Data.Sql);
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
        var eq = new RCompare(new ResolvedField("name", "name", Product().Field("name")!), Op.Eq, "secret'); DROP");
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
    public void Compiled_queries_run_and_count_matches()
    {
        using var db = new TempDb();
        using var c = db.Open();
        CreateSchema(db, c);
        foreach (var n in new[] { "a", "b", "c" }) Insert(db, Values("S-" + n, n));
        var q = Paged("name", true, 1, 2);
        using var data = Command(c, q.Data);
        using var reader = data.ExecuteReader();
        var names = new List<string>();
        while (reader.Read()) names.Add(reader.GetString(reader.GetOrdinal("name")));
        Assert.Equal(["c", "b"], names);
        reader.Close();
        using var count = Command(c, q.Count);
        Assert.Equal(3L, Convert.ToInt64(count.ExecuteScalar()));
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

    [Fact]
    public void Two_inserts_get_increasing_ids()
    {
        using var db = new TempDb();
        using (var c = db.Open()) CreateSchema(db, c);
        var first = Insert(db, Values("A"));
        var second = Insert(db, Values("B"));
        Assert.True(second > first);
    }

    [Fact]
    public void Injection_text_is_stored_exactly_and_table_survives()
    {
        using var db = new TempDb();
        using (var c = db.Open()) CreateSchema(db, c);
        const string evil = "x'); DROP TABLE catalogue_product; --";
        var id = Insert(db, Values("A", evil));
        using var conn = db.Open();
        Assert.Equal(evil, Scalar(conn, $"SELECT name FROM catalogue_product WHERE id = {id}"));
        Assert.Equal(1L, Scalar(conn, "SELECT COUNT(*) FROM sqlite_master WHERE name='catalogue_product'"));
    }

    [Fact]
    public void Duplicate_sku_maps_to_field_sku()
    {
        using var db = new TempDb();
        using (var c = db.Open()) CreateSchema(db, c);
        Insert(db, Values("TV-55-OLED"));
        var ex = Assert.ThrowsAny<DbException>(() => Insert(db, Values("TV-55-OLED", "other")));
        Assert.Equal("sku", db.Provider.Errors.TryMapUnique(ex, Product()));
    }

    [Fact]
    public void Non_unique_errors_map_to_null()
    {
        using var db = new TempDb();
        using var c = db.Open();
        var ex = Assert.ThrowsAny<DbException>(() => Exec(c, "SELECT * FROM missing_table"));
        Assert.Null(db.Provider.Errors.TryMapUnique(ex, Product()));
    }
}
