using System.Text;
using Karu.Data.Sqlite;
using Karu.Data.SqlKata;
using Karu.Tests;

namespace Karu.Data.Sqlite.Tests;

/// <summary>add-composite-keys 2.1 to 2.3 on SQLite: the shared <see cref="CompositeKeyReadScenarios"/> over tables created in
/// the test, and the golden SQL of composite-key reads.</summary>
public sealed class CompositeKeyReadTests : IDisposable
{
    readonly TestSupport.TempDb db = new();
    CompositeKeyReadScenarios Scenarios() => new(new(db.Provider, db.Open, false));
    public void Dispose() => db.Dispose();

    [Fact] public void Get_by_composite_key_matches_both_columns() => Scenarios().Get_by_composite_key_matches_both_columns();
    [Fact] public void Exists_and_unique_count_match_both_columns() => Scenarios().Exists_and_unique_count_match_both_columns();
    [Fact] public void Matching_several_composite_keys_returns_exactly_those_rows() => Scenarios().Matching_several_composite_keys_returns_exactly_those_rows();
    [Fact] public void Snapshots_read_composite_keys() => Scenarios().Snapshots_read_composite_keys();
    [Fact] public void Referenced_by_counts_rows_of_a_composite_entity() => Scenarios().Referenced_by_counts_rows_of_a_composite_entity();
    [Fact] public void Sort_tie_break_ends_with_every_key_column() => Scenarios().Sort_tie_break_ends_with_every_key_column();
    [Fact] public void Child_reads_bind_the_owner_and_every_key_part() => Scenarios().Child_reads_bind_the_owner_and_every_key_part();

    public static TheoryData<string> GoldenCases() => new(CompositeKeyReadScenarios.GoldenNames.ToArray());

    [Theory]
    [MemberData(nameof(GoldenCases))]
    public void Composite_key_read_sql_matches_golden(string name)
    {
        var actual = CompositeKeyReadScenarios.GoldenSql(name, new SqlKataQueryCompiler(KataDialect.Sqlite), new SqliteValueConverter());
        var path = Path.Combine(TestSupport.GoldenDir, name + ".sqlite.sql");
        if (Environment.GetEnvironmentVariable("KARU_UPDATE_GOLDEN") == "1") File.WriteAllText(path, actual, new UTF8Encoding(false));
        Assert.True(File.Exists(path), $"Missing golden file {path}; run with KARU_UPDATE_GOLDEN=1 to create it.");
        var expected = File.ReadAllText(path);
        Assert.True(expected == actual, $"Golden differs for {name}.{Environment.NewLine}--- expected{Environment.NewLine}{expected}{Environment.NewLine}--- actual{Environment.NewLine}{actual}");
    }
}
