namespace Karu.Data.Sqlite.Tests;

/// <summary>add-record-ownership on SQLite; the scenarios are shared with the PostgreSQL project.</summary>
public sealed class OwnershipTests : IDisposable
{
    readonly TestSupport.TempDb db = new();
    Karu.Tests.OwnershipScenarios Scenarios() => new(new(db.Provider, db.Open));
    public void Dispose() => db.Dispose();

    [Fact] public void Reads_show_only_the_callers_own_records() => Scenarios().Reads_show_only_the_callers_own_records();
    [Fact] public void Via_filters_through_the_reference() => Scenarios().Via_filters_through_the_reference();
    [Fact] public void Create_stamps_the_owner_and_refuses_a_sent_one() => Scenarios().Create_stamps_the_owner_and_refuses_a_sent_one();
    [Fact] public void Writes_on_others_records_are_missing_and_the_owner_stays() => Scenarios().Writes_on_others_records_are_missing_and_the_owner_stays();
    [Fact] public void References_to_owned_records_must_be_visible() => Scenarios().References_to_owned_records_must_be_visible();
    [Fact] public void Handlers_set_the_owner_only_on_their_creates() => Scenarios().Handlers_set_the_owner_only_on_their_creates();
}
