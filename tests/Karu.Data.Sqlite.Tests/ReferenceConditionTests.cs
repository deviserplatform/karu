namespace Karu.Data.Sqlite.Tests;

/// <summary>add-reference-snapshot D6 and D7 on SQLite; the scenarios are shared with the PostgreSQL project.</summary>
public sealed class ReferenceConditionTests : IDisposable
{
    readonly TestSupport.TempDb db = new();
    Karu.Tests.ReferenceConditionScenarios Scenarios() => new(new(db.Provider, db.Open));
    public void Dispose() => db.Dispose();

    [Fact] public void Add_a_discontinued_product() => Scenarios().Add_a_discontinued_product();
    [Fact] public void Product_discontinued_after_it_was_added() => Scenarios().Product_discontinued_after_it_was_added();
    [Fact] public void Nested_create_by_a_handler() => Scenarios().Nested_create_by_a_handler();
    [Fact] public void Nested_create_of_active_products() => Scenarios().Nested_create_of_active_products();
    [Fact] public void A_root_reference_is_checked_when_set_or_changed() => Scenarios().A_root_reference_is_checked_when_set_or_changed();
    [Fact] public void Liveness_comes_before_the_condition() => Scenarios().Liveness_comes_before_the_condition();
    [Fact] public void A_submitted_collection_checks_new_and_relinked_items() => Scenarios().A_submitted_collection_checks_new_and_relinked_items();
    [Fact] public void A_handler_change_of_a_reference() => Scenarios().A_handler_change_of_a_reference();
    [Fact] public void A_handler_replaced_collection() => Scenarios().A_handler_replaced_collection();
}
