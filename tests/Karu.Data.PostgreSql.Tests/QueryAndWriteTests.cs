using System.Data.Common;
using Karu.Data.Dialect;
using Karu.Data.Query;
using Karu.Data.Schema;
using Karu.Metamodel;
using static Karu.Data.PostgreSql.Tests.TestSupport;

namespace Karu.Data.PostgreSql.Tests;

/// <summary>Port of the database-touching SQLite QueryAndWriteTests (design D8), each test in its own schema.</summary>
public class QueryAndWriteTests
{
    private const string DeletedAt = "2026-10-29T10:00:00Z";

    internal static void CreateTables(PostgreSqlProvider provider, DbConnection c, params EntityDef[] entities)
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
    private static Dictionary<string, object?> Values(PostgreSqlProvider p, string sku, string name = "n")
    {
        var product = Product();
        var values = new Dictionary<string, object?>
        {
            ["sku"] = sku, ["name"] = name, ["brand"] = "b", ["category"] = "Audio", ["price"] = 1.5m, ["warrantyMonths"] = 12,
        };
        return values.ToDictionary(kv => kv.Key, kv => p.Values.ToDb(product.Field(kv.Key)!, kv.Value));
    }

    /// <summary>Insert in its own transaction on its own connection, as the runtime does.</summary>
    private static long Insert(PgSchema schema, Dictionary<string, object?> values)
    {
        using var c = schema.Open();
        using var tx = c.BeginTransaction();
        using var cmd = Command(c, schema.Provider.Writes.Insert(Product(), values), tx);
        var id = Convert.ToInt64(cmd.ExecuteScalar());
        tx.Commit();
        return id;
    }

    private static CompiledQuery Paged(PostgreSqlProvider p, string sort, bool desc, int page, int size)
    {
        var r = QueryResolver.ListQuery(Product(), new ListRequest(page.ToString(), size.ToString(), sort, desc ? "desc" : "asc"));
        return p.QueryCompiler.Compile(r.Query!);
    }

    private static PgSchema WithProductTable()
    {
        var schema = new PgSchema();
        using var c = schema.Open();
        CreateTables(schema.Provider, c, Product());
        return schema;
    }

    [PostgresFact]
    public void Compiled_queries_run_and_count_matches()
    {
        using var schema = WithProductTable();
        foreach (var n in new[] { "a", "b", "c" }) Insert(schema, Values(schema.Provider, "S-" + n, n));
        var q = Paged(schema.Provider, "name", true, 1, 2);
        using var c = schema.Open();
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

    [PostgresFact]
    public void Two_inserts_get_distinct_increasing_ids()
    {
        using var schema = WithProductTable();
        var first = Insert(schema, Values(schema.Provider, "A"));
        var second = Insert(schema, Values(schema.Provider, "B"));
        Assert.NotEqual(first, second);
        Assert.True(second > first);
    }

    [PostgresFact]
    public void Injection_text_is_stored_exactly_and_table_survives()
    {
        using var schema = WithProductTable();
        const string evil = "x'); DROP TABLE catalogue_product; --";
        var id = Insert(schema, Values(schema.Provider, "A", evil));
        using var conn = schema.Open();
        Assert.Equal(evil, Scalar(conn, $"SELECT name FROM catalogue_product WHERE id = {id}"));
        Assert.Equal(1L, Scalar(conn,
            "SELECT COUNT(*) FROM information_schema.tables WHERE table_schema = current_schema() AND table_name = 'catalogue_product'"));
    }

    [PostgresFact]
    public void Duplicate_sku_maps_to_field_sku()
    {
        using var schema = WithProductTable();
        Insert(schema, Values(schema.Provider, "TV-55-OLED"));
        var ex = Assert.ThrowsAny<DbException>(() => Insert(schema, Values(schema.Provider, "TV-55-OLED", "other")));
        Assert.Equal("sku", schema.Provider.Errors.TryMapUnique(ex, Product()));
    }

    [PostgresFact]
    public void Soft_deleted_sku_can_be_reused()
    {
        using var schema = WithProductTable();
        Insert(schema, Values(schema.Provider, "TV-55-OLED"));
        using (var c = schema.Open())
            Exec(c, $"UPDATE catalogue_product SET deleted_at = '{DeletedAt}' WHERE sku = 'TV-55-OLED'");
        var second = Insert(schema, Values(schema.Provider, "TV-55-OLED", "again"));
        using var conn = schema.Open();
        Assert.Equal(2L, Scalar(conn, "SELECT COUNT(*) FROM catalogue_product WHERE sku = 'TV-55-OLED'"));
        Assert.Equal(second, Scalar(conn, "SELECT id FROM catalogue_product WHERE sku = 'TV-55-OLED' AND deleted_at IS NULL"));
    }

    [PostgresFact]
    public void Non_unique_errors_map_to_null()
    {
        using var schema = new PgSchema();
        using var c = schema.Open();
        var ex = Assert.ThrowsAny<DbException>(() => Exec(c, "SELECT * FROM missing_table"));
        Assert.Null(schema.Provider.Errors.TryMapUnique(ex, Product()));
    }

    [PostgresFact]
    public void Unique_violation_of_another_entity_maps_to_null()
    {
        using var schema = WithProductTable();
        Insert(schema, Values(schema.Provider, "A"));
        var ex = Assert.ThrowsAny<DbException>(() => Insert(schema, Values(schema.Provider, "A")));
        var other = new EntityDef("catalogue", "Gadget", [Field("sku", FieldType.String, unique: true)]);
        Assert.Null(schema.Provider.Errors.TryMapUnique(ex, other));
    }

    [PostgresFact]
    public void Deleted_rows_are_not_counted()
    {
        using var schema = WithProductTable();
        foreach (var n in new[] { "a", "b", "c" }) Insert(schema, Values(schema.Provider, "S-" + n, n));
        using var c = schema.Open();
        Exec(c, $"UPDATE catalogue_product SET deleted_at = '{DeletedAt}' WHERE sku = 'S-b'");
        var q = Paged(schema.Provider, "name", false, 1, 20);
        using var count = Command(c, q.Count);
        Assert.Equal(2L, Convert.ToInt64(count.ExecuteScalar()));
    }
}

/// <summary>Joins, the live-row filter and LIKE escaping against a PostgreSQL schema (port of the SQLite ReferenceQueryTests).</summary>
public class ReferenceQueryTests
{
    private static readonly AppModel Model = Catalogue();
    private static EntityDef E(string name) => Model.FindEntity("Catalogue." + name)!;
    private const string DeletedAt = "2026-10-29T10:00:00Z";

