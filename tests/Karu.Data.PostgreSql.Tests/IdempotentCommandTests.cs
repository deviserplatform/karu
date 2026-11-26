using Karu.Tests;

namespace Karu.Data.PostgreSql.Tests;

/// <summary>add-idempotent-commands on PostgreSQL: the shared <see cref="IdempotentScenarios"/>, each in its own schema.</summary>
public sealed class IdempotentCommandTests
{
    static void Run(Action<IdempotentScenarios> scenario)
    {
        using var schema = new PgSchema();
        scenario(new IdempotentScenarios(new(schema.Provider, schema.Open)));
    }

    [PostgresFact] public void A_replay_runs_nothing_and_succeeds_after_the_state_changed() => Run(s => s.A_replay_runs_nothing_and_succeeds_after_the_state_changed());
    [PostgresFact] public void A_reused_key_is_refused() => Run(s => s.A_reused_key_is_refused());
    [PostgresFact] public void A_failed_run_can_be_retried_with_the_same_key() => Run(s => s.A_failed_run_can_be_retried_with_the_same_key());
    [PostgresFact] public void Input_and_live_checks_come_first() => Run(s => s.Input_and_live_checks_come_first());
}
