using Karu.Tests;

namespace Karu.Data.Sqlite.Tests;

/// <summary>add-record-keys 12.1 and 12.2 on SQLite: the shared <see cref="RecordKeyAggregateScenarios"/> over tables created in the test.</summary>
public sealed class RecordKeyAggregateTests : IDisposable
{
    readonly TestSupport.TempDb db = new();
    RecordKeyAggregateScenarios Scenarios(bool audit = false) => new(new(db.Provider, db.Open), audit);
    public void Dispose() => db.Dispose();

    [Fact] public void A_uuid_root_with_int_children_is_created_updated_and_deleted() => Scenarios().A_uuid_root_with_int_children_is_created_updated_and_deleted();
    [Fact] public void Deleting_a_uuid_root_cascades_to_its_children() => Scenarios().Deleting_a_uuid_root_cascades_to_its_children();
    [Fact] public void Item_ids_of_the_wrong_kind_on_int_children_are_type_errors() => Scenarios().Item_ids_of_the_wrong_kind_on_int_children_are_type_errors();
    [Fact] public void An_int_root_with_uuid_children_is_created_updated_and_deleted() => Scenarios().An_int_root_with_uuid_children_is_created_updated_and_deleted();
    [Fact] public void Item_ids_of_the_wrong_kind_on_uuid_children_are_type_errors() => Scenarios().Item_ids_of_the_wrong_kind_on_uuid_children_are_type_errors();
    [Fact] public void A_create_refuses_an_item_id() => Scenarios().A_create_refuses_an_item_id();
    [Fact] public void A_read_only_collection_refuses_a_change_on_uuid_roots_and_uuid_children() => Scenarios().A_read_only_collection_refuses_a_change_on_uuid_roots_and_uuid_children();
    [Fact] public void Collection_actions_run_on_a_string_keyed_root() => Scenarios().Collection_actions_run_on_a_string_keyed_root();
    [Fact] public void Collection_action_refusals_on_a_string_keyed_root() => Scenarios().Collection_action_refusals_on_a_string_keyed_root();
    [Fact] public void A_string_root_whose_key_looks_like_a_uuid_runs_collection_actions() => Scenarios().A_string_root_whose_key_looks_like_a_uuid_runs_collection_actions();
    [Fact] public void A_string_root_updates_and_deletes_with_children() => Scenarios().A_string_root_updates_and_deletes_with_children();
    [Fact] public void Audit_entries_of_the_root_and_the_children_hold_the_canonical_keys() => Scenarios(audit: true).Audit_entries_of_the_root_and_the_children_hold_the_canonical_keys();
    [Fact] public void Audit_entries_of_a_string_keyed_root_hold_its_key() => Scenarios(audit: true).Audit_entries_of_a_string_keyed_root_hold_its_key();
}
