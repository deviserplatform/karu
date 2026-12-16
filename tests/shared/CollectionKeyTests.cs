namespace Karu.Tests;

/// <summary>add-collection-commands D2 on each provider; the scenarios are shared by every provider project.</summary>
public sealed class CollectionKeyTests : IDisposable
{
    readonly TestDb db = new();
    CollectionKeyScenarios Scenarios() => new(new(db.Provider, db.Open));
    public void Dispose() => db.Dispose();

    [DbFact] public void A_create_with_a_duplicate_key_is_refused() => Scenarios().A_create_with_a_duplicate_key_is_refused();
    [DbFact] public void An_update_with_a_duplicate_key_is_refused() => Scenarios().An_update_with_a_duplicate_key_is_refused();
    [DbFact] public void A_key_may_move_to_a_new_item() => Scenarios().A_key_may_move_to_a_new_item();
    [DbFact] public void A_handler_duplicate_is_an_extension_failure() => Scenarios().A_handler_duplicate_is_an_extension_failure();
    [DbFact] public void A_collection_without_a_key_accepts_duplicates() => Scenarios().A_collection_without_a_key_accepts_duplicates();
}
