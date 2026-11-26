namespace Karu.Data.Sqlite.Tests;

/// <summary>add-reference-snapshot D3 and D4 on SQLite; the scenarios are shared with the PostgreSQL project.</summary>
public sealed class ReferenceSnapshotTests : IDisposable
{
    readonly TestSupport.TempDb db = new();
    Karu.Tests.ReferenceSnapshotScenarios Scenarios() => new(new(db.Provider, db.Open));
    public void Dispose() => db.Dispose();

    [Fact] public void New_order_line() => Scenarios().New_order_line();
    [Fact] public void Later_price_change() => Scenarios().Later_price_change();
    [Fact] public void A_move_to_another_product_copies_again() => Scenarios().A_move_to_another_product_copies_again();
    [Fact] public void Reference_changed() => Scenarios().Reference_changed();
    [Fact] public void A_submitted_collection_copies_new_and_relinked_lines() => Scenarios().A_submitted_collection_copies_new_and_relinked_lines();
    [Fact] public void Client_sends_a_snapshot() => Scenarios().Client_sends_a_snapshot();
    [Fact] public void Replacement_keeps_old_prices() => Scenarios().Replacement_keeps_old_prices();
    [Fact] public void Handler_changes_a_snapshot() => Scenarios().Handler_changes_a_snapshot();
    [Fact] public void A_handler_may_send_the_stored_values_back() => Scenarios().A_handler_may_send_the_stored_values_back();
    [Fact] public void A_handler_change_of_a_reference_copies_again() => Scenarios().A_handler_change_of_a_reference_copies_again();

    /// <summary>The golden SQL of a line's snapshot read: one statement, the path's join, live and id IN first.</summary>
    const string SnapshotSql = "SELECT \"t0\".\"id\" AS \"c0\", \"t0\".\"sku\" AS \"c1\", \"t0\".\"price\" AS \"c2\", \"j_category\".\"tax_class\" AS \"c3\" FROM \"shop_product\" AS \"t0\" \n" +
        "LEFT JOIN \"shop_category\" AS \"j_category\" ON \"t0\".\"category_id\" = \"j_category\".\"id\" WHERE \"t0\".\"deleted_at\" IS NULL AND \"t0\".\"id\" IN (@p0, @p1) ORDER BY \"t0\".\"id\"\n" +
        "-- p0=4, p1=5";

    [Fact]
    public void Snapshot_read_sql() => Assert.Equal(SnapshotSql, Scenarios().Snapshot_read_sql());
}
