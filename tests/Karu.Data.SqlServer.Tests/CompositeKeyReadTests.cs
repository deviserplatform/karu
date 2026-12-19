using System.Text;
using Karu.Data.SqlServer;
using Karu.Tests;

namespace Karu.Data.SqlServer.Tests;

/// <summary>add-composite-keys 2.1 to 2.3 on SQL Server: the shared <see cref="CompositeKeyReadScenarios"/> over tables created
/// in a fresh schema, and the golden SQL of composite-key reads.</summary>
public sealed class CompositeKeyReadTests
{
    static void Run(Action<CompositeKeyReadScenarios> scenario)
    {
        using var schema = new Karu.Tests.TestDb();
        scenario(new CompositeKeyReadScenarios(new(schema.Provider, schema.Open, false)));
    }

    [DbFact] public void Get_by_composite_key_matches_both_columns() => Run(s => s.Get_by_composite_key_matches_both_columns());
    [DbFact] public void Exists_and_unique_count_match_both_columns() => Run(s => s.Exists_and_unique_count_match_both_columns());
    [DbFact] public void Matching_several_composite_keys_returns_exactly_those_rows() => Run(s => s.Matching_several_composite_keys_returns_exactly_those_rows());
    [DbFact] public void Snapshots_read_composite_keys() => Run(s => s.Snapshots_read_composite_keys());
    [DbFact] public void Referenced_by_counts_rows_of_a_composite_entity() => Run(s => s.Referenced_by_counts_rows_of_a_composite_entity());
    [DbFact] public void Sort_tie_break_ends_with_every_key_column() => Run(s => s.Sort_tie_break_ends_with_every_key_column());
    [DbFact] public void Child_reads_bind_the_owner_and_every_key_part() => Run(s => s.Child_reads_bind_the_owner_and_every_key_part());

    public static TheoryData<string> GoldenCases() => new(CompositeKeyReadScenarios.GoldenNames.ToArray());

    [Theory]
    [MemberData(nameof(GoldenCases))]
    public void Composite_key_read_sql_matches_golden(string name)
    {
        using var provider = new SqlServerProvider(null);
        var actual = CompositeKeyReadScenarios.GoldenSql(name, provider.QueryCompiler, provider.Values);
        var path = Path.Combine(TestSupport.GoldenDir, name + ".sqlserver.sql");
        if (Environment.GetEnvironmentVariable("KARU_UPDATE_GOLDEN") == "1") File.WriteAllText(path, actual, new UTF8Encoding(false));
        Assert.True(File.Exists(path), $"Missing golden file {path}; run with KARU_UPDATE_GOLDEN=1 to create it.");
        var expected = File.ReadAllText(path);
        Assert.True(expected == actual, $"Golden differs for {name}.{Environment.NewLine}--- expected{Environment.NewLine}{expected}{Environment.NewLine}--- actual{Environment.NewLine}{actual}");
    }
}
