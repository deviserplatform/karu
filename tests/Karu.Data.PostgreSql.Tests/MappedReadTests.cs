using System.Data.Common;
using Dapper;
using Karu.Data.Dialect;
using Karu.Data.Query;
using Karu.Metamodel;
using Karu.Scenarios;
using static Karu.Data.PostgreSql.Tests.MappedReadModelG5;

namespace Karu.Data.PostgreSql.Tests;

/// <summary>add-storage-mapping 5.3: reads of mapped tables on PostgreSQL (code-built model, tables made by this test):
/// mixed-case names, a nullable flag, a nullable timestamp, a mapped join target and a read-only view.</summary>
public class MappedReadTests
{
    private static readonly AppModel Mapped = MappedReadModelG5.Model("postgresql");

    private static void Exec(DbConnection c, string sql)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    private static void Seed(DbConnection c) => Exec(c, """

        CREATE TABLE categories (category_id smallint PRIMARY KEY, name text NOT NULL);
        CREATE TABLE "Customers" ("CustomerID" integer PRIMARY KEY, "CompanyName" text COLLATE "C" NOT NULL);
        CREATE TABLE products (product_id integer PRIMARY KEY, product_name text NOT NULL, category_id smallint, unit_price numeric(12,2), is_deleted boolean);
        CREATE TABLE "Orders" ("OrderID" integer PRIMARY KEY, "CustomerID" integer, "OrderDate" timestamp, "ShipCity" text, "CancelledAt" timestamp);
        CREATE VIEW product_sales AS SELECT product_id, product_name, 3 AS total_sold FROM products;
        INSERT INTO categories VALUES (10, 'Books'), (11, 'Games'), (12, 'Music');
        INSERT INTO "Customers" VALUES (1, 'Zeta Ltd'), (2, 'acme');
        INSERT INTO products (product_id, product_name, category_id, unit_price, is_deleted) VALUES
            (1, 'Alpha', 10, 5.5, false), (2, 'Beta', 11, 7.25, true), (3, 'Gamma', NULL, 1, NULL);
        INSERT INTO "Orders" ("OrderID", "CustomerID", "OrderDate", "ShipCity", "CancelledAt") VALUES
            (101, 1, '2026-01-02 10:00:00', 'Berlin', NULL),
            (102, 1, '2026-01-03 10:00:00', 'Paris', '2026-01-04 10:00:00'),
            (103, 2, '2026-01-05 10:00:00', 'Bern', NULL);
        """);

    private static List<IDictionary<string, object?>> Run(DbConnection c, CompiledSql sql) =>
        c.Query(sql.Sql, new DynamicParameters(sql.Parameters)).Cast<IDictionary<string, object>>()
            .Select(r => (IDictionary<string, object?>)r.ToDictionary(kv => kv.Key, kv => (object?)kv.Value)).ToList();

    private static long Id(object? value) => Convert.ToInt64(value, System.Globalization.CultureInfo.InvariantCulture);

    private static IEnumerable<long> Ids(List<IDictionary<string, object?>> rows) => rows.Select(r => Id(r["c0"]));

    private static (List<IDictionary<string, object?>> Rows, long Total) List(IDialectProvider p, DbConnection c, EntityDef e,
        ListRequest? request = null)
    {
        var compiled = p.QueryCompiler.Compile(QueryResolver.ListQuery(Mapped, e, request ?? new ListRequest()).Query!);
        return (Run(c, compiled.Data), Id(Run(c, compiled.Count).Single()["count"]));
    }

    [PostgresFact]
    public void Flag_hides_a_row_and_a_null_flag_counts_live()
    {
        using var schema = new PgSchema();
        using var c = schema.Open();
        var p = schema.Provider;
        Seed(c);
        var (rows, total) = List(p, c, Product);
        // 1 live (flag 0), 2 hidden (flag 1), 3 live (flag null): ordered by id.
        Assert.Equal([1L, 3L], Ids(rows));
        Assert.Equal(2, total);
        Assert.Equal(["Alpha", "Gamma"], rows.Select(r => r["c1"]));
        Assert.Equal(10, Id(rows[0]["c2"]));
        Assert.Equal("Books", rows[0]["c3"]);
        Assert.Null(rows[1]["c2"]);
    }

    [PostgresFact]
    public void Timestamp_hides_a_row()
    {
        using var schema = new PgSchema();
        using var c = schema.Open();
        var p = schema.Provider;
        Seed(c);
        var (rows, total) = List(p, c, Order);
        Assert.Equal(2, total);
        Assert.Equal([101L, 103L], Ids(rows)); // 102 is cancelled
    }

