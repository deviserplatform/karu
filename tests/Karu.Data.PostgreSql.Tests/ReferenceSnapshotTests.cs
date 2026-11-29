using Karu.Tests;

namespace Karu.Data.PostgreSql.Tests;

/// <summary>add-reference-snapshot D3 and D4 on PostgreSQL: the shared <see cref="ReferenceSnapshotScenarios"/>, each in its own schema.</summary>
public class ReferenceSnapshotTests
{
    static void Run(Action<ReferenceSnapshotScenarios> scenario)
    {
        using var schema = new PgSchema();
        scenario(new(new(schema.Provider, schema.Open)));
    }

    [PostgresFact] public void New_order_line() => Run(s => s.New_order_line());
    [PostgresFact] public void Later_price_change() => Run(s => s.Later_price_change());
    [PostgresFact] public void A_move_to_another_product_copies_again() => Run(s => s.A_move_to_another_product_copies_again());
    [PostgresFact] public void Reference_changed() => Run(s => s.Reference_changed());
    [PostgresFact] public void A_submitted_collection_copies_new_and_relinked_lines() => Run(s => s.A_submitted_collection_copies_new_and_relinked_lines());
    [PostgresFact] public void Client_sends_a_snapshot() => Run(s => s.Client_sends_a_snapshot());
    [PostgresFact] public void Replacement_keeps_old_prices() => Run(s => s.Replacement_keeps_old_prices());
    [PostgresFact] public void Handler_changes_a_snapshot() => Run(s => s.Handler_changes_a_snapshot());
    [PostgresFact] public void A_handler_may_send_the_stored_values_back() => Run(s => s.A_handler_may_send_the_stored_values_back());
    [PostgresFact] public void A_handler_change_of_a_reference_copies_again() => Run(s => s.A_handler_change_of_a_reference_copies_again());

    /// <summary>The golden SQL of a line's snapshot read: one statement, the path's join, live and id IN first.</summary>
    const string SnapshotSql = "SELECT \"t0\".\"id\" AS \"c0\", \"t0\".\"sku\" AS \"c1\", \"t0\".\"price\" AS \"c2\", \"j_category\".\"tax_class\" AS \"c3\" FROM \"shop_product\" AS \"t0\" \n" +
        "LEFT JOIN \"shop_category\" AS \"j_category\" ON \"t0\".\"category_id\" = \"j_category\".\"id\" WHERE \"t0\".\"deleted_at\" IS NULL AND \"t0\".\"id\" IN (@p0, @p1) ORDER BY \"t0\".\"id\"\n" +
        "-- p0=4, p1=5";

    [PostgresFact]
    public void Snapshot_read_sql() => Run(s => Assert.Equal(SnapshotSql, s.Snapshot_read_sql()));
}