    private sealed class Db : IDisposable
    {
        private readonly PgSchema _schema = new();
        public DbConnection C { get; }
        private PostgreSqlProvider P => _schema.Provider;

        public Db()
        {
            C = _schema.Open();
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
            _schema.Dispose();
        }
    }

    [PostgresFact]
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

    [PostgresFact]
    public void One_of_three_deleted_leaves_total_two_for_list_and_named_query()
    {
        using var db = new Db();
        var b = db.Brand("Lumina");
        db.Product("Gamma", b);
        db.Product("Alpha", b);
        db.Product("Beta", b);
        Exec(db.C, $"UPDATE catalogue_product SET deleted_at = '{DeletedAt}' WHERE name = 'Alpha'");
        var list = db.Run(QueryResolver.ListQuery(Model, E("Product"), new ListRequest()).Query!);
        Assert.Equal(2, list.Total);
        Assert.Equal(2, list.Rows.Count);
        var all = db.Run(db.Named("AllProducts"));
        Assert.Equal(2, all.Total);
        Assert.Equal(["Beta", "Gamma"], all.Rows.Select(r => r["name"]));
    }

    [PostgresFact]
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

    [PostgresFact]
    public void Literal_percent_in_a_value_is_not_a_wildcard()
    {
        using var db = new Db();
        db.Product("A", db.Brand("100% Audio"));
        db.Product("B", db.Brand("1000 Watts"));
        var (rows, _) = db.Run(db.Named("HundredPercent"));
        Assert.Equal(["A"], rows.Select(r => r["name"]));
    }

    [PostgresFact]
    public void Lookup_q_percent_and_deleted_brand()
    {
        using var db = new Db();
        db.Brand("Sonora");
        db.Brand("Lumina");
        db.Brand("Lumen");
        db.Brand("100% Audio");
        Exec(db.C, $"UPDATE catalogue_brand SET deleted_at = '{DeletedAt}' WHERE name = 'Lumen'");
        var all = db.Run(QueryResolver.Lookup(E("Brand"), null, null).Query!);
        Assert.Equal(["100% Audio", "Lumina", "Sonora"], all.Rows.Select(r => r["name"]));
        Assert.Equal(3, all.Total);
        Assert.Equal(["100% Audio"], db.Run(QueryResolver.Lookup(E("Brand"), "%", null).Query!).Rows.Select(r => r["name"]));
        Assert.Equal(["Lumina"], db.Run(QueryResolver.Lookup(E("Brand"), "lum", null).Query!).Rows.Select(r => r["name"]));
    }

    [PostgresFact]
    public void List_sort_by_reference_orders_by_display_text()
    {
        using var db = new Db();
        db.Product("P1", db.Brand("Sonora"));
        db.Product("P2", db.Brand("Lumina"));
        db.Product("P3", db.Brand("Aurel"));
        var (rows, _) = db.Run(QueryResolver.ListQuery(Model, E("Product"), new ListRequest(Sort: "brand")).Query!);
        Assert.Equal(["P3", "P2", "P1"], rows.Select(r => r["name"]));
    }

    [PostgresFact]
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

    [PostgresFact]
    public void Exists_sees_live_rows_only()
    {
        using var db = new Db();
        var live = db.Brand("Lumina");
        var gone = db.Brand("Lumen");
        Exec(db.C, $"UPDATE catalogue_brand SET deleted_at = '{DeletedAt}' WHERE id = {gone}");
        Assert.Equal(1, db.Run(QueryResolver.Exists(E("Brand"), live)).Total);
        Assert.Equal(0, db.Run(QueryResolver.Exists(E("Brand"), gone)).Total);
        Assert.Equal(0, db.Run(QueryResolver.Exists(E("Brand"), 999)).Total);
    }
}
