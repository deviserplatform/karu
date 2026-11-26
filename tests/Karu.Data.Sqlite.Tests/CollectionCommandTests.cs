namespace Karu.Data.Sqlite.Tests;

/// <summary>add-collection-commands D5–D7 on SQLite; the scenarios are shared with the PostgreSQL project.</summary>
public sealed class CollectionCommandTests : IDisposable
{
    readonly TestSupport.TempDb db = new();
    Karu.Tests.CollectionCommandScenarios Scenarios() => new(new(db.Provider, db.Open));
    public void Dispose() => db.Dispose();

    [Fact] public void Add_a_new_product() => Scenarios().Add_a_new_product();
    [Fact] public void Add_a_product_that_is_there() => Scenarios().Add_a_product_that_is_there();
    [Fact] public void Add_without_merge_refuses_a_key_that_is_there() => Scenarios().Add_without_merge_refuses_a_key_that_is_there();
    [Fact] public void A_sum_over_the_maximum() => Scenarios().A_sum_over_the_maximum();
    [Fact] public void Change_a_quantity() => Scenarios().Change_a_quantity();
    [Fact] public void Swap_to_a_product_that_is_there() => Scenarios().Swap_to_a_product_that_is_there();
    [Fact] public void Swap_to_a_new_product_adds_a_new_line() => Scenarios().Swap_to_a_new_product_adds_a_new_line();
    [Fact] public void Swap_without_merge_refuses_a_key_that_is_there() => Scenarios().Swap_without_merge_refuses_a_key_that_is_there();
    [Fact] public void A_product_that_is_not_in_the_cart() => Scenarios().A_product_that_is_not_in_the_cart();
    [Fact] public void Remove_a_line() => Scenarios().Remove_a_line();
    [Fact] public void Add_writes_the_audit_and_fires_the_events() => Scenarios().Add_writes_the_audit_and_fires_the_events();
    [Fact] public void Lines_of_a_checked_out_cart() => Scenarios().Lines_of_a_checked_out_cart();
    [Fact] public void A_child_rule_refuses_the_item() => Scenarios().A_child_rule_refuses_the_item();
    [Fact] public void An_untouched_item_error_keeps_its_path() => Scenarios().An_untouched_item_error_keeps_its_path();
    [Fact] public void Handlers_see_the_proposed_collection() => Scenarios().Handlers_see_the_proposed_collection();
    [Fact] public void Without_a_replacement_the_action_is_written() => Scenarios().Without_a_replacement_the_action_is_written();
    [Fact] public void A_handler_that_leaves_a_required_field_unset_fails() => Scenarios().A_handler_that_leaves_a_required_field_unset_fails();
    [Fact] public void A_collection_command_handler_reads_the_proposed_lines() => Scenarios().A_collection_command_handler_reads_the_proposed_lines();
}
