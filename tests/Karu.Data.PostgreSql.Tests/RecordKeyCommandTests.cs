using Karu.Tests;

namespace Karu.Data.PostgreSql.Tests;

/// <summary>add-record-keys 13.1 on PostgreSQL: the shared <see cref="RecordKeyCommandScenarios"/> over tables created in a fresh
/// schema.</summary>
public sealed class RecordKeyCommandTests
{
    static void Run(Action<RecordKeyCommandScenarios> scenario)
    {
        using var schema = new PgSchema();
        scenario(new RecordKeyCommandScenarios(new(schema.Provider, schema.Open, true)));
    }

    [PostgresFact] public void A_custom_command_runs_on_string_uuid_and_integer_keys() => Run(s => s.A_custom_command_runs_on_string_uuid_and_integer_keys());
    [PostgresFact] public void Unknown_and_foreign_keys_are_not_found_and_availability_is_checked() => Run(s => s.Unknown_and_foreign_keys_are_not_found_and_availability_is_checked());
    [PostgresFact] public void Record_actions_are_listed_per_key() => Run(s => s.Record_actions_are_listed_per_key());
    [PostgresFact] public void An_event_reaches_a_subscriber_with_the_source_key() => Run(s => s.An_event_reaches_a_subscriber_with_the_source_key());
    [PostgresFact] public void A_standard_delete_emits_with_the_string_key() => Run(s => s.A_standard_delete_emits_with_the_string_key());
    [PostgresFact] public void A_job_queries_rows_and_runs_a_command_per_key() => Run(s => s.A_job_queries_rows_and_runs_a_command_per_key());
}
