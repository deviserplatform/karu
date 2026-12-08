namespace Karu.Data.Sqlite.Tests;

/// <summary>add-storage-mapping 13.1 on SQLite: the shared <see cref="Karu.Tests.MappedBehaviourScenarios"/> over the legacy-orders fixture.</summary>
public sealed class MappedBehaviourTests : IDisposable
{
    readonly TestSupport.TempDb db = new();
    Karu.Tests.MappedBehaviourScenarios Scenarios(Func<string, string>? edit = null) =>
        new(new(db.Provider, db.Open, "sqlite.sql", edit), TestSupport.RepoRoot());
    public void Dispose() => db.Dispose();

    [Fact] public void Lists_and_gets_return_the_same_records() => Scenarios().Lists_and_gets_return_the_same_records();
    [Fact] public void Sorts_agree_on_text_and_nulls() => Scenarios().Sorts_agree_on_text_and_nulls();
    [Fact] public void Queries_join_and_filter_over_mapped_tables() => Scenarios().Queries_join_and_filter_over_mapped_tables();
    [Fact] public void Create_and_update_store_the_mapped_columns() => Scenarios().Create_and_update_store_the_mapped_columns();
    [Fact] public void Values_outside_the_declared_width_are_refused() => Scenarios().Values_outside_the_declared_width_are_refused();
    [Fact] public void Every_delete_strategy_gives_the_same_result() => Scenarios().Every_delete_strategy_gives_the_same_result();
    [Fact] public void A_fixed_length_code_is_read_without_padding() => Scenarios().A_fixed_length_code_is_read_without_padding();
    [Fact] public void A_fixed_length_code_behaves_the_same_on_both_providers() => Scenarios().A_fixed_length_code_behaves_the_same_on_both_providers();
    [Fact] public void Varying_text_keeps_its_spaces() => Scenarios().Varying_text_keeps_its_spaces();
    [Fact] public void A_null_flag_counts_as_live() =>
        Scenarios(s => s.Replace("is_deleted   BOOLEAN NOT NULL DEFAULT 0", "is_deleted   BOOLEAN", StringComparison.Ordinal)).A_null_flag_counts_as_live();
}
