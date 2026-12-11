using System.Text;
using Karu.Data.Dialect;
using Karu.Data.Sqlite;
using Karu.Tests;

namespace Karu.Data.Sqlite.Tests;

/// <summary>add-record-keys 9.1 to 9.4 on SQLite: the shared <see cref="RecordKeyWriteScenarios"/> over tables created in the test,
/// and the golden SQL of key writes (<c>key_write_*</c>).</summary>
public sealed class RecordKeyWriteTests : IDisposable
{
    readonly TestSupport.TempDb db = new();
    RecordKeyWriteScenarios Scenarios() => new(new(db.Provider, db.Open, false));
    public void Dispose() => db.Dispose();

    [Fact] public void Generated_uuid_keys_are_returned_lowercase_and_addressed_by_update_and_delete() => Scenarios().Generated_uuid_keys_are_returned_lowercase_and_addressed_by_update_and_delete();
    [Fact] public void A_generated_key_cannot_be_sent() => Scenarios().A_generated_key_cannot_be_sent();
    [Fact] public void Unique_fields_are_checked_on_uuid_keys() => Scenarios().Unique_fields_are_checked_on_uuid_keys();
    [Fact] public void Conditions_run_on_uuid_and_string_keys() => Scenarios().Conditions_run_on_uuid_and_string_keys();
    [Fact] public void A_referenced_key_is_not_deleted() => Scenarios().A_referenced_key_is_not_deleted();
    [Fact] public void Assigned_string_keys_are_created_read_updated_and_deleted() => Scenarios().Assigned_string_keys_are_created_read_updated_and_deleted();
    [Fact] public void Assigned_integer_keys_are_created_updated_and_deleted() => Scenarios().Assigned_integer_keys_are_created_updated_and_deleted();
    [Fact] public void A_required_key_wrong_kinds_and_non_canonical_uuids_are_refused() => Scenarios().A_required_key_wrong_kinds_and_non_canonical_uuids_are_refused();
    [Fact] public void Key_length_counts_characters() => Scenarios().Key_length_counts_characters();
    [Fact] public void A_duplicate_key_is_refused_also_against_a_soft_deleted_row() => Scenarios().A_duplicate_key_is_refused_also_against_a_soft_deleted_row();
    [Fact] public void A_concurrent_insert_of_the_same_key_is_unique_on_the_primary_key() => Scenarios().A_concurrent_insert_of_the_same_key_is_unique_on_the_primary_key();
    [Fact] public void Update_cannot_change_the_key() => Scenarios().Update_cannot_change_the_key();
    [Fact] public void References_on_write_take_the_targets_key_type() => Scenarios().References_on_write_take_the_targets_key_type();
    [Fact] public void A_key_is_parsed_as_the_entitys_key_type() => Scenarios().A_key_is_parsed_as_the_entitys_key_type();
    [Fact] public void Handler_data_creates_and_runs_with_uuid_string_and_integer_keys() => Scenarios().Handler_data_creates_and_runs_with_uuid_string_and_integer_keys();
    [Fact] public void A_nested_duplicate_key_rolls_back_the_command() => Scenarios().A_nested_duplicate_key_rolls_back_the_command();

    // ---- golden SQL --------------------------------------------------------------------------------------------

    public static TheoryData<string> GoldenCases() => new(RecordKeyWriteScenarios.GoldenNames.ToArray());

    [Theory]
    [MemberData(nameof(GoldenCases))]
    public void Key_write_sql_matches_golden(string name)
    {
        var actual = RecordKeyWriteScenarios.GoldenSql(name, new SqliteWriteBuilder(), new SqliteValueConverter());
        var path = Path.Combine(TestSupport.GoldenDir, name + ".sqlite.sql");
        if (Environment.GetEnvironmentVariable("KARU_UPDATE_GOLDEN") == "1") File.WriteAllText(path, actual, new UTF8Encoding(false));
        Assert.True(File.Exists(path), $"Missing golden file {path}; run with KARU_UPDATE_GOLDEN=1 to create it.");
        var expected = File.ReadAllText(path);
        Assert.True(expected == actual, $"Golden differs for {name}.{Environment.NewLine}--- expected{Environment.NewLine}{expected}{Environment.NewLine}--- actual{Environment.NewLine}{actual}");
    }

    [Fact]
    public void A_generated_key_is_left_out_of_the_insert_and_an_assigned_key_is_named()
    {
        var values = new SqliteValueConverter();
        Assert.DoesNotContain("shipper_id", RecordKeyWriteScenarios.GoldenSql("key_write_insert_uuid_default", new SqliteWriteBuilder(), values).Split("\n\n")[0].Split("RETURNING")[0]);
        Assert.Contains("(\"TerritoryCode\", \"name\")", RecordKeyWriteScenarios.GoldenSql("key_write_insert_string_assigned", new SqliteWriteBuilder(), values));
        Assert.Contains("(\"region_id\", \"name\")", RecordKeyWriteScenarios.GoldenSql("key_write_insert_int_assigned", new SqliteWriteBuilder(), values));
    }
}
