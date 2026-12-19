using System.Data.Common;
using Dapper;
using Karu.Data.Dialect;
using Karu.Data.Query;
using Karu.Extensions.Sdk;
using Karu.Metamodel;

namespace Karu.Tests;

/// <summary>
/// add-composite-keys 2.1 to 2.3: reads of a composite-keyed entity on one provider, with the tables created by the test. One
/// copy, linked into the SQLite and PostgreSQL test projects; both assert the same literal results. Entities (mapped, built in
/// code): <c>Order</c> (integer key) and <c>OrderLine</c> (key <c>order</c> reference + <c>product</c> integer, plus
/// <c>quantity</c>), and <c>Line</c>, the same table read as a child of <c>Order</c> (its owner is the key's first part).
/// </summary>
internal sealed class CompositeKeyReadScenarios
{
    /// <param name="Provider">The provider the tables are created on.</param>
    /// <param name="Open">Opens a connection to the database that holds them.</param>
    /// <param name="Postgres">True for PostgreSQL. The column types come from <c>Dialect.MappedTypes</c>; the flag is not read.</param>
    public sealed record Db(IDialectProvider Provider, Func<DbConnection> Open, bool Postgres);

    static EntityStorage Storage(KeyGeneration generation) =>
        new(StorageMode.Mapped, null, generation, null, SoftDeleteDef.None, DeleteMode.Hard, false, [], null);

    static FieldDef F(string entity, string name, FieldType type, string column, bool required = true, ReferenceTarget? target = null) =>
        new(name, type, column, Label.ForField("sales", entity, name), required: required, target: target, mapped: true);

    static readonly ReferenceTarget OrderTarget = new("Sales.Order", "orders", null, "order_id", Mapped: true);

    static readonly EntityDef Order = new("sales", "Order", [F("Order", "customer", FieldType.String, "customer")],
        storage: Storage(KeyGeneration.Identity), table: "orders", id: FieldDef.ForMappedId("order_id"));

    static readonly FieldDef LineOrder = F("OrderLine", "order", FieldType.Ref, "order_id", target: OrderTarget);
    static readonly FieldDef LineProduct = F("OrderLine", "product", FieldType.Int, "product_id");
    static readonly FieldDef LineQuantity = F("OrderLine", "quantity", FieldType.Int, "quantity");

    static readonly EntityDef OrderLine = new("sales", "OrderLine", [LineOrder, LineProduct, LineQuantity],
        storage: Storage(KeyGeneration.None), table: "order_lines", key: KeyDef.Composite([LineOrder, LineProduct]));

    static readonly FieldDef ChildOrder = FieldDef.ForOwner("sales", "Line", "order", OrderTarget, "order_id");
    static readonly FieldDef ChildProduct = F("Line", "product", FieldType.Int, "product_id");

    static readonly EntityDef Line = new("sales", "Line", [ChildOrder, ChildProduct, F("Line", "quantity", FieldType.Int, "quantity")],
        owner: new OwnerDef("Sales.Order", "lines"), ownerField: ChildOrder,
        storage: Storage(KeyGeneration.None), table: "order_lines", key: KeyDef.Composite([ChildOrder, ChildProduct]));

    static readonly AppModel Model = new("sales", "Sales", [new FeatureDef("sales", "Sales", [Order, OrderLine])],
        new DataSourceDef("default", "sqlite", null));

    /// <summary>The golden cases: each read of the composite-keyed entity, the SQL it compiles to.</summary>
    public static readonly IReadOnlyList<string> GoldenNames =
    [
        "composite_key_get", "composite_key_exists", "composite_key_unique_count", "composite_key_unique_count_excluding",
        "composite_key_matching", "composite_key_matching_condition", "composite_key_snapshots", "composite_key_referenced_by",
        "composite_key_list", "composite_key_list_sorted", "composite_key_child_live_ids", "composite_key_child_owned_by",
        "composite_key_child_count",
    ];

    static RecordKey K(long order, long product) => RecordKey.Of(order, product);

