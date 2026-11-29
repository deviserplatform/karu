using Karu.Tests;

namespace Karu.Data.PostgreSql.Tests;

/// <summary>add-collection-commands D5–D7 on PostgreSQL: the shared <see cref="CollectionCommandScenarios"/>, each in its own schema.</summary>
public class CollectionCommandTests
{
    static void Run(Action<CollectionCommandScenarios> scenario)
    {
        using var schema = new PgSchema();
        scenario(new(new(schema.Provider, schema.Open)));
    }

    [PostgresFact] public void Add_a_new_product() => Run(s => s.Add_a_new_product());
    [PostgresFact] public void Add_a_product_that_is_there() => Run(s => s.Add_a_product_that_is_there());
    [PostgresFact] public void Add_without_merge_refuses_a_key_that_is_there() => Run(s => s.Add_without_merge_refuses_a_key_that_is_there());
    [PostgresFact] public void A_sum_over_the_maximum() => Run(s => s.A_sum_over_the_maximum());
    [PostgresFact] public void Change_a_quantity() => Run(s => s.Change_a_quantity());
    [PostgresFact] public void Swap_to_a_product_that_is_there() => Run(s => s.Swap_to_a_product_that_is_there());
    [PostgresFact] public void Swap_to_a_new_product_adds_a_new_line() => Run(s => s.Swap_to_a_new_product_adds_a_new_line());
    [PostgresFact] public void Swap_without_merge_refuses_a_key_that_is_there() => Run(s => s.Swap_without_merge_refuses_a_key_that_is_there());
    [PostgresFact] public void A_product_that_is_not_in_the_cart() => Run(s => s.A_product_that_is_not_in_the_cart());
    [PostgresFact] public void Remove_a_line() => Run(s => s.Remove_a_line());
    [PostgresFact] public void Add_writes_the_audit_and_fires_the_events() => Run(s => s.Add_writes_the_audit_and_fires_the_events());
    [PostgresFact] public void Lines_of_a_checked_out_cart() => Run(s => s.Lines_of_a_checked_out_cart());
    [PostgresFact] public void A_child_rule_refuses_the_item() => Run(s => s.A_child_rule_refuses_the_item());
    [PostgresFact] public void An_untouched_item_error_keeps_its_path() => Run(s => s.An_untouched_item_error_keeps_its_path());
    [PostgresFact] public void Handlers_see_the_proposed_collection() => Run(s => s.Handlers_see_the_proposed_collection());
    [PostgresFact] public void Without_a_replacement_the_action_is_written() => Run(s => s.Without_a_replacement_the_action_is_written());
    [PostgresFact] public void A_handler_that_leaves_a_required_field_unset_fails() => Run(s => s.A_handler_that_leaves_a_required_field_unset_fails());
    [PostgresFact] public void A_collection_command_handler_reads_the_proposed_lines() => Run(s => s.A_collection_command_handler_reads_the_proposed_lines());
}
