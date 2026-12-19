using Karu.Tests;

namespace Karu.Data.SqlServer.Tests;

/// <summary>
/// The record-key scenarios that differ on SQL Server through a difference documented in ADR-0047, ADR-0048 and the storage-mapping
/// spec "Same key behaviour on every provider" (add-sqlserver-existing-databases design D12): trailing spaces never count in equality
/// or in a unique index, and a <c>uniqueidentifier</c> key sorts in SQL Server's byte order. The length test is the one difference no
/// document names: a managed key column <c>nvarchar(n)</c> counts UTF-16 units, so a key of n supplementary characters is refused by
/// the database. Each test runs the shared scenario with its SQL Server expectation; everything else the scenario asserts is unchanged.
/// </summary>
public sealed class RecordKeyTestsSpecific
{
    static void Run<T>(Func<Karu.Tests.TestDb, T> scenario, Action<T> run)
    {
        using var db = new Karu.Tests.TestDb();
        run(scenario(db));
    }

    [DbFact]
    public void Lists_write_ids_by_key_type_with_uuids_in_SQL_Server_byte_order() =>
        Run(db => new RecordKeyReadScenarios(new(db.Provider, db.Open, false)), s => s.Lists_write_ids_by_key_type(sqlServerGuidOrder: true));

    [DbFact]
    public void Get_by_key_is_exact_except_for_trailing_spaces() =>
        Run(db => new RecordKeyReadScenarios(new(db.Provider, db.Open, false)), s => s.Get_by_key_is_exact(trailingSpacesCount: false));

    [DbFact]
    public void A_shipper_gets_a_generated_uuid_key_and_the_shippers_list_in_SQL_Server_byte_order()
    {
        using var db = new Karu.Tests.TestDb();
        var fixture = new MappedBehaviourScenarios.Db(db.Provider, db.Open, "sqlserver.sql", null, SqlServerSampleStorage.Form, MappedBehaviourTests.DataSources);
        new MappedBehaviourScenarios(fixture, TestSupport.RepoRoot()).A_shipper_gets_a_generated_uuid_key(sqlServerGuidOrder: true);
    }

    [DbFact]
    public void Key_length_counts_characters_but_the_managed_column_counts_UTF16_units() =>
        Run(db => new RecordKeyWriteScenarios(new(db.Provider, db.Open, false)), s => s.Key_length_counts_characters(utf16Units: true));

    [DbFact]
    public void Assigned_string_keys_are_created_read_updated_and_deleted_but_a_trailing_space_is_a_duplicate() =>
        Run(db => new RecordKeyWriteScenarios(new(db.Provider, db.Open, false)), s => s.Assigned_string_keys_are_created_read_updated_and_deleted(trailingSpacesCount: false));
}
