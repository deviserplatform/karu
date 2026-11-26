using Karu.Tests;

namespace Karu.Data.PostgreSql.Tests;

/// <summary>add-collection-commands D2 on PostgreSQL: the shared <see cref="CollectionKeyScenarios"/>, each in its own schema.</summary>
public class CollectionKeyTests
{
    static void Run(Action<CollectionKeyScenarios> scenario)
    {
        using var schema = new PgSchema();
        scenario(new(new(schema.Provider, schema.Open)));
    }

    [PostgresFact] public void A_create_with_a_duplicate_key_is_refused() => Run(s => s.A_create_with_a_duplicate_key_is_refused());
    [PostgresFact] public void An_update_with_a_duplicate_key_is_refused() => Run(s => s.An_update_with_a_duplicate_key_is_refused());
    [PostgresFact] public void A_key_may_move_to_a_new_item() => Run(s => s.A_key_may_move_to_a_new_item());
    [PostgresFact] public void A_handler_duplicate_is_an_extension_failure() => Run(s => s.A_handler_duplicate_is_an_extension_failure());
    [PostgresFact] public void A_collection_without_a_key_accepts_duplicates() => Run(s => s.A_collection_without_a_key_accepts_duplicates());
}
