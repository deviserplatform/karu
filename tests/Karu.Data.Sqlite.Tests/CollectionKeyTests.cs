namespace Karu.Data.Sqlite.Tests;

/// <summary>add-collection-commands D2 on SQLite; the scenarios are shared with the PostgreSQL project.</summary>
public sealed class CollectionKeyTests : IDisposable
{
    readonly TestSupport.TempDb db = new();
    Karu.Tests.CollectionKeyScenarios Scenarios() => new(new(db.Provider, db.Open));
    public void Dispose() => db.Dispose();

    [Fact] public void A_create_with_a_duplicate_key_is_refused() => Scenarios().A_create_with_a_duplicate_key_is_refused();
    [Fact] public void An_update_with_a_duplicate_key_is_refused() => Scenarios().An_update_with_a_duplicate_key_is_refused();
    [Fact] public void A_key_may_move_to_a_new_item() => Scenarios().A_key_may_move_to_a_new_item();
    [Fact] public void A_handler_duplicate_is_an_extension_failure() => Scenarios().A_handler_duplicate_is_an_extension_failure();
    [Fact] public void A_collection_without_a_key_accepts_duplicates() => Scenarios().A_collection_without_a_key_accepts_duplicates();
}
