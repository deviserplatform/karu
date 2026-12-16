using System.Data.Common;
using Karu.Data.Dialect;
using Karu.Data.Query;
using Karu.Data.Schema;
using Karu.Metamodel;
using static Karu.Tests.TestSupport;

namespace Karu.Tests;

/// <summary>Insert, paging, uniqueness and soft-delete behaviour of the write and query builders on each provider's database.</summary>
public class QueryAndWriteTests
{
    internal static void CreateTables(IDialectProvider provider, DbConnection c, params EntityDef[] entities)
    {
        foreach (var e in entities)
            Exec(c, string.Join("\n", SchemaOperation.ForNewEntity(e).Select(provider.Ddl.Render)));
    }

    internal static DbCommand Command(DbConnection c, CompiledSql sql, DbTransaction? tx = null)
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

    /// <summary>Storage values through the provider's converter, as the record service binds them.</summary>
    private static Dictionary<string, object?> Values(IDialectProvider p, string sku, string name = "n")
    {
        var product = Product();
        var values = new Dictionary<string, object?>
        {
            ["sku"] = sku, ["name"] = name, ["brand"] = "b", ["category"] = "Audio", ["price"] = 1.5m, ["warrantyMonths"] = 12,
        };
        return values.ToDictionary(kv => kv.Key, kv => p.Values.ToDb(product.Field(kv.Key)!, kv.Value));
    }

    /// <summary>Insert in its own transaction on its own connection, as the runtime does.</summary>
    private static long Insert(TestDb db, Dictionary<string, object?> values)
    {
        using var c = db.Open();
        using var tx = c.BeginTransaction();
        using var cmd = Command(c, db.Provider.Writes.Insert(Product(), values), tx);
        var id = Convert.ToInt64(cmd.ExecuteScalar());
        tx.Commit();
        return id;
    }

    private static CompiledQuery Paged(IDialectProvider p, string sort, bool desc, int page, int size)
    {
        var r = QueryResolver.ListQuery(Product(), new ListRequest(page.ToString(), size.ToString(), sort, desc ? "desc" : "asc"));
        return p.QueryCompiler.Compile(r.Query!);
    }

    private static TestDb WithProductTable()
    {
        var db = new TestDb();
        using var c = db.Open();
        CreateTables(db.Provider, c, Product());
        return db;
    }

    [DbFact]
    public void Compiled_queries_run_and_count_matches()
    {
        using var db = WithProductTable();
        foreach (var n in new[] { "a", "b", "c" }) Insert(db, Values(db.Provider, "S-" + n, n));
        var q = Paged(db.Provider, "name", true, 1, 2);
        using var c = db.Open();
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

    [DbFact]
    public void Two_inserts_get_increasing_ids()
    {
        using var db = WithProductTable();
        var first = Insert(db, Values(db.Provider, "A"));
        var second = Insert(db, Values(db.Provider, "B"));
        Assert.True(second > first);
    }

    [DbFact]
    public void Two_inserts_get_distinct_increasing_ids()
    {
        using var db = WithProductTable();
        var first = Insert(db, Values(db.Provider, "A"));
        var second = Insert(db, Values(db.Provider, "B"));
        Assert.NotEqual(first, second);
        Assert.True(second > first);
    }

    [DbFact]
    public void Injection_text_is_stored_exactly_and_table_survives()
    {
        using var db = WithProductTable();
        const string evil = "x'); DROP TABLE catalogue_product; --";
        var id = Insert(db, Values(db.Provider, "A", evil));
        using var conn = db.Open();
        Assert.Equal(evil, Scalar(conn, $"SELECT name FROM catalogue_product WHERE id = {id}"));
        Assert.Equal(1L, Scalar(conn, Dialect.TableExistsSql("catalogue_product")));
    }

    [DbFact]
    public void Duplicate_sku_maps_to_field_sku()
    {
        using var db = WithProductTable();
        Insert(db, Values(db.Provider, "TV-55-OLED"));
        var ex = Assert.ThrowsAny<DbException>(() => Insert(db, Values(db.Provider, "TV-55-OLED", "other")));
        Assert.Equal("sku", db.Provider.Errors.TryMapUnique(ex, Product()));
    }

    [DbFact]
    public void Soft_deleted_sku_can_be_reused()
    {
        using var db = WithProductTable();
        Insert(db, Values(db.Provider, "TV-55-OLED"));
        using (var c = db.Open())
            Exec(c, $"UPDATE catalogue_product SET deleted_at = {Dialect.DeletedAtLiteral} WHERE sku = 'TV-55-OLED'");
        var second = Insert(db, Values(db.Provider, "TV-55-OLED", "again"));
        using var conn = db.Open();
        Assert.Equal(2L, Scalar(conn, "SELECT COUNT(*) FROM catalogue_product WHERE sku = 'TV-55-OLED'"));
        Assert.Equal(second, Scalar(conn, "SELECT id FROM catalogue_product WHERE sku = 'TV-55-OLED' AND deleted_at IS NULL"));
    }

    [DbFact]
    public void Non_unique_errors_map_to_null()
    {
        using var db = new TestDb();
        using var c = db.Open();
        var ex = Assert.ThrowsAny<DbException>(() => Exec(c, "SELECT * FROM missing_table"));
        Assert.Null(db.Provider.Errors.TryMapUnique(ex, Product()));
    }

    [DbFact]
    public void Unique_violation_of_another_entity_maps_to_null()
    {
        using var db = WithProductTable();
        Insert(db, Values(db.Provider, "A"));
        var ex = Assert.ThrowsAny<DbException>(() => Insert(db, Values(db.Provider, "A")));
        var other = new EntityDef("catalogue", "Gadget", [Field("sku", FieldType.String, unique: true)]);
        Assert.Null(db.Provider.Errors.TryMapUnique(ex, other));
    }

    [DbFact]
    public void Deleted_rows_are_not_counted()
    {
        using var db = WithProductTable();
        foreach (var n in new[] { "a", "b", "c" }) Insert(db, Values(db.Provider, "S-" + n, n));
        using var c = db.Open();
        Exec(c, $"UPDATE catalogue_product SET deleted_at = {Dialect.DeletedAtLiteral} WHERE sku = 'S-b'");
        var q = Paged(db.Provider, "name", false, 1, 20);
        using var count = Command(c, q.Count);
        Assert.Equal(2L, Convert.ToInt64(count.ExecuteScalar()));
    }
}

/// <summary>Joins, the live-row filter and LIKE escaping against each provider's database.</summary>
public class ReferenceQueryTests
{
    private static readonly AppModel Model = Catalogue();
    private static EntityDef E(string name) => Model.FindEntity("Catalogue." + name)!;

