namespace Karu.Data.Sqlite.Tests;

/// <summary>add-idempotent-commands on SQLite; the scenarios are shared with the PostgreSQL project.</summary>
public sealed class IdempotentCommandTests : IDisposable
{
    readonly TestSupport.TempDb db = new();
    Karu.Tests.IdempotentScenarios Scenarios() => new(new(db.Provider, db.Open));
    public void Dispose() => db.Dispose();

    [Fact] public void A_replay_runs_nothing_and_succeeds_after_the_state_changed() => Scenarios().A_replay_runs_nothing_and_succeeds_after_the_state_changed();
    [Fact] public void A_reused_key_is_refused() => Scenarios().A_reused_key_is_refused();
    [Fact] public void A_failed_run_can_be_retried_with_the_same_key() => Scenarios().A_failed_run_can_be_retried_with_the_same_key();
    [Fact] public void Input_and_live_checks_come_first() => Scenarios().Input_and_live_checks_come_first();
}
