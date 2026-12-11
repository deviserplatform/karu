using System.Text;
using Karu.Data.PostgreSql;
using Karu.Tests;

namespace Karu.Data.PostgreSql.Tests;

/// <summary>add-composite-keys group 4 on PostgreSQL: the shared <see cref="CompositeKeyWriteScenarios"/>, each in its own schema.</summary>
public sealed class CompositeKeyWriteTests
{
    static void Run(Action<CompositeKeyWriteScenarios> scenario, bool audit = false)
    {
        using var schema = new PgSchema();
        scenario(new CompositeKeyWriteScenarios(new(schema.Provider, schema.Open, true), audit));
    }

    [PostgresFact] public void A_soft_deleting_composite_entity_is_created_updated_and_deleted_by_its_full_key() => Run(s => s.A_soft_deleting_composite_entity_is_created_updated_and_deleted_by_its_full_key());
    [PostgresFact] public void A_hard_deleting_composite_entity_is_created_updated_and_deleted_by_its_full_key() => Run(s => s.A_hard_deleting_composite_entity_is_created_updated_and_deleted_by_its_full_key());
    [PostgresFact] public void A_duplicate_composite_key_is_refused_also_against_a_soft_deleted_row() => Run(s => s.A_duplicate_composite_key_is_refused_also_against_a_soft_deleted_row());
    [PostgresFact] public void A_create_without_a_key_part_is_required() => Run(s => s.A_create_without_a_key_part_is_required());
    [PostgresFact] public void An_update_cannot_change_a_key_part() => Run(s => s.An_update_cannot_change_a_key_part());
    [PostgresFact] public void Audit_entries_of_a_composite_keyed_record_hold_the_composite_key_text() => Run(s => s.Audit_entries_of_a_composite_keyed_record_hold_the_composite_key_text(), audit: true);

    public static TheoryData<string> GoldenCases() => new(CompositeKeyWriteScenarios.GoldenNames.ToArray());

    [Theory]
    [MemberData(nameof(GoldenCases))]
    public void Composite_key_write_sql_matches_golden(string name)
    {
        using var provider = new PostgreSqlProvider(null);
        var actual = CompositeKeyWriteScenarios.GoldenSql(name, provider.Writes, provider.Values);
        var path = Path.Combine(TestSupport.GoldenDir, name + ".postgresql.sql");
        if (Environment.GetEnvironmentVariable("KARU_UPDATE_GOLDEN") == "1") File.WriteAllText(path, actual, new UTF8Encoding(false));
        Assert.True(File.Exists(path), $"Missing golden file {path}; run with KARU_UPDATE_GOLDEN=1 to create it.");
        var expected = File.ReadAllText(path);
        Assert.True(expected == actual, $"Golden differs for {name}.{Environment.NewLine}--- expected{Environment.NewLine}{expected}{Environment.NewLine}--- actual{Environment.NewLine}{actual}");
    }
}
