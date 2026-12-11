using System.Text;
using Karu.Data.Sqlite;
using Karu.Tests;

namespace Karu.Data.Sqlite.Tests;

/// <summary>add-composite-keys group 4 on SQLite: the shared <see cref="CompositeKeyWriteScenarios"/> over tables created in the test.</summary>
public sealed class CompositeKeyWriteTests : IDisposable
{
    readonly TestSupport.TempDb db = new();
    CompositeKeyWriteScenarios Scenarios(bool audit = false) => new(new(db.Provider, db.Open, false), audit);
    public void Dispose() => db.Dispose();

    [Fact] public void A_soft_deleting_composite_entity_is_created_updated_and_deleted_by_its_full_key() => Scenarios().A_soft_deleting_composite_entity_is_created_updated_and_deleted_by_its_full_key();
    [Fact] public void A_hard_deleting_composite_entity_is_created_updated_and_deleted_by_its_full_key() => Scenarios().A_hard_deleting_composite_entity_is_created_updated_and_deleted_by_its_full_key();
    [Fact] public void A_duplicate_composite_key_is_refused_also_against_a_soft_deleted_row() => Scenarios().A_duplicate_composite_key_is_refused_also_against_a_soft_deleted_row();
    [Fact] public void A_create_without_a_key_part_is_required() => Scenarios().A_create_without_a_key_part_is_required();
    [Fact] public void An_update_cannot_change_a_key_part() => Scenarios().An_update_cannot_change_a_key_part();
    [Fact] public void Audit_entries_of_a_composite_keyed_record_hold_the_composite_key_text() => Scenarios(audit: true).Audit_entries_of_a_composite_keyed_record_hold_the_composite_key_text();

    // ---- golden SQL --------------------------------------------------------------------------------------------

    public static TheoryData<string> GoldenCases() => new(CompositeKeyWriteScenarios.GoldenNames.ToArray());

    [Theory]
    [MemberData(nameof(GoldenCases))]
    public void Composite_key_write_sql_matches_golden(string name)
    {
        var actual = CompositeKeyWriteScenarios.GoldenSql(name, new SqliteWriteBuilder(), new SqliteValueConverter());
        var path = Path.Combine(TestSupport.GoldenDir, name + ".sqlite.sql");
        if (Environment.GetEnvironmentVariable("KARU_UPDATE_GOLDEN") == "1") File.WriteAllText(path, actual, new UTF8Encoding(false));
        Assert.True(File.Exists(path), $"Missing golden file {path}; run with KARU_UPDATE_GOLDEN=1 to create it.");
        var expected = File.ReadAllText(path);
        Assert.True(expected == actual, $"Golden differs for {name}.{Environment.NewLine}--- expected{Environment.NewLine}{expected}{Environment.NewLine}--- actual{Environment.NewLine}{actual}");
    }
}
