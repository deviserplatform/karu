using Karu.Tests;

namespace Karu.Data.PostgreSql.Tests;

/// <summary>add-record-ownership on PostgreSQL: the shared <see cref="OwnershipScenarios"/>, each in its own schema.</summary>
public sealed class OwnershipTests
{
    static void Run(Action<OwnershipScenarios> scenario)
    {
        using var schema = new PgSchema();
        scenario(new OwnershipScenarios(new(schema.Provider, schema.Open)));
    }

    [PostgresFact] public void Reads_show_only_the_callers_own_records() => Run(s => s.Reads_show_only_the_callers_own_records());
    [PostgresFact] public void Via_filters_through_the_reference() => Run(s => s.Via_filters_through_the_reference());
    [PostgresFact] public void Create_stamps_the_owner_and_refuses_a_sent_one() => Run(s => s.Create_stamps_the_owner_and_refuses_a_sent_one());
    [PostgresFact] public void Writes_on_others_records_are_missing_and_the_owner_stays() => Run(s => s.Writes_on_others_records_are_missing_and_the_owner_stays());
    [PostgresFact] public void References_to_owned_records_must_be_visible() => Run(s => s.References_to_owned_records_must_be_visible());
    [PostgresFact] public void Handlers_set_the_owner_only_on_their_creates() => Run(s => s.Handlers_set_the_owner_only_on_their_creates());
}
