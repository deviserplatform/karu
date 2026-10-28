using Karu.DataAccess;

namespace Karu.DataAccess.Tests;

/// <summary>Behaviour the condition grammar (ADR-0002) must pin down, because SQL and the browser differ.</summary>
public class SemanticsTests
{
    private static readonly QueryDefinition Def = new("Sem", "Order", ["id", "number", "note", "total"],
        UserFilters: ["note", "number", "customer.name"]);

    private static long[] Run(params Compare[] filters)
    {
        using var conn = Db.Open();
        return Db.Ids(Db.Engine().Execute(conn, new QueryRequest(Def, Db.User(), UserFilters: filters)));
    }

    [Fact]
    public void Ne_and_not_exclude_nulls_in_sql_three_valued_logic()
    {
        // Notes: 2 'rush', 5 'gift wrap', 6 'test order'; all others NULL.
        // In JavaScript, null !== 'rush' is true, so a browser evaluation would return 7 rows here.
        Assert.Equal([5L, 6L], Run(new Compare("note", "ne", "rush")));
        Assert.Equal([5L, 6L], Run(new Compare("note", "isNull", "false"), new Compare("note", "ne", "rush")));
    }

    [Fact]
    public void Like_is_case_insensitive_for_ascii_only()
    {
        Assert.Equal([1L, 4L, 6L], Run(new Compare("customer.name", "contains", "acme")));
        Assert.Empty(Run(new Compare("customer.name", "startsWith", "ålesund")));     // 'Å' vs 'å': no match
        Assert.Equal([3L], Run(new Compare("customer.name", "startsWith", "Ålesund")));
    }

    [Fact]
    public void User_sort_and_descending_order_are_applied_with_id_tiebreak()
    {
        using var conn = Db.Open();
        var r = Db.Engine().Execute(conn, new QueryRequest(Def, Db.User(), Sort: [new SortSpec("total", Descending: true)], PageSize: 3));
        Assert.Equal([3L, 6L, 7L], Db.Ids(r));
        Assert.EndsWith("ORDER BY \"t0\".\"total\" DESC, \"t0\".\"id\" LIMIT @p0", r.Compiled!.Data.Sql);
    }
}
