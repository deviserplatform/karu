using System.Data.Common;
using System.Text.RegularExpressions;
using Karu.Data.Dialect;
using Karu.Data.Query;
using Karu.Data.Schema;
using Karu.Data.Sqlite;
using Karu.Data.SqlKata;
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
        var nameColumn = q.Select.Single(f => f.Path == "name").OutputName;
        while (reader.Read()) names.Add(reader.GetString(reader.GetOrdinal(nameColumn)));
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

    [Fact]
    public void Deleted_rows_are_not_counted()
    {
        using var db = new TempDb();
        using var c = db.Open();
        CreateSchema(db, c);
        foreach (var n in new[] { "a", "b", "c" }) Insert(db, Values("S-" + n, n));
        Exec(c, "UPDATE catalogue_product SET deleted_at = '2026-10-29 10:00:00.000' WHERE sku = 'S-b'");
        var q = Paged("name", false, 1, 20);
        using var count = Command(c, q.Count);
        Assert.Equal(2L, Convert.ToInt64(count.ExecuteScalar()));
    }
}

/// <summary>Joins, the live-row filter and LIKE escaping against a real SQLite database.</summary>
public class ReferenceQueryTests
{
    private static readonly Karu.Metamodel.AppModel Model = Catalogue();
    private static Karu.Metamodel.EntityDef E(string name) => Model.FindEntity("Catalogue." + name)!;
    private static readonly SqlKataQueryCompiler Compiler = new();

    private sealed class Db : IDisposable
    {
        private readonly TempDb _db = new();
        public DbConnection C { get; }
        public Db()
        {
            C = _db.Open();
            foreach (var e in new[] { "Brand", "Category", "Product" })
                Exec(C, string.Join(";\n", SchemaOperation.ForNewEntity(E(e)).Select(_db.Provider.Ddl.Render)));
        }

        public long Insert(string entity, Dictionary<string, object?> values)
        {
            var sql = _db.Provider.Writes.Insert(E(entity), values);
            using var cmd = C.CreateCommand();
            cmd.CommandText = sql.Sql;
            foreach (var (n, v) in sql.Parameters) AddParam(cmd, n, v);
            return Convert.ToInt64(cmd.ExecuteScalar());
        }

        public long Brand(string name) => Insert("Brand", new() { ["name"] = name });

        public long Product(string name, long brand, long? category = null, double price = 10, string status = "Active") =>
            Insert("Product", new()
            {
                ["sku"] = "S-" + name, ["name"] = name, ["brand"] = brand, ["category"] = category, ["price"] = price, ["status"] = status,
            });

        /// <summary>Data rows keyed by path (reference display columns skipped) and the count.</summary>
        public (List<Dictionary<string, object?>> Rows, long Total) Run(ResolvedQuery rq)
        {
            var compiled = Compiler.Compile(rq);
            var rows = new List<Dictionary<string, object?>>();
            using (var cmd = Command(compiled.Data))
            using (var reader = cmd.ExecuteReader())
                while (reader.Read())
                {
                    var raw = new Dictionary<string, object?>();
                    for (var i = 0; i < reader.FieldCount; i++) raw[reader.GetName(i)] = reader.IsDBNull(i) ? null : reader.GetValue(i);
                    rows.Add(compiled.Values(raw).Where(v => v.Field.DisplayOf is null or "")
                        .ToDictionary(v => v.Field.Path, v => v.Stored));
                }
            using var count = Command(compiled.Count);
            return (rows, Convert.ToInt64(count.ExecuteScalar()));
        }

        private DbCommand Command(CompiledSql sql)
        {
            var cmd = C.CreateCommand();
            cmd.CommandText = sql.Sql;
            foreach (var (n, v) in sql.Parameters) AddParam(cmd, n, v);
            return cmd;
        }

        private static void AddParam(DbCommand cmd, string name, object? value)
        {
            var p = cmd.CreateParameter();
            p.ParameterName = "@" + name;
            p.Value = value ?? DBNull.Value;
            cmd.Parameters.Add(p);
        }

        public void Dispose()
        {
            C.Dispose();
            _db.Dispose();
        }
    }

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

    [Fact]
    public void Join_rows_hold_paths_and_null_for_unset_reference()
    {
        using var db = new Db();
        var lumina = db.Brand("Lumina");
        var av = db.Insert("Category", new() { ["name"] = "AV" });
        var tv = db.Insert("Category", new() { ["name"] = "Televisions", ["parent"] = av });
        var radios = db.Insert("Category", new() { ["name"] = "Radios" });
        db.Product("OLED", lumina, tv);
        db.Product("Tuner", lumina, radios);
        var (rows, total) = db.Run(Named("ProductTree"));
        Assert.Equal(2, total);
        Assert.Equal("Lumina", rows[0]["brand.name"]);
        Assert.Equal("AV", rows[0]["category.parent.name"]);
        Assert.Null(rows[1]["category.parent.name"]);
        Assert.IsType<long>(rows[0]["id"]);
    }

