using Karu.Tests;

namespace Karu.Data.PostgreSql.Tests;

/// <summary>add-record-keys 12.1 and 12.2 on PostgreSQL: the shared <see cref="RecordKeyAggregateScenarios"/>, each in its own schema.</summary>
public class RecordKeyAggregateTests
{
    static void Run(Action<RecordKeyAggregateScenarios> scenario, bool audit = false)
    {
        using var schema = new PgSchema();
        scenario(new RecordKeyAggregateScenarios(new(schema.Provider, schema.Open), audit));
    }

    [PostgresFact] public void A_uuid_root_with_int_children_is_created_updated_and_deleted() => Run(s => s.A_uuid_root_with_int_children_is_created_updated_and_deleted());
    [PostgresFact] public void Deleting_a_uuid_root_cascades_to_its_children() => Run(s => s.Deleting_a_uuid_root_cascades_to_its_children());
    [PostgresFact] public void Item_ids_of_the_wrong_kind_on_int_children_are_type_errors() => Run(s => s.Item_ids_of_the_wrong_kind_on_int_children_are_type_errors());
    [PostgresFact] public void An_int_root_with_uuid_children_is_created_updated_and_deleted() => Run(s => s.An_int_root_with_uuid_children_is_created_updated_and_deleted());
    [PostgresFact] public void Item_ids_of_the_wrong_kind_on_uuid_children_are_type_errors() => Run(s => s.Item_ids_of_the_wrong_kind_on_uuid_children_are_type_errors());
    [PostgresFact] public void A_create_refuses_an_item_id() => Run(s => s.A_create_refuses_an_item_id());
    [PostgresFact] public void A_read_only_collection_refuses_a_change_on_uuid_roots_and_uuid_children() => Run(s => s.A_read_only_collection_refuses_a_change_on_uuid_roots_and_uuid_children());
    [PostgresFact] public void Collection_actions_run_on_a_string_keyed_root() => Run(s => s.Collection_actions_run_on_a_string_keyed_root());
    [PostgresFact] public void Collection_action_refusals_on_a_string_keyed_root() => Run(s => s.Collection_action_refusals_on_a_string_keyed_root());
    [PostgresFact] public void A_string_root_whose_key_looks_like_a_uuid_runs_collection_actions() => Run(s => s.A_string_root_whose_key_looks_like_a_uuid_runs_collection_actions());
    [PostgresFact] public void A_string_root_updates_and_deletes_with_children() => Run(s => s.A_string_root_updates_and_deletes_with_children());
    [PostgresFact] public void Audit_entries_of_the_root_and_the_children_hold_the_canonical_keys() => Run(s => s.Audit_entries_of_the_root_and_the_children_hold_the_canonical_keys(), audit: true);
    [PostgresFact] public void Audit_entries_of_a_string_keyed_root_hold_its_key() => Run(s => s.Audit_entries_of_a_string_keyed_root_hold_its_key(), audit: true);
}