    private sealed class Db : IDisposable
    {
        private readonly TestDb _db = new();
        public DbConnection C { get; }
        private IDialectProvider P => _db.Provider;

        public Db()
        {
            C = _db.Open();
            QueryAndWriteTests.CreateTables(P, C, E("Brand"), E("Category"), E("Product"));
        }

        public long Insert(string entity, Dictionary<string, object?> values)
        {
            var e = E(entity);
            var sql = P.Writes.Insert(e, values.ToDictionary(kv => kv.Key, kv => P.Values.ToDb(e.Field(kv.Key)!, kv.Value)));
            using var cmd = QueryAndWriteTests.Command(C, sql);
            return Convert.ToInt64(cmd.ExecuteScalar());
        }

        public long Brand(string name) => Insert("Brand", new() { ["name"] = name });

        public long Product(string name, long brand, long? category = null, decimal price = 10, string status = "Active") =>
            Insert("Product", new()
            {
                ["sku"] = "S-" + name, ["name"] = name, ["brand"] = brand, ["category"] = category, ["price"] = price, ["status"] = status,
            });

        /// <summary>Data rows keyed by path (reference display columns skipped) and the count.</summary>
        public (List<Dictionary<string, object?>> Rows, long Total) Run(ResolvedQuery rq)
        {
            var compiled = P.QueryCompiler.Compile(rq);
            var rows = new List<Dictionary<string, object?>>();
            using (var cmd = QueryAndWriteTests.Command(C, compiled.Data))
            using (var reader = cmd.ExecuteReader())
                while (reader.Read())
                {
                    var raw = new Dictionary<string, object?>();
                    for (var i = 0; i < reader.FieldCount; i++) raw[reader.GetName(i)] = reader.IsDBNull(i) ? null : reader.GetValue(i);
                    rows.Add(compiled.Values(raw).Where(v => v.Field.DisplayOf is null or "")
                        .ToDictionary(v => v.Field.Path, v => v.Stored));
                }
            using var count = QueryAndWriteTests.Command(C, compiled.Count);
            return (rows, Convert.ToInt64(count.ExecuteScalar()));
        }

        public ResolvedQuery Named(string query, ListRequest? request = null) =>
            QueryResolver.NamedQuery(Model, Model.FindQuery("catalogue", query)!, request ?? new ListRequest(), P.Values).Query!;

        public void Dispose()
        {
            C.Dispose();
            _db.Dispose();
        }
    }

    [DbFact]
    public void Join_rows_hold_paths_and_null_for_unset_reference()
    {
        using var db = new Db();
        var lumina = db.Brand("Lumina");
        var av = db.Insert("Category", new() { ["name"] = "AV" });
        var tv = db.Insert("Category", new() { ["name"] = "Televisions", ["parent"] = av });
        var radios = db.Insert("Category", new() { ["name"] = "Radios" });
        db.Product("OLED", lumina, tv);
        db.Product("Tuner", lumina, radios);
        var (rows, total) = db.Run(db.Named("ProductTree"));
        Assert.Equal(2, total);
        Assert.Equal("Lumina", rows[0]["brand.name"]);
        Assert.Equal("AV", rows[0]["category.parent.name"]);
        Assert.Null(rows[1]["category.parent.name"]);
        Assert.IsType<long>(rows[0]["id"]);
    }

