namespace Karu.Data.Sqlite.Tests;

/// <summary>add-storage-mapping 10: the save pipeline of mapped entities on SQLite (scenarios in MappedRecordScenariosG10).</summary>
public class MappedRecordTests : IDisposable
{
    private readonly TestSupport.TempDb _db = new();

    public void Dispose() => _db.Dispose();

    private MappedRecordScenariosG10.Db D => new(_db.Provider, _db.Open, false);

    [Fact] public void Identity_key() => MappedRecordScenariosG10.Identity_key(D);
    [Fact] public void Update_a_mapped_record() => MappedRecordScenariosG10.Update_a_mapped_record(D);
    [Fact] public void Duplicate_category_name() => MappedRecordScenariosG10.Duplicate_category_name(D);
    [Fact] public void Deleted_product_name_reused() => MappedRecordScenariosG10.Deleted_product_name_reused(D);
    [Fact] public void Reference_out_of_range() => MappedRecordScenariosG10.Reference_out_of_range(D);
    [Fact] public void Smallint_key_read() => MappedRecordScenariosG10.Smallint_key_read(D);
    [Fact] public void Flag_delete() => MappedRecordScenariosG10.Flag_delete(D);
    [Fact] public void Hard_delete() => MappedRecordScenariosG10.Hard_delete(D);
    [Fact] public void Row_referenced_outside_the_model() => MappedRecordScenariosG10.Row_referenced_outside_the_model(D);
    [Fact] public void Referenced_check_ignores_a_flag_deleted_row() => MappedRecordScenariosG10.Referenced_check_ignores_a_flag_deleted_row(D);
    [Fact] public void Timestamp_delete_stamps_utc_now() => MappedRecordScenariosG10.Timestamp_delete_stamps_utc_now(D);
    [Fact] public void Hard_delete_of_a_root_with_children() => MappedRecordScenariosG10.Hard_delete_of_a_root_with_children(D);
    [Fact] public void Soft_cascade_by_each_childs_own_column() => MappedRecordScenariosG10.Soft_cascade_by_each_childs_own_column(D);
    [Fact] public void Child_removal_on_a_delete_disabled_aggregate() => MappedRecordScenariosG10.Child_removal_on_a_delete_disabled_aggregate(D);
}