    static ResolvedQuery Query(string name, IValueConverter values) => name switch
    {
        "composite_key_get" => QueryResolver.ByKey(Model, OrderLine, K(1, 20), null, values),
        "composite_key_exists" => QueryResolver.ExistsKey(OrderLine, K(1, 20), values),
        "composite_key_unique_count" => QueryResolver.UniqueCountKey(OrderLine, LineQuantity, 5L, null, values),
        "composite_key_unique_count_excluding" => QueryResolver.UniqueCountKey(OrderLine, LineQuantity, 5L, K(1, 10), values),
        "composite_key_matching" => QueryResolver.MatchingKeys(Model, OrderLine, [K(1, 10), K(2, 20), K(3, 99)], null, values),
        "composite_key_matching_condition" => QueryResolver.MatchingKeys(Model, OrderLine, [K(1, 10), K(2, 20)],
            new CondCompare("quantity", CondOp.Eq, 5L), values),
        "composite_key_snapshots" => QueryResolver.SnapshotsOfKeys(Model, OrderLine, [K(1, 10), K(2, 20)], ["quantity"], values),
        "composite_key_referenced_by" => QueryResolver.ReferencedByKey(OrderLine, LineOrder, RecordKey.Of(1L), values),
        "composite_key_list" => QueryResolver.ListQuery(Model, OrderLine, new ListRequest()).Query!,
        "composite_key_list_sorted" => QueryResolver.ListQuery(Model, OrderLine, new ListRequest(Sort: "quantity")).Query!,
        "composite_key_child_live_ids" => ChildQueries.LiveIdsOfKey(Line, RecordKey.Of(1L), values),
        "composite_key_child_owned_by" => ChildQueries.OwnedByKey(Line, RecordKey.Of(1L), K(1, 20), values),
        "composite_key_child_count" => ChildQueries.CountOfKey(Line, RecordKey.Of(1L), values),
        _ => throw new ArgumentException(name),
    };

    /// <summary>The golden text of <paramref name="name"/> for a dialect's compiler and converter.</summary>
    public static string GoldenSql(string name, IQueryCompiler compiler, IValueConverter values)
    {
        var compiled = compiler.Compile(Query(name, values));
        return $"-- data\n{compiled.Data.Sql}\n\n-- count\n{compiled.Count.Sql}\n";
    }

    readonly Db db;

    public CompositeKeyReadScenarios(Db db)
    {
        this.db = db;
        var (id, @int) = (Dialect.MappedTypes.BigInt, Dialect.MappedTypes.Int);
        Exec($"CREATE TABLE orders (order_id {id} PRIMARY KEY NOT NULL, customer varchar(50) NOT NULL)");
        Exec($"CREATE TABLE order_lines (order_id {id} NOT NULL REFERENCES orders (order_id), product_id {@int} NOT NULL, " +
             $"quantity {@int} NOT NULL, PRIMARY KEY (order_id, product_id))");
        Exec("INSERT INTO orders (order_id, customer) VALUES (1, 'Ann'), (2, 'Bob'), (3, 'Cy')");
        Exec("INSERT INTO order_lines (order_id, product_id, quantity) VALUES (1, 10, 5), (1, 20, 5), (1, 30, 7), (2, 10, 5), (2, 20, 1), (3, 10, 2)");
    }

    // ---- helpers ---------------------------------------------------------------------------------------------

    void Exec(string sql)
    {
        using var c = db.Open();
        c.Execute(sql);
    }

    IValueConverter Values => db.Provider.Values;

    /// <summary>The rows of the data statement as "c0,c1,..." text, in statement order.</summary>
    List<string> Rows(ResolvedQuery query)
    {
        var sql = db.Provider.QueryCompiler.Compile(query).Data;
        using var c = db.Open();
        return [.. c.Query(sql.Sql, new DynamicParameters(sql.Parameters))
            .Select(r => string.Join(",", ((IDictionary<string, object?>)r).Values))];
    }

    long Count(ResolvedQuery query)
    {
        var sql = db.Provider.QueryCompiler.Compile(query).Count;
        using var c = db.Open();
        return Convert.ToInt64(c.ExecuteScalar(sql.Sql, new DynamicParameters(sql.Parameters)));
    }

    // ---- scenarios -------------------------------------------------------------------------------------------

    /// <summary>"Get an order line by its composite key": one row for the full key, none when either part differs, and
    /// no row when the two parts are swapped.</summary>
    public void Get_by_composite_key_matches_both_columns()
    {
        Assert.Equal(["1,Ann,20,5"], Rows(QueryResolver.ByKey(Model, OrderLine, K(1, 20), null, Values)));
        Assert.Empty(Rows(QueryResolver.ByKey(Model, OrderLine, K(2, 30), null, Values)));
        Assert.Empty(Rows(QueryResolver.ByKey(Model, OrderLine, K(20, 1), null, Values)));
        Assert.Equal(1, Count(QueryResolver.ByKey(Model, OrderLine, K(2, 20), null, Values)));
    }

    /// <summary>Exists and unique-count by composite key.</summary>
    public void Exists_and_unique_count_match_both_columns()
    {
        Assert.Equal(1, Count(QueryResolver.ExistsKey(OrderLine, K(1, 20), Values)));
        Assert.Equal(0, Count(QueryResolver.ExistsKey(OrderLine, K(2, 30), Values)));
        Assert.Equal(3, Count(QueryResolver.UniqueCountKey(OrderLine, LineQuantity, 5L, null, Values)));
        Assert.Equal(2, Count(QueryResolver.UniqueCountKey(OrderLine, LineQuantity, 5L, K(1, 10), Values)));
        Assert.Equal(3, Count(QueryResolver.UniqueCountKey(OrderLine, LineQuantity, 5L, K(1, 99), Values)));
        Assert.Equal(1, Count(QueryResolver.UniqueCountKey(OrderLine, LineQuantity, 7L, K(1, 10), Values)));
        Assert.Equal(0, Count(QueryResolver.UniqueCountKey(OrderLine, LineQuantity, 7L, K(1, 30), Values)));
    }

