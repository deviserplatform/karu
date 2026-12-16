namespace Karu.Tests;

/// <summary>add-reference-snapshot D6 and D7 on each provider; the scenarios are shared by every provider project.</summary>
public sealed class ReferenceConditionTests : IDisposable
{
    readonly TestDb db = new();
    ReferenceConditionScenarios Scenarios() => new(new(db.Provider, db.Open));
    public void Dispose() => db.Dispose();

    [DbFact] public void Add_a_discontinued_product() => Scenarios().Add_a_discontinued_product();
    [DbFact] public void Product_discontinued_after_it_was_added() => Scenarios().Product_discontinued_after_it_was_added();
    [DbFact] public void Nested_create_by_a_handler() => Scenarios().Nested_create_by_a_handler();
    [DbFact] public void Nested_create_of_active_products() => Scenarios().Nested_create_of_active_products();
    [DbFact] public void A_root_reference_is_checked_when_set_or_changed() => Scenarios().A_root_reference_is_checked_when_set_or_changed();
    [DbFact] public void Liveness_comes_before_the_condition() => Scenarios().Liveness_comes_before_the_condition();
    [DbFact] public void A_submitted_collection_checks_new_and_relinked_items() => Scenarios().A_submitted_collection_checks_new_and_relinked_items();
    [DbFact] public void A_handler_change_of_a_reference() => Scenarios().A_handler_change_of_a_reference();
    [DbFact] public void A_handler_replaced_collection() => Scenarios().A_handler_replaced_collection();
}