    [PostgresFact]
    public void No_soft_delete_lists_every_row()
    {
        using var schema = new PgSchema();
        using var c = schema.Open();
        var p = schema.Provider;
        Seed(c);
        var (rows, total) = List(p, c, Category);
        Assert.Equal(3, total);
        Assert.Equal([10L, 11L, 12L], Ids(rows));
    }

    [PostgresFact]
    public void Mixed_case_names_are_kept()
    {
        using var schema = new PgSchema();
        using var c = schema.Open();
        var p = schema.Provider;
        Seed(c);
        var (rows, total) = List(p, c, Customer, new ListRequest(Sort: "companyName"));
        Assert.Equal(2, total);
        Assert.Equal(["Zeta Ltd", "acme"], rows.Select(r => r["c1"])); // binary order on both dialects
        var lookup = QueryResolver.Lookup(Mapped, Customer, "ACM", null).Query!;
        Assert.Equal([2L], Run(c, p.QueryCompiler.Compile(lookup).Data).Select(r => Id(r["c0"])));
        var (orders, _) = List(p, c, Order, new ListRequest(Sort: "shipCity", Dir: "desc"));
        Assert.Equal(103L, Id(orders[0]["c0"])); // Bern after Berlin, descending
    }

    [PostgresFact]
    public void Join_to_a_mapped_target_uses_the_key_column()
    {
        using var schema = new PgSchema();
        using var c = schema.Open();
        var p = schema.Provider;
        Seed(c);
        var (rows, _) = List(p, c, Order, new ListRequest(Sort: "customer"));
        Assert.Equal([101L, 103L], Ids(rows));
        Assert.Equal(1, Id(rows[0]["c1"]));
        Assert.Equal("Zeta Ltd", rows[0]["c2"]);
        var named = QueryResolver.NamedQuery(Mapped, Mapped.FindQuery("sales", "OrdersByCustomer")!, new ListRequest(), p.Values).Query!;
        var result = Run(c, p.QueryCompiler.Compile(named).Data);
        Assert.Equal([101L, 103L], Ids(result));
        Assert.Equal(["Zeta Ltd", "acme"], result.Select(r => r["c1"]));
    }

    [PostgresFact]
    public void Product_sales_view_is_read_only_and_readable()
    {
        using var schema = new PgSchema();
        using var c = schema.Open();
        var p = schema.Provider;
        Seed(c);
        var (rows, total) = List(p, c, ProductSales);
        Assert.Equal(3, total);
        Assert.Equal([1L, 2L, 3L], Ids(rows));
        Assert.Equal(3, Id(rows[0]["c2"]));
        Assert.False(ProductSales.Allows(StandardAction.Create));
        Assert.False(ProductSales.Allows(StandardAction.Update));
        Assert.True(ProductSales.Allows(StandardAction.Read));
    }

    [PostgresFact]
    public void Flagged_mapped_product_is_not_listed_fetched_or_looked_up()
    {
        using var schema = new PgSchema();
        using var c = schema.Open();
        var p = schema.Provider;
        Seed(c);
        Assert.Null(Run(c, p.QueryCompiler.Compile(QueryResolver.ById(Mapped, Product, 2)).Data).FirstOrDefault());
        Assert.NotNull(Run(c, p.QueryCompiler.Compile(QueryResolver.ById(Mapped, Product, 3)).Data).FirstOrDefault());
        var lookup = QueryResolver.Lookup(Mapped, Product, "a", null).Query!;
        Assert.Equal([1L, 3L], Run(c, p.QueryCompiler.Compile(lookup).Data).Select(r => Id(r["c0"])).Order()); // Alpha, Gamma; Beta is flagged
        Assert.Equal(0, Id(Run(c, p.QueryCompiler.Compile(QueryResolver.Exists(Product, 2)).Count).Single()["count"]));
        Assert.Equal(1, Id(Run(c, p.QueryCompiler.Compile(QueryResolver.Exists(Product, 3)).Count).Single()["count"]));
    }

    [PostgresFact]
    public void Scenario_record_lookup_reads_a_mapped_entity()
    {
        using var schema = new PgSchema();
        using var c = schema.Open();
        var p = schema.Provider;
        Seed(c);
        var resolver = new ScenarioRecordResolver(p, Mapped);
        var products = resolver.Rows(Product, c);
        Assert.Equal([1L, 3L], products.Select(r => Id(r["id"])));
        Assert.Equal(["Alpha", "Gamma"], products.Select(r => r["name"]));
        var orders = resolver.Rows(Order, c);
        Assert.Equal([101L, 103L], orders.Select(r => Id(r["id"])));
        Assert.Equal("Berlin", orders[0]["shipCity"]);
        Assert.Equal(3, resolver.Rows(Category, c).Count);
    }
}
