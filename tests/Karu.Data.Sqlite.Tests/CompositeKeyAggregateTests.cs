using System.Text;
using Karu.Data.Sqlite;
using Karu.Tests;

namespace Karu.Data.Sqlite.Tests;

/// <summary>add-composite-keys group 4 on SQLite: the shared <see cref="CompositeKeyAggregateScenarios"/> over tables created in the test.</summary>
public sealed class CompositeKeyAggregateTests : IDisposable
{
    readonly TestSupport.TempDb db = new();
    CompositeKeyAggregateScenarios Scenarios(bool audit = false) => new(new(db.Provider, db.Open, false), audit);
    public void Dispose() => db.Dispose();

    [Fact] public void A_composite_child_is_created_with_the_root_and_read_back() => Scenarios().A_composite_child_is_created_with_the_root_and_read_back();
    [Fact] public void An_update_keeps_changes_adds_and_soft_deletes_lines_by_their_full_key() => Scenarios().An_update_keeps_changes_adds_and_soft_deletes_lines_by_their_full_key();
    [Fact] public void Changing_the_product_of_a_line_replaces_the_line() => Scenarios().Changing_the_product_of_a_line_replaces_the_line();
    [Fact] public void Composite_child_items_with_errors_are_refused_with_their_paths() => Scenarios().Composite_child_items_with_errors_are_refused_with_their_paths();
    [Fact] public void Deleting_the_root_cascades_to_its_composite_children() => Scenarios().Deleting_the_root_cascades_to_its_composite_children();
    [Fact] public void Collection_commands_keyed_by_a_field_run_on_a_composite_child() => Scenarios().Collection_commands_keyed_by_a_field_run_on_a_composite_child();
    [Fact] public void Audit_entries_of_composite_children_hold_the_composite_key_text() => Scenarios(audit: true).Audit_entries_of_composite_children_hold_the_composite_key_text();
}