    [DbFact]
    public void One_of_three_deleted_leaves_total_two_for_list_and_named_query()
    {
        using var db = new Db();
        var b = db.Brand("Lumina");
        db.Product("Gamma", b);
        db.Product("Alpha", b);
        db.Product("Beta", b);
        Exec(db.C, $"UPDATE catalogue_product SET deleted_at = {Dialect.DeletedAtLiteral} WHERE name = 'Alpha'");
        var list = db.Run(QueryResolver.ListQuery(Model, E("Product"), new ListRequest()).Query!);
        Assert.Equal(2, list.Total);
        Assert.Equal(2, list.Rows.Count);
        var all = db.Run(db.Named("AllProducts"));
        Assert.Equal(2, all.Total);
        Assert.Equal(["Beta", "Gamma"], all.Rows.Select(r => r["name"]));
    }

    [DbFact]
    public void Starts_with_on_reference_path_ignores_ascii_case()
    {
        using var db = new Db();
        var lumina = db.Brand("Lumina");
        var sonora = db.Brand("Sonora");
        db.Product("A", lumina);
        db.Product("B", sonora);
        db.Product("C", db.Brand("LUMEN"));
        var (rows, total) = db.Run(db.Named("LumProducts"));
        Assert.Equal(2, total);
        Assert.Equal(["A", "C"], rows.Select(r => r["name"]));
    }

    [DbFact]
    public void Literal_percent_in_a_value_is_not_a_wildcard()
    {
        using var db = new Db();
        db.Product("A", db.Brand("100% Audio"));
        db.Product("B", db.Brand("1000 Watts"));
        var (rows, _) = db.Run(db.Named("HundredPercent"));
        Assert.Equal(["A"], rows.Select(r => r["name"]));
    }

    [DbFact]
    public void Lookup_q_percent_and_deleted_brand()
    {
        using var db = new Db();
        db.Brand("Sonora");
        db.Brand("Lumina");
        db.Brand("Lumen");
        db.Brand("100% Audio");
        Exec(db.C, $"UPDATE catalogue_brand SET deleted_at = {Dialect.DeletedAtLiteral} WHERE name = 'Lumen'");
        var all = db.Run(QueryResolver.Lookup(E("Brand"), null, null).Query!);
        Assert.Equal(["100% Audio", "Lumina", "Sonora"], all.Rows.Select(r => r["name"]));
        Assert.Equal(3, all.Total);
        Assert.Equal(["100% Audio"], db.Run(QueryResolver.Lookup(E("Brand"), "%", null).Query!).Rows.Select(r => r["name"]));
        Assert.Equal(["Lumina"], db.Run(QueryResolver.Lookup(E("Brand"), "lum", null).Query!).Rows.Select(r => r["name"]));
    }

    [DbFact]
    public void List_sort_by_reference_orders_by_display_text()
    {
        using var db = new Db();
        db.Product("P1", db.Brand("Sonora"));
        db.Product("P2", db.Brand("Lumina"));
        db.Product("P3", db.Brand("Aurel"));
        var (rows, _) = db.Run(QueryResolver.ListQuery(Model, E("Product"), new ListRequest(Sort: "brand")).Query!);
        Assert.Equal(["P3", "P2", "P1"], rows.Select(r => r["name"]));
    }

    [DbFact]
    public void Named_query_sort_desc_converted_values_and_reference_condition()
    {
        using var db = new Db();
        var b = db.Brand("Lumina");
        var cat = db.Insert("Category", new() { ["name"] = "TV" });
        db.Product("Cheap", b, cat, price: 50);
        db.Product("Mid", b, cat, price: 150);
        db.Product("Top", b, cat, price: 1299);
        db.Product("NoCat", b, null, price: 2000);
        var (rows, total) = db.Run(db.Named("Expensive"));
        Assert.Equal(2, total);
        Assert.Equal(["Top", "Mid"], rows.Select(r => r["name"]));
        Assert.Equal(b, rows[0]["brand"]);
    }

    [DbFact]
    public void Exists_sees_live_rows_only()
    {
        using var db = new Db();
        var live = db.Brand("Lumina");
        var gone = db.Brand("Lumen");
        Exec(db.C, $"UPDATE catalogue_brand SET deleted_at = {Dialect.DeletedAtLiteral} WHERE id = {gone}");
        Assert.Equal(1, db.Run(QueryResolver.Exists(E("Brand"), live)).Total);
        Assert.Equal(0, db.Run(QueryResolver.Exists(E("Brand"), gone)).Total);
        Assert.Equal(0, db.Run(QueryResolver.Exists(E("Brand"), 999)).Total);
    }
}
