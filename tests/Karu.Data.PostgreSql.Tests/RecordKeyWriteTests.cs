using System.Text;
using Karu.Data.Dialect;
using Karu.Tests;

namespace Karu.Data.PostgreSql.Tests;

/// <summary>add-record-keys 9.1 to 9.4 on PostgreSQL: the shared <see cref="RecordKeyWriteScenarios"/> over tables created in a
/// fresh schema, and the golden SQL of key writes (<c>key_write_*</c>; a uuid key binds as a <c>Guid</c>).</summary>
public sealed class RecordKeyWriteTests
{
    static void Run(Action<RecordKeyWriteScenarios> scenario)
    {
        using var schema = new PgSchema();
        scenario(new RecordKeyWriteScenarios(new(schema.Provider, schema.Open, true)));
    }

    [PostgresFact] public void Generated_uuid_keys_are_returned_lowercase_and_addressed_by_update_and_delete() => Run(s => s.Generated_uuid_keys_are_returned_lowercase_and_addressed_by_update_and_delete());
    [PostgresFact] public void A_generated_key_cannot_be_sent() => Run(s => s.A_generated_key_cannot_be_sent());
    [PostgresFact] public void Unique_fields_are_checked_on_uuid_keys() => Run(s => s.Unique_fields_are_checked_on_uuid_keys());
    [PostgresFact] public void Conditions_run_on_uuid_and_string_keys() => Run(s => s.Conditions_run_on_uuid_and_string_keys());
    [PostgresFact] public void A_referenced_key_is_not_deleted() => Run(s => s.A_referenced_key_is_not_deleted());
    [PostgresFact] public void Assigned_string_keys_are_created_read_updated_and_deleted() => Run(s => s.Assigned_string_keys_are_created_read_updated_and_deleted());
    [PostgresFact] public void Assigned_integer_keys_are_created_updated_and_deleted() => Run(s => s.Assigned_integer_keys_are_created_updated_and_deleted());
    [PostgresFact] public void A_required_key_wrong_kinds_and_non_canonical_uuids_are_refused() => Run(s => s.A_required_key_wrong_kinds_and_non_canonical_uuids_are_refused());
    [PostgresFact] public void Key_length_counts_characters() => Run(s => s.Key_length_counts_characters());
    [PostgresFact] public void A_duplicate_key_is_refused_also_against_a_soft_deleted_row() => Run(s => s.A_duplicate_key_is_refused_also_against_a_soft_deleted_row());
    [PostgresFact] public void A_concurrent_insert_of_the_same_key_is_unique_on_the_primary_key() => Run(s => s.A_concurrent_insert_of_the_same_key_is_unique_on_the_primary_key());
    [PostgresFact] public void Update_cannot_change_the_key() => Run(s => s.Update_cannot_change_the_key());
    [PostgresFact] public void References_on_write_take_the_targets_key_type() => Run(s => s.References_on_write_take_the_targets_key_type());
    [PostgresFact] public void A_key_is_parsed_as_the_entitys_key_type() => Run(s => s.A_key_is_parsed_as_the_entitys_key_type());
    [PostgresFact] public void Handler_data_creates_and_runs_with_uuid_string_and_integer_keys() => Run(s => s.Handler_data_creates_and_runs_with_uuid_string_and_integer_keys());
    [PostgresFact] public void A_nested_duplicate_key_rolls_back_the_command() => Run(s => s.A_nested_duplicate_key_rolls_back_the_command());

    // ---- golden SQL (no server needed) -----------------------------------------------------------------------------

    public static TheoryData<string> GoldenCases() => new(RecordKeyWriteScenarios.GoldenNames.ToArray());

    [Theory]
    [MemberData(nameof(GoldenCases))]
    public void Key_write_sql_matches_golden(string name)
    {
        var actual = RecordKeyWriteScenarios.GoldenSql(name, new PostgreSqlWriteBuilder(), new PostgreSqlValueConverter());
        var path = Path.Combine(TestSupport.GoldenDir, name + ".postgresql.sql");
        if (Environment.GetEnvironmentVariable("KARU_UPDATE_GOLDEN") == "1") File.WriteAllText(path, actual, new UTF8Encoding(false));
        Assert.True(File.Exists(path), $"Missing golden file {path}; run with KARU_UPDATE_GOLDEN=1 to create it.");
        var expected = File.ReadAllText(path);
        Assert.True(expected == actual, $"Golden differs for {name}.{Environment.NewLine}--- expected{Environment.NewLine}{expected}{Environment.NewLine}--- actual{Environment.NewLine}{actual}");
    }

    [Fact]
    public void A_generated_key_is_left_out_of_the_insert_and_an_assigned_key_is_named()
    {
        var values = new PostgreSqlValueConverter();
        Assert.DoesNotContain("shipper_id", RecordKeyWriteScenarios.GoldenSql("key_write_insert_uuid_default", new PostgreSqlWriteBuilder(), values).Split("\n\n")[0].Split("RETURNING")[0]);
        Assert.Contains("(\"TerritoryCode\", \"name\")", RecordKeyWriteScenarios.GoldenSql("key_write_insert_string_assigned", new PostgreSqlWriteBuilder(), values));
        Assert.Contains("(\"region_id\", \"name\")", RecordKeyWriteScenarios.GoldenSql("key_write_insert_int_assigned", new PostgreSqlWriteBuilder(), values));
    }
}
