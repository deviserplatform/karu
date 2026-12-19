using Karu.Tests;

namespace Karu.Data.SqlServer.Tests;

/// <summary>add-storage-mapping 13.1 on SQL Server: the shared <see cref="MappedBehaviourScenarios"/> over the legacy-orders
/// fixture, each in its own schema.</summary>
public sealed class MappedBehaviourTests
{
    private const string SqliteDefault = "default: { dialect: sqlite, file: data/legacy-orders.db }";
    private const string SqlServerDefault = "default: { dialect: sqlserver, connectionEnv: KARU_SQLSERVER_CONNECTION, platformSchema: karu_platform }";

    /// <summary>The sample's <c>infra/datasources.yaml</c> with its default data source on SQL Server.</summary>
    internal static string DataSources(string text) =>
        text.Contains(SqliteDefault, StringComparison.Ordinal) ? text.Replace(SqliteDefault, SqlServerDefault, StringComparison.Ordinal)
            : throw new InvalidOperationException("the sample's default data source line changed: " + SqliteDefault);

    static void Run(Action<MappedBehaviourScenarios> scenario, Func<string, string>? edit = null)
    {
        using var schema = new Karu.Tests.TestDb();
        scenario(new MappedBehaviourScenarios(new(schema.Provider, schema.Open, "sqlserver.sql", edit, SqlServerSampleStorage.Form, DataSources), TestSupport.RepoRoot()));
    }

    [DbFact] public void Lists_and_gets_return_the_same_records() => Run(s => s.Lists_and_gets_return_the_same_records());
    [DbFact] public void Sorts_agree_on_text_and_nulls() => Run(s => s.Sorts_agree_on_text_and_nulls());
    [DbFact] public void Queries_join_and_filter_over_mapped_tables() => Run(s => s.Queries_join_and_filter_over_mapped_tables());
    [DbFact] public void Create_and_update_store_the_mapped_columns() => Run(s => s.Create_and_update_store_the_mapped_columns());
    [DbFact] public void Values_outside_the_declared_width_are_refused() => Run(s => s.Values_outside_the_declared_width_are_refused());
    [DbFact] public void Every_delete_strategy_gives_the_same_result() => Run(s => s.Every_delete_strategy_gives_the_same_result());
    [DbFact] public void A_fixed_length_code_is_read_without_padding() => Run(s => s.A_fixed_length_code_is_read_without_padding());
    [DbFact] public void A_fixed_length_code_behaves_the_same_on_both_providers() => Run(s => s.A_fixed_length_code_behaves_the_same_on_both_providers());
    [DbFact] public void Territories_list_in_byte_order_and_get_by_their_text_key() => Run(s => s.Territories_list_in_byte_order_and_get_by_their_text_key());
    [DbFact] public void Territory_create_update_and_delete_by_an_assigned_text_key() => Run(s => s.Territory_create_update_and_delete_by_an_assigned_text_key());
    [DbFact] public void Order_details_are_listed_read_created_updated_and_deleted_by_their_composite_key() => Run(s => s.Order_details_are_listed_read_created_updated_and_deleted_by_their_composite_key());
    [DbFact] public void Varying_text_keeps_its_spaces() => Run(s => s.Varying_text_keeps_its_spaces());
    [DbFact] public void A_null_flag_counts_as_live() =>
        Run(s => s.A_null_flag_counts_as_live(), t => t.Replace("is_deleted   bit NOT NULL DEFAULT 0", "is_deleted   bit", StringComparison.Ordinal));
}
