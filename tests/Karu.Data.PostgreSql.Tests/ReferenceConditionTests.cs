using Karu.Tests;

namespace Karu.Data.PostgreSql.Tests;

/// <summary>add-reference-snapshot D6 and D7 on PostgreSQL: the shared <see cref="ReferenceConditionScenarios"/>, each in its own schema.</summary>
public class ReferenceConditionTests
{
    static void Run(Action<ReferenceConditionScenarios> scenario)
    {
        using var schema = new PgSchema();
        scenario(new(new(schema.Provider, schema.Open)));
    }

    [PostgresFact] public void Add_a_discontinued_product() => Run(s => s.Add_a_discontinued_product());
    [PostgresFact] public void Product_discontinued_after_it_was_added() => Run(s => s.Product_discontinued_after_it_was_added());
    [PostgresFact] public void Nested_create_by_a_handler() => Run(s => s.Nested_create_by_a_handler());
    [PostgresFact] public void Nested_create_of_active_products() => Run(s => s.Nested_create_of_active_products());
    [PostgresFact] public void A_root_reference_is_checked_when_set_or_changed() => Run(s => s.A_root_reference_is_checked_when_set_or_changed());
    [PostgresFact] public void Liveness_comes_before_the_condition() => Run(s => s.Liveness_comes_before_the_condition());
    [PostgresFact] public void A_submitted_collection_checks_new_and_relinked_items() => Run(s => s.A_submitted_collection_checks_new_and_relinked_items());
    [PostgresFact] public void A_handler_change_of_a_reference() => Run(s => s.A_handler_change_of_a_reference());
    [PostgresFact] public void A_handler_replaced_collection() => Run(s => s.A_handler_replaced_collection());
}