    [Fact]
    public void One_of_three_deleted_leaves_total_two_for_list_and_named_query()
    {
        using var db = new Db();
        var b = db.Brand("Lumina");
        db.Product("Gamma", b);
        db.Product("Alpha", b);
        db.Product("Beta", b);
        Exec(db.C, "UPDATE catalogue_product SET deleted_at = '2026-10-29 10:00:00.000' WHERE name = 'Alpha'");
        var list = db.Run(QueryResolver.ListQuery(Model, E("Product"), new ListRequest()).Query!);
        Assert.Equal(2, list.Total);
        Assert.Equal(2, list.Rows.Count);
        var all = db.Run(Named("AllProducts"));
        Assert.Equal(2, all.Total);
        Assert.Equal(["Beta", "Gamma"], all.Rows.Select(r => r["name"]));
    }

    [Fact]
    public void Starts_with_on_reference_path_ignores_ascii_case()
    {
        using var db = new Db();
        var lumina = db.Brand("Lumina");
        var sonora = db.Brand("Sonora");
        db.Product("A", lumina);
        db.Product("B", sonora);
        db.Product("C", db.Brand("LUMEN"));
        var (rows, total) = db.Run(Named("LumProducts"));
        Assert.Equal(2, total);
        Assert.Equal(["A", "C"], rows.Select(r => r["name"]));
    }

    [Fact]
    public void Literal_percent_in_a_value_is_not_a_wildcard()
    {
        using var db = new Db();
        db.Product("A", db.Brand("100% Audio"));
        db.Product("B", db.Brand("1000 Watts"));
        var (rows, _) = db.Run(Named("HundredPercent"));
        Assert.Equal(["A"], rows.Select(r => r["name"]));
    }

    [Fact]
    public void Lookup_q_percent_and_deleted_brand()
    {
        using var db = new Db();
        db.Brand("Sonora");
        db.Brand("Lumina");
        db.Brand("Lumen");
        db.Brand("100% Audio");
        Exec(db.C, "UPDATE catalogue_brand SET deleted_at = '2026-10-29 10:00:00.000' WHERE name = 'Lumen'");
        var all = db.Run(QueryResolver.Lookup(E("Brand"), null, null).Query!);
        Assert.Equal(["100% Audio", "Lumina", "Sonora"], all.Rows.Select(r => r["name"]));
        Assert.Equal(3, all.Total);
        Assert.Equal(["100% Audio"], db.Run(QueryResolver.Lookup(E("Brand"), "%", null).Query!).Rows.Select(r => r["name"]));
        Assert.Equal(["Lumina"], db.Run(QueryResolver.Lookup(E("Brand"), "lum", null).Query!).Rows.Select(r => r["name"]));
    }

    [Fact]
    public void List_sort_by_reference_orders_by_display_text()
    {
        using var db = new Db();
        db.Product("P1", db.Brand("Sonora"));
        db.Product("P2", db.Brand("Lumina"));
        db.Product("P3", db.Brand("Aurel"));
        var (rows, _) = db.Run(QueryResolver.ListQuery(Model, E("Product"), new ListRequest(Sort: "brand")).Query!);
        Assert.Equal(["P3", "P2", "P1"], rows.Select(r => r["name"]));
    }

    [Fact]
    public void Named_query_sort_desc_converted_values_and_reference_condition()
    {
        using var db = new Db();
        var b = db.Brand("Lumina");
        var cat = db.Insert("Category", new() { ["name"] = "TV" });
        db.Product("Cheap", b, cat, price: 50);
        db.Product("Mid", b, cat, price: 150);
        db.Product("Top", b, cat, price: 1299);
        db.Product("NoCat", b, null, price: 2000);
        var (rows, total) = db.Run(Named("Expensive"));
        Assert.Equal(2, total);
        Assert.Equal(["Top", "Mid"], rows.Select(r => r["name"]));
        Assert.Equal(b, rows[0]["brand"]);
    }

    [Fact]
    public void Exists_sees_live_rows_only()
    {
        using var db = new Db();
        var live = db.Brand("Lumina");
        var gone = db.Brand("Lumen");
        Exec(db.C, $"UPDATE catalogue_brand SET deleted_at = '2026-10-29 10:00:00.000' WHERE id = {gone}");
        Assert.Equal(1, db.Run(QueryResolver.Exists(E("Brand"), live)).Total);
        Assert.Equal(0, db.Run(QueryResolver.Exists(E("Brand"), gone)).Total);
        Assert.Equal(0, db.Run(QueryResolver.Exists(E("Brand"), 999)).Total);
    }
}
