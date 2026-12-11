using System.Text;
using Karu.Data.PostgreSql;
using Karu.Tests;

namespace Karu.Data.PostgreSql.Tests;

/// <summary>add-composite-keys group 4 on PostgreSQL: the shared <see cref="CompositeKeyAggregateScenarios"/>, each in its own schema.</summary>
public sealed class CompositeKeyAggregateTests
{
    static void Run(Action<CompositeKeyAggregateScenarios> scenario, bool audit = false)
    {
        using var schema = new PgSchema();
        scenario(new CompositeKeyAggregateScenarios(new(schema.Provider, schema.Open, true), audit));
    }

    [PostgresFact] public void A_composite_child_is_created_with_the_root_and_read_back() => Run(s => s.A_composite_child_is_created_with_the_root_and_read_back());
    [PostgresFact] public void An_update_keeps_changes_adds_and_soft_deletes_lines_by_their_full_key() => Run(s => s.An_update_keeps_changes_adds_and_soft_deletes_lines_by_their_full_key());
    [PostgresFact] public void Changing_the_product_of_a_line_replaces_the_line() => Run(s => s.Changing_the_product_of_a_line_replaces_the_line());
    [PostgresFact] public void Composite_child_items_with_errors_are_refused_with_their_paths() => Run(s => s.Composite_child_items_with_errors_are_refused_with_their_paths());
    [PostgresFact] public void Deleting_the_root_cascades_to_its_composite_children() => Run(s => s.Deleting_the_root_cascades_to_its_composite_children());
    [PostgresFact] public void Collection_commands_keyed_by_a_field_run_on_a_composite_child() => Run(s => s.Collection_commands_keyed_by_a_field_run_on_a_composite_child());
    [PostgresFact] public void Audit_entries_of_composite_children_hold_the_composite_key_text() => Run(s => s.Audit_entries_of_composite_children_hold_the_composite_key_text(), audit: true);
}
