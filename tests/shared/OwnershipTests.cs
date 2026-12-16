namespace Karu.Tests;

/// <summary>add-record-ownership on each provider; the scenarios are shared by every provider project.</summary>
public sealed class OwnershipTests : IDisposable
{
    readonly TestDb db = new();
    OwnershipScenarios Scenarios() => new(new(db.Provider, db.Open));
    public void Dispose() => db.Dispose();

    [DbFact] public void Reads_show_only_the_callers_own_records() => Scenarios().Reads_show_only_the_callers_own_records();
    [DbFact] public void Via_filters_through_the_reference() => Scenarios().Via_filters_through_the_reference();
    [DbFact] public void Create_stamps_the_owner_and_refuses_a_sent_one() => Scenarios().Create_stamps_the_owner_and_refuses_a_sent_one();
    [DbFact] public void Writes_on_others_records_are_missing_and_the_owner_stays() => Scenarios().Writes_on_others_records_are_missing_and_the_owner_stays();
    [DbFact] public void References_to_owned_records_must_be_visible() => Scenarios().References_to_owned_records_must_be_visible();
    [DbFact] public void Handlers_set_the_owner_only_on_their_creates() => Scenarios().Handlers_set_the_owner_only_on_their_creates();
}
