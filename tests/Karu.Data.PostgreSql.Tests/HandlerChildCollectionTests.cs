using Karu.Tests;

namespace Karu.Data.PostgreSql.Tests;

/// <summary>add-handler-child-collections on PostgreSQL: the shared <see cref="HandlerChildScenarios"/>, each in its own schema.</summary>
public class HandlerChildCollectionTests
{
    static void Run(Action<HandlerChildScenarios> scenario)
    {
        using var schema = new PgSchema();
        scenario(new(new(schema.Provider, schema.Open)));
    }

    [PostgresFact] public void A_command_reads_and_replaces_the_stored_children() => Run(s => s.A_command_reads_and_replaces_the_stored_children());
    [PostgresFact] public void A_handler_change_bypasses_the_collection_readonlyWhen() => Run(s => s.A_handler_change_bypasses_the_collection_readonlyWhen());
    [PostgresFact] public void A_child_rule_failure_rolls_back() => Run(s => s.A_child_rule_failure_rolls_back());
    [PostgresFact] public void An_invalid_item_fails_the_handler() => Run(s => s.An_invalid_item_fails_the_handler());
    [PostgresFact] public void Handler_data_creates_and_reads_roots_with_children() => Run(s => s.Handler_data_creates_and_reads_roots_with_children());
    [PostgresFact] public void A_nested_create_with_a_failing_child_rolls_back() => Run(s => s.A_nested_create_with_a_failing_child_rolls_back());
    [PostgresFact] public void Create_and_update_handlers_see_and_rewrite_the_submitted_children() => Run(s => s.Create_and_update_handlers_see_and_rewrite_the_submitted_children());
}
