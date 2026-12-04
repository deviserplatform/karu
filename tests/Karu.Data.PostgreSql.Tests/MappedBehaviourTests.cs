using Karu.Tests;

namespace Karu.Data.PostgreSql.Tests;

/// <summary>add-storage-mapping 13.1 on PostgreSQL: the shared <see cref="MappedBehaviourScenarios"/> over the legacy-orders
/// fixture, each in its own schema.</summary>
public sealed class MappedBehaviourTests
{
    static void Run(Action<MappedBehaviourScenarios> scenario, Func<string, string>? edit = null)
    {
        using var schema = new PgSchema();
        scenario(new MappedBehaviourScenarios(new(schema.Provider, schema.Open, "postgresql.sql", edit), TestSupport.RepoRoot()));
    }

    [PostgresFact] public void Lists_and_gets_return_the_same_records() => Run(s => s.Lists_and_gets_return_the_same_records());
    [PostgresFact] public void Sorts_agree_on_text_and_nulls() => Run(s => s.Sorts_agree_on_text_and_nulls());
    [PostgresFact] public void Queries_join_and_filter_over_mapped_tables() => Run(s => s.Queries_join_and_filter_over_mapped_tables());
    [PostgresFact] public void Create_and_update_store_the_mapped_columns() => Run(s => s.Create_and_update_store_the_mapped_columns());
    [PostgresFact] public void Values_outside_the_declared_width_are_refused() => Run(s => s.Values_outside_the_declared_width_are_refused());
    [PostgresFact] public void Every_delete_strategy_gives_the_same_result() => Run(s => s.Every_delete_strategy_gives_the_same_result());
    [PostgresFact] public void A_null_flag_counts_as_live() =>
        Run(s => s.A_null_flag_counts_as_live(), t => t.Replace("is_deleted   boolean NOT NULL DEFAULT false", "is_deleted   boolean", StringComparison.Ordinal));
}
