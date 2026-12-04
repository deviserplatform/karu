namespace Karu.Data.PostgreSql.Tests;

/// <summary>add-storage-mapping 10: the save pipeline of mapped entities on PostgreSQL (scenarios in MappedRecordScenariosG10).</summary>
public class MappedRecordTests
{
    private static void Run(Action<MappedRecordScenariosG10.Db> scenario)
    {
        using var schema = new PgSchema();
        scenario(new MappedRecordScenariosG10.Db(schema.Provider, schema.Open, true));
    }

    [PostgresFact] public void Identity_key() => Run(MappedRecordScenariosG10.Identity_key);
    [PostgresFact] public void Update_a_mapped_record() => Run(MappedRecordScenariosG10.Update_a_mapped_record);
    [PostgresFact] public void Duplicate_category_name() => Run(MappedRecordScenariosG10.Duplicate_category_name);
    [PostgresFact] public void Deleted_product_name_reused() => Run(MappedRecordScenariosG10.Deleted_product_name_reused);
    [PostgresFact] public void Reference_out_of_range() => Run(MappedRecordScenariosG10.Reference_out_of_range);
    [PostgresFact] public void Smallint_key_read() => Run(MappedRecordScenariosG10.Smallint_key_read);
    [PostgresFact] public void Flag_delete() => Run(MappedRecordScenariosG10.Flag_delete);
    [PostgresFact] public void Hard_delete() => Run(MappedRecordScenariosG10.Hard_delete);
    [PostgresFact] public void Row_referenced_outside_the_model() => Run(MappedRecordScenariosG10.Row_referenced_outside_the_model);
    [PostgresFact] public void Referenced_check_ignores_a_flag_deleted_row() => Run(MappedRecordScenariosG10.Referenced_check_ignores_a_flag_deleted_row);
    [PostgresFact] public void Timestamp_delete_stamps_utc_now() => Run(MappedRecordScenariosG10.Timestamp_delete_stamps_utc_now);
    [PostgresFact] public void Hard_delete_of_a_root_with_children() => Run(MappedRecordScenariosG10.Hard_delete_of_a_root_with_children);
    [PostgresFact] public void Soft_cascade_by_each_childs_own_column() => Run(MappedRecordScenariosG10.Soft_cascade_by_each_childs_own_column);
    [PostgresFact] public void Child_removal_on_a_delete_disabled_aggregate() => Run(MappedRecordScenariosG10.Child_removal_on_a_delete_disabled_aggregate);
    [PostgresFact] public void Sequence_key() => Run(MappedRecordScenariosG10.Sequence_key);
}