    /// <summary>"MatchingKeys with several composite keys": the rows run against the database are exactly the listed keys,
    /// not the cross product of their parts ((1,20) and (2,10) exist but are not listed).</summary>
    public void Matching_several_composite_keys_returns_exactly_those_rows()
    {
        Assert.Equal(["1,10", "2,20"], Rows(QueryResolver.MatchingKeys(Model, OrderLine, [K(2, 20), K(1, 10), K(3, 99)], null, Values)));
        Assert.Equal(["1,10"], Rows(QueryResolver.MatchingKeys(Model, OrderLine, [K(1, 10), K(2, 20)], new CondCompare("quantity", CondOp.Eq, 5L), Values)));
        Assert.Equal(2, Count(QueryResolver.MatchingKeys(Model, OrderLine, [K(1, 10), K(2, 20)], null, Values)));
        Assert.Empty(Rows(QueryResolver.MatchingKeys(Model, OrderLine, [], null, Values)));
        Assert.Equal(["2,20"], Rows(QueryResolver.MatchingKeys(Model, OrderLine, [K(2, 20)], null, Values)));
    }

    /// <summary>Snapshots by composite key: the key columns, then the requested path.</summary>
    public void Snapshots_read_composite_keys()
    {
        Assert.Equal(["1,10,5", "2,20,1"], Rows(QueryResolver.SnapshotsOfKeys(Model, OrderLine, [K(2, 20), K(1, 10), K(1, 99)], ["quantity"], Values)));
    }

    /// <summary>Referenced-by through the order part of a composite-keyed entity.</summary>
    public void Referenced_by_counts_rows_of_a_composite_entity()
    {
        Assert.Equal(3, Count(QueryResolver.ReferencedByKey(OrderLine, LineOrder, RecordKey.Of(1L), Values)));
        Assert.Equal(0, Count(QueryResolver.ReferencedByKey(OrderLine, LineOrder, RecordKey.Of(9L), Values)));
    }

    /// <summary>"Sort tie-break on two columns": ties on a declared sort field end with every key column, in key order.</summary>
    public void Sort_tie_break_ends_with_every_key_column()
    {
        var sorted = QueryResolver.ListQuery(Model, OrderLine, new ListRequest(Sort: "quantity", Size: "100")).Query!;
        Assert.Equal(["2,20,1", "3,10,2", "1,10,5", "1,20,5", "2,10,5", "1,30,7"],
            Rows(sorted).Select(Reorder).ToList());
        var desc = QueryResolver.ListQuery(Model, OrderLine, new ListRequest(Sort: "quantity", Dir: "desc", Size: "100")).Query!;
        Assert.Equal(["1,30,7", "1,10,5", "1,20,5", "2,10,5", "3,10,2", "2,20,1"], Rows(desc).Select(Reorder).ToList());
        Assert.Equal(["1,10,5", "1,20,5", "1,30,7", "2,10,5", "2,20,1", "3,10,2"],
            Rows(QueryResolver.ListQuery(Model, OrderLine, new ListRequest(Size: "100")).Query!).Select(Reorder).ToList());
    }

    // The list's columns are order, the order's display (customer), product, quantity: drop the display.
    static string Reorder(string row) => row.Split(',') is [var order, _, var product, var quantity] ? $"{order},{product},{quantity}" : row;

    /// <summary>The composite child's reads (owner part bound from the owner): live keys, the owner check and the count.</summary>
    public void Child_reads_bind_the_owner_and_every_key_part()
    {
        Assert.Equal(["1,10", "1,20", "1,30"], Rows(ChildQueries.LiveIdsOfKey(Line, RecordKey.Of(1L), Values)));
        Assert.Equal(1, Count(ChildQueries.OwnedByKey(Line, RecordKey.Of(1L), K(1, 20), Values)));
        Assert.Equal(0, Count(ChildQueries.OwnedByKey(Line, RecordKey.Of(2L), K(1, 20), Values)));
        Assert.Equal(1, Count(ChildQueries.OwnedByKey(Line, RecordKey.Of(1L), RecordKey.Of(20L), Values)));
        Assert.Equal(0, Count(ChildQueries.OwnedByKey(Line, RecordKey.Of(1L), RecordKey.Of(40L), Values)));
        Assert.Equal(3, Count(ChildQueries.CountOfKey(Line, RecordKey.Of(1L), Values)));
    }
}
