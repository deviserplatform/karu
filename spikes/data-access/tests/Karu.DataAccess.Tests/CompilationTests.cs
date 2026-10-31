using Karu.DataAccess;
using Xunit.Abstractions;

namespace Karu.DataAccess.Tests;

/// <summary>Q2: one definition -> correct, parameterised SQLite SQL, covering the whole feature list.</summary>
public class CompilationTests(ITestOutputHelper output)
{
    [Fact]
    public void OpenOrders_shorthand_from_design_plan_compiles_and_runs()
    {
        using var conn = Db.Open();
        var r = Db.Engine().Execute(conn, new QueryRequest(Db.Q("OpenOrders"), Db.User(), IncludeTotal: true));
        Db.Dump(output, "OpenOrders (design-plan shorthand)", r.Compiled!);

        Assert.Equal(["SO-0001", "SO-0002", "SO-0005", "SO-TEST-6"], Db.Numbers(r));
        Assert.Equal(4, r.Total);
        Assert.Equal("Acme GmbH", r.Rows[0]["customer.name"]);           // reference field via join
        Assert.Contains("LEFT JOIN \"customers\" AS \"j_customer\"", r.Compiled!.Data.Sql);
    }

    [Fact]
    public void OrderReview_nested_all_any_not_with_param_user_filter_sort_paging_and_total()
    {
        using var conn = Db.Open();
        var def = Db.Q("OrderReview");
        var engine = Db.Engine();
        var pars = new Dictionary<string, object?> { ["minTotal"] = "100" };

        var all = engine.Execute(conn, new QueryRequest(def, Db.User(), pars, IncludeTotal: true));
        Assert.Equal([3L, 1L, 5L, 8L], Db.Ids(all));    // total desc; 6 excluded by not-contains TEST
        Assert.Equal(4, all.Total);

        // Page 2 of size 2, plus a user filter from the allow-list.
        var paged = engine.Execute(conn, new QueryRequest(def, Db.User(), pars,
            UserFilters: [new Compare("priority", "le", "2")],
            Page: 2, PageSize: 2, IncludeTotal: true));
        Db.Dump(output, "OrderReview (all/any/not + param + user filter + page 2 of 2 + count)", paged.Compiled!);

        // priority <= 2 leaves 3 (1200), 1 (150), 5 (99.99); page 2 = [5]
        Assert.Equal([5L], Db.Ids(paged));
        Assert.Equal(3, paged.Total);
        var sql = paged.Compiled!.Data.Sql;
        Assert.Contains("NOT (", sql);
        Assert.Contains(" OR ", sql);
        Assert.Contains("LIMIT @p", sql);
        Assert.Contains("OFFSET @p", sql);
        Assert.DoesNotContain("ORDER BY", paged.Compiled.Count.Sql);
        Assert.DoesNotContain("LIMIT", paged.Compiled.Count.Sql);
    }

    [Fact]
    public void Two_level_reference_path_produces_chained_joins()
    {
        using var conn = Db.Open();
        var r = Db.Engine().Execute(conn, new QueryRequest(Db.Q("LinesWithCustomer"), Db.User(),
            UserFilters: [new Compare("order.customer.name", "eq", "Ålesund AS"), new Compare("product.active", "eq", "true")],
            IncludeTotal: true));
        Db.Dump(output, "LinesWithCustomer (OrderLine -> Order -> Customer, user filters)", r.Compiled!);

        Assert.Equal([4L, 5L], Db.Ids(r));
        Assert.Contains("\"j_order\".\"customer_id\"", r.Compiled!.Data.Sql);
        Assert.Contains("\"j_order_customer\"", r.Compiled.Data.Sql);
        Assert.Equal("SO-0003", r.Rows[0]["order.number"]);
        Assert.Equal(2, r.Total);
    }

    public static TheoryData<string, string, object?, long[]> OperatorCases => new()
    {
        { "status", "eq", "Draft", [4] },
        { "status", "ne", "Submitted", [3, 4, 7, 8] },
        { "total", "lt", "45.10", [4] },
        { "total", "le", "45.10", [4, 8] },
        { "total", "gt", "500", [3] },
        { "total", "ge", "500", [3, 6] },
        { "priority", "in", new List<object?> { "3" }, [4, 8] },
        { "number", "contains", "TEST", [6] },
        { "number", "startsWith", "SO-000", [1, 2, 3, 4, 5, 7] },
        { "note", "isNull", "false", [2, 5, 6] },
        { "deliveryDate", "isNull", "true", [3, 4, 6, 7, 8] },
        { "orderedAt", "ge", "2026-10-05T16:45:00.250Z", [5, 6, 7, 8] },
        { "orderedAt", "gt", "2026-10-05 16:45:00.250Z", [6, 7, 8] },
        { "deliveryDate", "lt", "2026-10-06", [1] },
        { "customer", "eq", "4", [5, 8] },
        { "customer.vip", "eq", "true", [1, 4, 5, 6, 8] },
        { "number", "contains", "50%_", [8] },
        { "number", "contains", "%", [8] },      // escaped: literal percent, not "match everything"
        { "number", "contains", "_", [8] },
    };

    [Theory]
    [MemberData(nameof(OperatorCases))]
    public void Every_operator_in_the_fixed_set_filters_correctly(string field, string op, object? value, long[] expected)
    {
        using var conn = Db.Open();
        var def = new QueryDefinition("OpTest", "Order", ["id", "number"],
            UserFilters: ["status", "total", "priority", "number", "note", "deliveryDate", "orderedAt", "customer", "customer.vip"]);
        var r = Db.Engine().Execute(conn, new QueryRequest(def, Db.User(), UserFilters: [new Compare(field, op, value)]));
        Assert.Equal(expected, Db.Ids(r).Order().ToArray());
    }
}
