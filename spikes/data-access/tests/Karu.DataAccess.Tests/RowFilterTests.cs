using Karu.DataAccess;
using Xunit.Abstractions;

namespace Karu.DataAccess.Tests;

/// <summary>Q7: a row-level filter hook applies to every query without the definition knowing.</summary>
public class RowFilterTests(ITestOutputHelper output)
{
    /// <summary>Example hook: non-managers only see orders of customers in their own region.</summary>
    private static Condition? RegionFilter(EntityDef entity, RequestContext ctx)
    {
        if (ctx.Roles.Contains("Manager")) return null;
        var region = ctx.Claims.GetValueOrDefault("region") ?? "<none>";
        return entity.Name switch
        {
            "Order" => new Compare("customer.region", "eq", region),
            "OrderLine" => new Compare("order.customer.region", "eq", region),
            "Customer" => new Compare("region", "eq", region),
            _ => null,
        };
    }

    private static QueryEngine Engine()
    {
        var e = Db.Engine();
        e.AddRowFilter(RegionFilter);
        return e;
    }

    [Fact]
    public void Hook_restricts_rows_and_total_and_adds_the_join_it_needs()
    {
        using var conn = Db.Open();
        var def = Db.Q("OpenOrders") with { Fields = ["number", "status"] };   // definition has no join at all
        var r = Engine().Execute(conn, new QueryRequest(def, Db.User("bob", "US", "Sales"), IncludeTotal: true));
        Db.Dump(output, "OpenOrders with row-level filter hook (region = US)", r.Compiled!);

        Assert.Equal(["SO-0002", "SO-0005"], Db.Numbers(r));
        Assert.Equal(2, r.Total);
        Assert.Contains("\"j_customer\".\"region\"", r.Compiled!.Data.Sql);
        Assert.Contains("\"j_customer\".\"region\"", r.Compiled.Count.Sql);
        Assert.Contains("US", r.Compiled.Data.Parameters.Values);
    }

    [Fact]
    public void Hook_applies_to_every_query_shape_and_combines_with_user_filters()
    {
        using var conn = Db.Open();
        var eu = Db.User("eve", "EU", "Sales");
        var engine = Engine();

        var lines = engine.Execute(conn, new QueryRequest(Db.Q("LinesWithCustomer"), eu));
        Assert.Equal([1L, 2L, 4L, 5L], Db.Ids(lines));   // lines of orders 1 (Acme) and 3 (Ålesund)

        // A user filter cannot widen the hook: asking for a US customer yields nothing.
        var widened = engine.Execute(conn, new QueryRequest(Db.Q("OpenOrders"), eu,
            UserFilters: [new Compare("customer.name", "eq", "Beta Ltd")]));
        Assert.Empty(widened.Rows);

        // A user filter with an OR inside cannot escape either: the hook is AND-ed at the top level.
        var any = engine.Execute(conn, new QueryRequest(Db.Q("OpenOrders"), eu,
            UserFilters: [new Compare("status", "in", new List<object?> { "Submitted" })]));
        Assert.Equal(["SO-0001", "SO-TEST-6"], Db.Numbers(any));
    }

    [Fact]
    public void Hook_can_opt_out_and_is_not_bound_by_the_user_filter_allow_list()
    {
        using var conn = Db.Open();
        var r = Engine().Execute(conn, new QueryRequest(Db.Q("OpenOrders"), Db.User("mia", null, "Manager"), IncludeTotal: true));
        Assert.Equal(4, r.Total);
        Assert.DoesNotContain("region", r.Compiled!.Data.Sql);
        // customer.region is not in OpenOrders.userFilters, yet the trusted hook may use it (previous tests).
        Assert.DoesNotContain("customer.region", Db.Q("OpenOrders").UserFilters!);
    }

    [Fact]
    public void Hook_with_unknown_field_is_still_rejected()
    {
        var e = Db.Engine();
        e.AddRowFilter((_, _) => new Compare("tenantId", "eq", "1"));
        Assert.Throws<QueryValidationException>(() => e.Compile(new QueryRequest(Db.Q("OpenOrders"), Db.User())));
    }
}
