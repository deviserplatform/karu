using Karu.Tests;

namespace Karu.Data.Sqlite.Tests;

/// <summary>add-record-keys 13.1 on SQLite: the shared <see cref="RecordKeyCommandScenarios"/> (commands, record actions, events and
/// jobs on string-, uuid- and integer-keyed entities) over tables created in the test.</summary>
public sealed class RecordKeyCommandTests : IDisposable
{
    readonly TestSupport.TempDb db = new();
    RecordKeyCommandScenarios Scenarios() => new(new(db.Provider, db.Open, false));
    public void Dispose() => db.Dispose();

    [Fact] public void A_custom_command_runs_on_string_uuid_and_integer_keys() => Scenarios().A_custom_command_runs_on_string_uuid_and_integer_keys();
    [Fact] public void Unknown_and_foreign_keys_are_not_found_and_availability_is_checked() => Scenarios().Unknown_and_foreign_keys_are_not_found_and_availability_is_checked();
    [Fact] public void Record_actions_are_listed_per_key() => Scenarios().Record_actions_are_listed_per_key();
    [Fact] public void An_event_reaches_a_subscriber_with_the_source_key() => Scenarios().An_event_reaches_a_subscriber_with_the_source_key();
    [Fact] public void A_standard_delete_emits_with_the_string_key() => Scenarios().A_standard_delete_emits_with_the_string_key();
    [Fact] public void A_job_queries_rows_and_runs_a_command_per_key() => Scenarios().A_job_queries_rows_and_runs_a_command_per_key();
}
